using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using System.Net.Http.Json;

/// <summary>
/// Starts InfluxDB in a container. Also compiled into the benchmark project.
/// </summary>
internal static class InfluxDBServer
{
    // Pinned: the sink only supports InfluxDB 2.x, and "latest" may move to another major version.
    private const string Image = "influxdb:2.10.3";

    public const string Username = "User";
    public const string Password = "Password";
    public const string AdminToken = "my-super-secret-admin-token";
    public const string Organization = "Org";
    public const string Bucket = "Bucket";

    public static async Task<IContainer> StartAsync()
    {
        var container = new ContainerBuilder(Image)
            .WithPortBinding(8086, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                // Not "/health": it can succeed while the API still answers 503.
                request => request.ForPort(8086).ForPath("/api/v2/setup"),
                // Starting takes a few seconds on a fast machine, but more than 10 on a slow one.
                strategy => strategy.WithTimeout(TimeSpan.FromMinutes(2))))
            .Build();

        try
        {
            await container.StartAsync();
            await SetupAsync(GetUri(container));
            return container;
        }
        catch (Exception ex)
        {
            var (stdout, stderr) = await container.GetLogsAsync();
            await container.DisposeAsync();
            throw new InvalidOperationException($"InfluxDB did not become ready. Container logs:\n{stdout}\n{stderr}", ex);
        }
    }

    public static Uri GetUri(IContainer container) => new($"http://127.0.0.1:{container.GetMappedPublicPort(8086)}");

    /// <summary>
    /// The image can do this itself (DOCKER_INFLUXDB_INIT_MODE=setup), but on a slow machine
    /// it sometimes starts too early, gets a 503 and the container exits.
    /// </summary>
    private static async Task SetupAsync(Uri uri)
    {
        using var http = new HttpClient { BaseAddress = uri };

        using var response = await http.PostAsJsonAsync("/api/v2/setup", new
        {
            username = Username,
            password = Password,
            org = Organization,
            bucket = Bucket,
            token = AdminToken
        });

        response.EnsureSuccessStatusCode();
    }
}
