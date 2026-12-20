using Serilog.Sinks.PeriodicBatching;

namespace Serilog.Sinks.InfluxDB.Tests;

/// <summary>
/// Validation of the options. None of these tests needs a running InfluxDB.
/// </summary>
public class ConfigurationValidationTests
{
    private static readonly Uri _uri = new("http://127.0.0.1:1");

    private static InfluxDBConnectionInfo ValidConnectionInfo => new()
    {
        Uri = _uri,
        BucketName = "logs",
        OrganizationId = "org",
        Token = "token",
        CreateBucketIfNotExists = false
    };

    [Fact]
    public void SinkRequiresOptions()
    {
        Assert.Throws<ArgumentNullException>(() => new InfluxDBSink(null!));
    }

    [Fact]
    public void SinkRequiresConnectionInfo()
    {
        Assert.Throws<ArgumentException>(() => new InfluxDBSink(new InfluxDBSinkOptions { ConnectionInfo = null }));
    }

    public static TheoryData<string, Action<InfluxDBConnectionInfo>> InvalidConnectionInfos => new()
    {
        { "ConnectionInfo.Uri", c => c.Uri = null },
        { "ConnectionInfo.BucketName", c => c.BucketName = null! },
        { "ConnectionInfo.OrganizationId", c => c.OrganizationId = null },
        { "authentication", c => c.Token = null },
        { "authentication", c => c.Token = " " }
    };

    [Theory]
    [MemberData(nameof(InvalidConnectionInfos), DisableDiscoveryEnumeration = true)]
    public void SinkRejectsIncompleteConnectionInfo(string expectedMessage, Action<InfluxDBConnectionInfo> breakIt)
    {
        var connectionInfo = ValidConnectionInfo;
        breakIt(connectionInfo);

        var ex = Assert.Throws<ArgumentException>(() => new InfluxDBSink(new InfluxDBSinkOptions { ConnectionInfo = connectionInfo }));

        Assert.Contains(expectedMessage, ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UriStringIsRequired(string? uri)
    {
        Assert.Throws<ArgumentNullException>(() => new LoggerConfiguration().WriteTo.InfluxDB(applicationName: "app", uriString: uri!, organizationId: "org"));
        Assert.Throws<ArgumentNullException>(() => new LoggerConfiguration().WriteTo.InfluxDB(uriString: uri!, organizationId: "org"));
    }

    [Fact]
    public void UriStringMustBeAbsolute()
    {
        Assert.Throws<ArgumentException>(() => new LoggerConfiguration().WriteTo.InfluxDB(applicationName: "app", uriString: "not a uri", organizationId: "org"));
        Assert.Throws<ArgumentException>(() => new LoggerConfiguration().WriteTo.InfluxDB(uriString: "not a uri", organizationId: "org"));
    }

    [Fact]
    public void UriIsRequired()
    {
        Assert.Throws<ArgumentNullException>(() => new LoggerConfiguration().WriteTo.InfluxDB("app", (Uri)null!, "org"));
        Assert.Throws<ArgumentNullException>(() => new LoggerConfiguration().WriteTo.InfluxDB((Uri)null!, "org"));
    }

    [Fact]
    public void BucketNameIsRequired()
    {
        Assert.Throws<ArgumentException>(() => new LoggerConfiguration().WriteTo.InfluxDB("app", _uri, "org", bucketName: ""));
        Assert.Throws<ArgumentException>(() => new LoggerConfiguration().WriteTo.InfluxDB(_uri, "org", bucketName: ""));
    }

    [Fact]
    public void SinkOptionsAreRequired()
    {
        Assert.Throws<ArgumentNullException>(() => new LoggerConfiguration().WriteTo.InfluxDB((InfluxDBSinkOptions)null!));
    }

    [Fact]
    public void QueueIsUnlimitedByDefault()
    {
        var options = new InfluxDBSinkOptions { ConnectionInfo = ValidConnectionInfo, BatchOptions = null };

        using var logger = new LoggerConfiguration().WriteTo.InfluxDB(options).CreateLogger();

        Assert.NotNull(options.BatchOptions);
        Assert.Null(options.BatchOptions.QueueLimit);
    }

    [Fact]
    public void ExplicitQueueLimitIsKept()
    {
        var options = new InfluxDBSinkOptions
        {
            ConnectionInfo = ValidConnectionInfo,
            BatchOptions = new PeriodicBatchingSinkOptions { QueueLimit = 1234 }
        };

        using var logger = new LoggerConfiguration().WriteTo.InfluxDB(options).CreateLogger();

        Assert.Equal(1234, options.BatchOptions.QueueLimit);
    }

    [Fact]
    public async Task EmptyBatchAndRepeatedDisposeAreHarmless()
    {
        var sut = new InfluxDBSink(new InfluxDBSinkOptions { ConnectionInfo = ValidConnectionInfo });

        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.EmitBatchAsync(null!));
        await sut.OnEmptyBatchAsync();

        sut.Dispose();
        sut.Dispose();
    }
}
