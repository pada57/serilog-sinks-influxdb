using InfluxDB.Client;
using InfluxDB.Client.Api.Domain;

namespace Serilog.Sinks.InfluxDB.Tests;

/// <summary>
/// Gives every test its own empty bucket in the shared InfluxDB.
/// </summary>
public abstract class InfluxDBTestBase : IAsyncLifetime
{
    protected const string AdminToken = InfluxDBTestContainer.AdminToken;

    private readonly InfluxDBTestContainer _influx;

    protected InfluxDBTestBase(InfluxDBTestContainer influx) => _influx = influx;

    protected ushort Port => _influx.Port;
    protected InfluxDBClient InfluxDBClient => _influx.InfluxDBClient;
    protected Bucket DefaultBucket { get; private set; } = null!;

    protected InfluxDBConnectionInfo ConnectionInfo
    {
        get
        {
            var connectionInfo = _influx.ConnectionInfo;
            connectionInfo.BucketName = DefaultBucket.Name;
            return connectionInfo;
        }
    }

    protected Task<ICollection<QueryResult>> GetAllRowsAsync(string measurementName = "syslog") =>
        _influx.GetAllRowsAsync(measurementName, DefaultBucket.Name);

    public async ValueTask InitializeAsync()
    {
        DefaultBucket = await InfluxDBClient.GetBucketsApi()
            .CreateBucketAsync($"bucket-{Guid.NewGuid():N}", _influx.DefaultBucket.OrgID, TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}
