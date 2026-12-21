using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Serilog.Debugging;
using System.CommandLine;
using System.Diagnostics;

namespace Serilog.Sinks.InfluxDB.Console.AppSettings;

class Program
{
    public static IConfiguration Configuration { get; } = new ConfigurationBuilder()
        .SetBasePath(Directory.GetCurrentDirectory())
        .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
        .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", optional: true)
        .AddUserSecrets<Program>()
        .AddEnvironmentVariables()
        .Build();


    static async Task<int> Main(string[] args)
    {
        var numberOption = new Option<int?>("--number", "-n")
        {
            Description = "Number of log entries to create"
        };

        var root = new RootCommand("$ TestConsole.exe --number 10") { numberOption };

        root.SetAction(async (parseResult, cancellationToken) =>
        {
            using var host = CreateHost();

            await host.StartAsync(cancellationToken);

            // The command line wins over the "Sample" configuration section.
            var options = host.Services.GetRequiredService<IOptions<SampleOptions>>().Value;
            options.Number = parseResult.GetValue(numberOption) ?? options.Number;

            Run(options);

            await host.StopAsync(cancellationToken);
        });

        return await root.Parse(args).InvokeAsync();
    }

    private static IHost CreateHost()
    {
        SelfLog.Enable(System.Console.Out);

        return Host.CreateDefaultBuilder()
            .UseSerilog((hostingContext, loggerConfiguration) =>
            {
                loggerConfiguration.ReadFrom.Configuration(hostingContext.Configuration)
                    .Enrich.WithReleaseNumber();
            })
            .ConfigureAppConfiguration((_, config) =>
            {
                config.Sources.Clear();
                config.AddConfiguration(Configuration);
            })
            .ConfigureServices((hostContext, services) =>
            {
                services.AddOptions<SampleOptions>()
                    .Bind(hostContext.Configuration.GetSection(SampleOptions.Sample));
            })
            .Build();
    }

    private static void Run(SampleOptions options)
    {
        var sw = Stopwatch.StartNew();

        for (var i = 0; i < options.Number; ++i)
        {
            Log.Information($"Hello, InfluxDB logger! i => {i}");
            Log.Warning("Warning, what is it ?");
            Log.Error($"Error, when ? {DateTime.Now}");
            Log.Debug($"var i => {i}");
        }

        Log.CloseAndFlush();

        sw.Stop();

        System.Console.WriteLine($"Elapsed: {sw.ElapsedMilliseconds} ms");

        System.Console.WriteLine("Press any key to exit...");
        System.Console.ReadKey(true);
    }
}
