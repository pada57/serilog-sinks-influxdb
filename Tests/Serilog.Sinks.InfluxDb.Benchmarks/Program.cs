using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using DotNet.Testcontainers.Containers;
using InfluxDB.Client;
using Serilog.Sinks.InfluxDB;
using Serilog.Sinks.PeriodicBatching;

namespace Serilog.Sinks.InfluxDb.Benchmarks;

public class SerilogInfluxDBBenchmarks
{
    private ILogger Log { get; set; } = default!;

    private IContainer? _container;

    [Params(100)]
    public int N;

    [GlobalSetup]
    public async Task Setup()
    {
        _container = await InfluxDBServer.StartAsync();

        var uri = InfluxDBServer.GetUri(_container);

        using var client = new InfluxDBClient(uri.ToString(), InfluxDBServer.AdminToken);
        var organization = (await client.GetOrganizationsApi().FindOrganizationsAsync(org: InfluxDBServer.Organization)).Single();

        var loggerConfig = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.InfluxDB(new InfluxDBSinkOptions()
            {
                ApplicationName = "benchmark",
                InstanceName = "benchmarkInstance",
                ConnectionInfo = new InfluxDBConnectionInfo()
                {
                    Uri = uri,
                    BucketName = "logs",
                    OrganizationId = organization.Id,
                    CreateBucketIfNotExists = true,
                    AllAccessToken = InfluxDBServer.AdminToken,
                },
                BatchOptions = new PeriodicBatchingSinkOptions()
                {
                    BatchSizeLimit = 200
                }
            });
        Log = loggerConfig.CreateLogger();
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        // The logger is not disposed: that would wait until millions of queued events are written.
        if (_container != null)
        {
            await _container.DisposeAsync();
        }
    }

    [Benchmark]
    public void LogSomething() => Log.Error("Error {N}", N);
}

static class Program
{
    static void Main(string[] args)
    {
        BenchmarkRunner.Run<SerilogInfluxDBBenchmarks>(args: args);
    }
}