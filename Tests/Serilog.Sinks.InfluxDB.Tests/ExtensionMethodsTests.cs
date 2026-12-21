using InfluxDB.Client.Writes;
using Serilog.Events;

namespace Serilog.Sinks.InfluxDB.Tests;

public class ExtensionMethodsTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("plain text", "plain text")]
    [InlineData("a\nb", "a\\nb")]
    [InlineData("a\rb", "a\\rb")]
    [InlineData("a\r\nb", "a\\r\\nb")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData("\n\n", "\\n\\n")]
    [InlineData("tab\t \"quotes\" äöü", "tab\t \"quotes\" äöü")]
    public void OnlyLineBreaksAndBackslashesAreEscaped(string? input, string expected)
    {
        Assert.Equal(expected, input.EscapeSpecialCharacters());
    }

    [Theory]
    [InlineData(LogEventLevel.Verbose, "debug")]
    [InlineData(LogEventLevel.Debug, "debug")]
    [InlineData(LogEventLevel.Information, "info")]
    [InlineData(LogEventLevel.Warning, "warning")]
    [InlineData(LogEventLevel.Error, "err")]
    [InlineData(LogEventLevel.Fatal, "emerg")]
    [InlineData((LogEventLevel)42, "info")]
    public void LevelsAreMappedToSyslogSeverities(LogEventLevel level, string expected)
    {
        Assert.Equal(expected, level.ToSeverity().ToString());
    }

    public static TheoryData<object?, string> FieldValues => new()
    {
        { true, "true" },
        { 42, "42i" },
        { 42L, "42i" },
        { 42u, "42u" },
        { 42ul, "42u" },
        { (byte)42, "42i" },
        { 1.5d, "1.5" },
        { 1.5m, "1.5" },
        { "a\nb", "\"a\\\\nb\"" },
        { 'c', "\"c\"" }
    };

    [Theory]
    [MemberData(nameof(FieldValues), DisableDiscoveryEnumeration = true)]
    public void ExtendedFieldsKeepTheirType(object? value, string expected)
    {
        var line = Build(p => p.ExtendFields(CreateEvent("Prop", new ScalarValue(value)), new[] { "Prop:target" }));

        Assert.Equal($"test target={expected}", line);
    }

    [Fact]
    public void MissingOrNonScalarPropertiesAreNotAddedAsFields()
    {
        var logEvent = CreateEvent("List", new SequenceValue(new[] { new ScalarValue(1) }));

        var line = Build(p => p.Field("known", 1).ExtendFields(logEvent, new[] { "List", "Missing" }));

        Assert.Equal("test known=1i", line);
    }

    [Fact]
    public void MissingPropertiesAreNotAddedAsTags()
    {
        var logEvent = CreateEvent("List", new SequenceValue(new[] { new ScalarValue(1), new ScalarValue(2) }));

        var line = Build(p => p.Field("known", 1).ExtendTags(logEvent, new[] { "List:items", "Missing" }));

        Assert.Equal("test,items=[1\\,\\ 2] known=1i", line);
    }

    [Fact]
    public void NullNamesAddNothing()
    {
        var logEvent = CreateEvent("Prop", new ScalarValue(1));

        var line = Build(p => p.Field("known", 1).ExtendTags(logEvent, null).ExtendFields(logEvent, null));

        Assert.Equal("test known=1i", line);
    }

    private static string Build(Action<PointData.Builder> configure)
    {
        var builder = PointData.Builder.Measurement("test");
        configure(builder);
        return builder.ToPointData().ToLineProtocol();
    }

    private static LogEvent CreateEvent(string name, LogEventPropertyValue value) =>
        new(DateTimeOffset.UtcNow, LogEventLevel.Information, null, MessageTemplate.Empty, new[] { new LogEventProperty(name, value) });
}
