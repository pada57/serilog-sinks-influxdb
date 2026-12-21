using InfluxDB.Client;
using InfluxDB.Client.Core.Exceptions;
using Serilog.Core;
using Serilog.Events;
using System.Globalization;

namespace Serilog.Sinks.InfluxDB.Tests;

/// <summary>
/// Tests against a real InfluxDB. The container is shared by all tests, and every test uses its own bucket.
/// </summary>
public class InfluxDBSinkIntegrationTests
{
    private readonly InfluxDBTestContainer _influx;
    private readonly string _bucket = $"bucket-{Guid.NewGuid():N}";

    public InfluxDBSinkIntegrationTests(InfluxDBTestContainer influx) => _influx = influx;

    private InfluxDBConnectionInfo CreateConnectionInfo(string? token = null, string? allAccessToken = null) => new()
    {
        Uri = new Uri($"http://127.0.0.1:{_influx.Port}"),
        BucketName = _bucket,
        OrganizationId = _influx.DefaultBucket.OrgID,
        Token = token,
        AllAccessToken = allAccessToken
    };

    private Task CreateBucketAsync() =>
        _influx.InfluxDBClient.GetBucketsApi().CreateBucketAsync(_bucket, _influx.DefaultBucket.OrgID);

    private Task<ICollection<QueryResult>> GetRowsAsync() => _influx.GetAllRowsAsync(bucketName: _bucket);

    private async Task<ICollection<QueryResult>> LogAndReadAsync(InfluxDBSinkOptions options, Action<ILogger> log)
    {
        await using (var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.InfluxDB(options).CreateLogger())
        {
            log(logger);
        }

        return await GetRowsAsync();
    }

    private static string MessageOf(IEnumerable<QueryResult> rows) =>
        (string)Assert.Single(rows, row => row.Field == "message").Value;

    [Fact]
    public async Task LogsWithUsernameAndPassword()
    {
        var connectionInfo = CreateConnectionInfo();
        connectionInfo.Username = InfluxDBTestContainer.Username;
        connectionInfo.Password = InfluxDBTestContainer.Password;

        var rows = await LogAndReadAsync(new InfluxDBSinkOptions { ConnectionInfo = connectionInfo }, log => log.Information("with credentials"));

        Assert.Equal("with credentials", MessageOf(rows));
        Assert.Null(connectionInfo.Token);
    }

    [Fact]
    public async Task NewBucketGetsRetentionPeriodAndWriteOnlyToken()
    {
        var connectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken);
        connectionInfo.BucketRetentionPeriod = TimeSpan.FromDays(3);

        var rows = await LogAndReadAsync(new InfluxDBSinkOptions { ConnectionInfo = connectionInfo }, log => log.Information("generated token"));

        // The event was written with the generated token, not with the all access token.
        Assert.Equal("generated token", MessageOf(rows));
        Assert.False(string.IsNullOrEmpty(connectionInfo.Token));
        Assert.NotEqual(InfluxDBTestContainer.AdminToken, connectionInfo.Token);

        var bucket = await _influx.InfluxDBClient.GetBucketsApi().FindBucketByNameAsync(_bucket, TestContext.Current.CancellationToken);
        Assert.Equal((long)TimeSpan.FromDays(3).TotalSeconds, Assert.Single(bucket.RetentionRules).EverySeconds);

        using var client = new InfluxDBClient(connectionInfo.Uri!.ToString(), connectionInfo.Token!);
        await Assert.ThrowsAnyAsync<HttpException>(() =>
            client.GetQueryApi().QueryAsync($"from(bucket: \"{_bucket}\") |> range(start: -1h)", connectionInfo.OrganizationId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExistingBucketIsReused()
    {
        await CreateBucketAsync();
        var connectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken);

        var rows = await LogAndReadAsync(new InfluxDBSinkOptions { ConnectionInfo = connectionInfo }, log => log.Information("existing bucket"));

        Assert.Equal("existing bucket", MessageOf(rows));
        Assert.Null(connectionInfo.Token);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task BlankTokenFallsBackToAllAccessToken(string token)
    {
        await CreateBucketAsync();
        var connectionInfo = CreateConnectionInfo(token, InfluxDBTestContainer.AdminToken);

        var rows = await LogAndReadAsync(new InfluxDBSinkOptions { ConnectionInfo = connectionInfo }, log => log.Information("fallback"));

        Assert.Equal("fallback", MessageOf(rows));
    }

    [Fact]
    public async Task BlankAllAccessTokenFallsBackToToken()
    {
        await CreateBucketAsync();
        var connectionInfo = CreateConnectionInfo(InfluxDBTestContainer.AdminToken, "");

        var rows = await LogAndReadAsync(new InfluxDBSinkOptions { ConnectionInfo = connectionInfo }, log => log.Information("fallback"));

        Assert.Equal("fallback", MessageOf(rows));
    }

    [Fact]
    public void InvalidTokenFailsWhenTheBucketIsChecked()
    {
        var options = new InfluxDBSinkOptions { ConnectionInfo = CreateConnectionInfo("wrong-token") };

        var ex = Assert.Throws<InfluxDbClientCreateBucketException>(() => new InfluxDBSink(options));

        Assert.IsAssignableFrom<HttpException>(ex.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExceptionsAreLogged(bool includeFullException)
    {
        var options = new InfluxDBSinkOptions
        {
            ConnectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken),
            IncludeFullException = includeFullException
        };

        var rows = await LogAndReadAsync(options, log => log.Error(new InvalidOperationException("boom"), "failed"));

        Assert.All(rows, row => Assert.Equal(nameof(InvalidOperationException), row.Tags["exceptionType"]));

        var details = rows.Where(row => row.Field == "exception").Select(row => (string)row.Value).ToList();
        if (includeFullException)
            Assert.Contains("InvalidOperationException: boom", Assert.Single(details));
        else
            Assert.Empty(details);
    }

    [Fact]
    public async Task AllLevelsAreLoggedWithTheirSeverity()
    {
        var options = new InfluxDBSinkOptions { ConnectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken) };

        var rows = await LogAndReadAsync(options, log =>
        {
            foreach (var level in Enum.GetValues<LogEventLevel>())
                log.Write(level, "message");
        });

        var severities = rows.Where(row => row.Field == "message").ToDictionary(row => row.Tags["level"]!, row => row.Tags["severity"]);

        Assert.Equal(new Dictionary<string, string?>
        {
            ["Verbose"] = "debug",
            ["Debug"] = "debug",
            ["Information"] = "info",
            ["Warning"] = "warning",
            ["Error"] = "err",
            ["Fatal"] = "emerg"
        }, severities);
    }

    [Fact]
    public async Task EventsBelowTheMinimumLevelAreNotLogged()
    {
        var options = new InfluxDBSinkOptions { ConnectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken) };

        await using (var logger = new LoggerConfiguration().WriteTo.InfluxDB(options, LogEventLevel.Error).CreateLogger())
        {
            logger.Warning("ignored");
            logger.Error("kept");
        }

        Assert.Equal("kept", MessageOf(await GetRowsAsync()));
    }

    [Fact]
    public async Task FormatProviderIsUsedToRenderMessages()
    {
        var options = new InfluxDBSinkOptions
        {
            ConnectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken),
            FormatProvider = new NumberFormatInfo { NumberDecimalSeparator = "," }
        };

        var rows = await LogAndReadAsync(options, log => log.Information("value {Value:0.00}", 1.5));

        Assert.Equal("value 1,50", MessageOf(rows));
    }

    [Fact]
    public async Task LargeBatchIsWrittenCompletely()
    {
        const int count = 2500;

        using var sut = new InfluxDBSink(new InfluxDBSinkOptions { ConnectionInfo = CreateConnectionInfo(allAccessToken: InfluxDBTestContainer.AdminToken) });

        // Distinct timestamps: InfluxDB overwrites points with the same tags and the same time.
        var start = DateTimeOffset.UtcNow.AddMinutes(-5);
        var events = Enumerable.Range(0, count)
            .Select(i => new LogEvent(start.AddMilliseconds(i), LogEventLevel.Information, null, MessageTemplate.Empty, Array.Empty<LogEventProperty>()));

        await sut.EmitBatchAsync(events);

        var rows = await GetRowsAsync();
        Assert.Equal(count, rows.Count(row => row.Field == "message"));
    }

    public static TheoryData<string, bool> Overloads => new()
    {
        { "string", false },
        { "string", true },
        { "uri", false },
        { "uri", true }
    };

    [Theory]
    [MemberData(nameof(Overloads))]
    public async Task ParametersOfEveryOverloadAreApplied(string uriKind, bool withApplication)
    {
        await CreateBucketAsync();

        var uri = new Uri($"http://127.0.0.1:{_influx.Port}");
        var org = _influx.DefaultBucket.OrgID;
        const string token = InfluxDBTestContainer.AdminToken;
        const string measurement = "custom";
        var writeTo = new LoggerConfiguration().WriteTo;

        var configuration = (uriKind, withApplication) switch
        {
            ("string", true) => writeTo.InfluxDB("app", uri.ToString(), org, _bucket, "instance", token, includeHostname: false, includeLevel: false, measurementName: measurement),
            ("string", false) => writeTo.InfluxDB(uriString: uri.ToString(), organizationId: org, bucketName: _bucket, token: token, includeHostname: false, includeLevel: false, measurementName: measurement),
            (_, true) => writeTo.InfluxDB("app", uri, org, _bucket, "instance", token, includeHostname: false, includeLevel: false, measurementName: measurement),
            (_, false) => writeTo.InfluxDB(uri, org, _bucket, token, includeHostname: false, includeLevel: false, measurementName: measurement)
        };

        await using (Logger logger = configuration.CreateLogger())
        {
            logger.Information("overload");
        }

        var rows = await _influx.GetAllRowsAsync(measurement, _bucket);

        Assert.Equal("overload", MessageOf(rows));

        var tags = rows.First().Tags;
        Assert.Equal(withApplication ? "app" : null, tags.TryGetValue("appname", out var app) ? app : null);
        Assert.Equal(withApplication ? "instance" : null, tags.TryGetValue("facility", out var facility) ? facility : null);
        Assert.Equal("info", tags["severity"]);
        Assert.DoesNotContain("hostname", tags.Keys);
        Assert.DoesNotContain("level", tags.Keys);
    }
}
