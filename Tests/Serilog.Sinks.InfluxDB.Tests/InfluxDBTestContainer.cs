using DotNet.Testcontainers.Containers;
using InfluxDB.Client;
using InfluxDB.Client.Api.Domain;
using JetBrains.Annotations;
using Serilog.Sinks.InfluxDB;

/// <summary>
/// Runs InfluxDB in a container. One instance is shared by all tests, see Assembly.cs.
/// </summary>
[PublicAPI]
public class InfluxDBTestContainer : IAsyncLifetime
{
    public const string Username = InfluxDBServer.Username;
    public const string Password = InfluxDBServer.Password;
    public const string AdminToken = InfluxDBServer.AdminToken;

    public IContainer TestContainer { get; private set; } = null!;
    public InfluxDBClient InfluxDBClient { get; private set; } = null!;
    public Bucket DefaultBucket { get; private set; } = null!;
    public ushort Port { get; private set; }

    static InfluxDBTestContainer()
    {
        Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
    }

    public async Task<ICollection<QueryResult>> GetAllRowsAsync(string measurementName = "syslog", string? bucketName = null)
    {
        var rows = await GetAllRowsRawAsync(bucketName, measurementName);

        // replace volatile values with constants to simplify testing.
        foreach (var row in rows)
        {
            switch (row.Field)
            {
                case "procid":
                case "timestamp":
                    row.Value = row.Field.ToUpperInvariant();
                    break;
            }

            if (row.Tags.ContainsKey("hostname"))
                row.Tags["hostname"] = "HOSTNAME";
        }

        return rows;
    }

    public InfluxDBConnectionInfo ConnectionInfo => new()
    {
        AllAccessToken = AdminToken,
        Uri = new Uri($"http://127.0.0.1:{Port}"),
        BucketName = DefaultBucket.Name,
        OrganizationId = DefaultBucket.OrgID
    };

    private async Task<ICollection<QueryResult>> GetAllRowsRawAsync(string? bucketName = null, string measurementName = "syslog")
    {
        bucketName ??= DefaultBucket.Name;

        var query = $"""
    from(bucket: "{bucketName}")
      |> range(start: -1h)
      |> filter(fn: (r) => r["_measurement"] == "{measurementName}")
    """;

        var result = new List<QueryResult>();

        // First query may return nothing, retry until data is available
        for (var i = 0; i < 10; i++)
        {
            await InfluxDBClient.GetQueryApi().QueryAsync(query, record =>
            {
                result.Add(new QueryResult(record));
            });

            if (result.Any())
                break;

            await Task.Delay(200);
        }

        return result;
    }

    public async ValueTask InitializeAsync()
    {
        TestContainer = await InfluxDBServer.StartAsync();

        Port = TestContainer.GetMappedPublicPort(8086);

        var address = $"http://localhost:{Port}";

        var optionsBuilder = InfluxDBClientOptions.Builder.CreateNew()
            .Url(address)
            .Org(InfluxDBServer.Organization)
            .AuthenticateToken(AdminToken);

        InfluxDBClient = new InfluxDBClient(optionsBuilder.Build());

        var bucketsApi = InfluxDBClient.GetBucketsApi();

        DefaultBucket = await bucketsApi.FindBucketByNameAsync(InfluxDBServer.Bucket);

        Assert.NotNull(DefaultBucket);
    }

    public async ValueTask DisposeAsync()
    {
        // Both are null when the container did not start.
        InfluxDBClient?.Dispose();

        if (TestContainer is not null)
            await TestContainer.DisposeAsync();

        GC.SuppressFinalize(this);
    }
}
