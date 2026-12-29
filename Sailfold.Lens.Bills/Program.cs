using System;
using System.Reflection;
using Sailfold.Core.Configuration;
using Sailfold.Core.Logging;
using Sailfold.Core.Tools;
using Sailfold.Lens.Bills.Interfaces;
using Sailfold.Lens.Bills.Models;
using Sailfold.Lens.Bills.Services;
using Sailfold.Lens.Bills.Sources;
using Sailfold.Lens.Bills.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Serilog;

namespace Sailfold.Lens.Bills;

internal static class Program
{
    public static async Task Main(string[] args)
    {
        if (args.Contains("--migrate"))
        {
            using var services = BuildServiceProvider();
            await services.GetRequiredService<BillHistory>().MigrateAsync();
            Console.WriteLine("Bills database is up to date.");
        }
        else if (args.Contains("--console"))
        {
            await RunConsoleAsync();
        }
        else
        {
            await RunMcpServerAsync();
        }
    }

    // --== CONSOLE MODE (manual, one-shot run with console + Seq logging) ==-- //

    private static async Task RunConsoleAsync()
    {
        Console.WriteLine("Starting Bills Lens...");

        SerilogSetup.Configure(includeConsoleSink: true, path: LogPath);
        using var serviceProvider = BuildServiceProvider();

        var orchestrator = serviceProvider.GetRequiredService<BillsOrchestrator>();
        try
        {
            var results = await orchestrator.RunAllAsync();

            results = results.OrderBy(r => r.DueDate).ToList();

            Report(results, Console.Out, Log.Logger);
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    /// <summary>
    /// Shows each bill on the console. The log, which goes to disk and Seq, gets only the source and whether it succeeded.
    /// </summary>
    /// <param name="bills">The fetched bills.</param>
    /// <param name="console">Where the details are shown.</param>
    /// <param name="log">The logger.</param>
    internal static void Report(IEnumerable<BillReport> bills, TextWriter console, Serilog.ILogger log)
    {
        console.WriteLine("--- RESULTS ---");
        foreach (var bill in bills)
        {
            console.WriteLine(
                $"{bill.Name}: {bill.AmountDue:c} due {bill.DueDate:d}{(bill.IsCached ? " (stored)" : "")} {bill.PaymentUrl} {bill.Message}"
            );
            log.Information("Bill source {Source} finished, success {Success}", bill.Name, bill.Success);
        }
    }

    private static ServiceProvider BuildServiceProvider()
    {
        var serviceProvider = new ServiceCollection()
            // --== CONFIG ==-- //
            .AddSingleton(BuildConfiguration())
            // --== LOGGING ==-- //
            .AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.AddSerilog();
            })
            // --== ORCHESTRATOR ==-- //
            .AddSingleton(sp =>
                NpgsqlDataSource.Create(
                    DatabaseConnection.Resolve(
                        sp.GetRequiredService<IConfiguration>(),
                        "Sailfold.Lens.Bills"
                    )
                )
            )
            .AddSingleton<BillHistory>()
            .AddSingleton<BillsOrchestrator>()
            // --== SOURCES ==-- //
            .AddSingleton<IBillSource, FirstEnergyBillSource>()
            .AddSingleton<IBillSource, ExampleBillSource>()
            .AddSingleton<IBillSource, FamilyMobileBillSource>()
            // --== FINALIZE ==-- //
            .BuildServiceProvider();

        return serviceProvider;
    }

    // --== MCP SERVER MODE (stdio; this is what Claude/other MCP clients launch) ==-- //

    private static async Task RunMcpServerAsync()
    {
        // No console sink here: stdout is the MCP transport, so only File + Seq logging is safe.
        SerilogSetup.Configure(includeConsoleSink: false, path: LogPath);

        var builder = Host.CreateApplicationBuilder();
        builder
            .Configuration.AddUserSecrets(Assembly.GetExecutingAssembly())
            .AddSecretsManager(LoadSecretMappings());

        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog();

        builder
            .Services
            // --== ORCHESTRATOR ==-- //
            .AddSingleton(sp =>
                NpgsqlDataSource.Create(
                    DatabaseConnection.Resolve(
                        sp.GetRequiredService<IConfiguration>(),
                        "Sailfold.Lens.Bills"
                    )
                )
            )
            .AddSingleton<BillHistory>()
            .AddSingleton<IBillHistoryAccess, HostBillHistoryAccess>()
            .AddSingleton<BillsOrchestrator>()
            // --== SOURCES ==-- //
            .AddSingleton<IBillSource, FirstEnergyBillSource>()
            .AddSingleton<IBillSource, ExampleBillSource>()
            .AddSingleton<IBillSource, FamilyMobileBillSource>();

        WithBillsTools(builder.Services.AddMcpServer().WithStdioServerTransport())
            .WithRequestFilters(f => f.AddCallToolFilter(ToolArgumentErrors.Filter));

        try
        {
            await builder.Build().RunAsync();
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    /// <summary>
    /// Registers every tool the stdio server exposes: the live refresh in this assembly, and stored history, which has its own
    /// project so the gateway can host it without this one.
    /// </summary>
    /// <param name="builder">The MCP server builder to add the tools to.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static IMcpServerBuilder WithBillsTools(IMcpServerBuilder builder) =>
        builder.WithToolsFromAssembly(typeof(BillsTool).Assembly).WithTools<BillHistoryTools>();

    // --== SHARED ==-- //

    private const string LogPath = "C:/Dev/logs/sailfold-bills.log";

    // Bitwarden Secrets Manager secret IDs live in User Secrets (or environment variables), not in source:
    //   Sailfold:Lens:Bills:SecretIds:FirstEnergy.Username = <secret id>
    // The key after "SecretIds:" is the config key the secret value is written to, with "." standing in for ":".
    // See docs/adr/0004-secrets-stay-on-the-host.md and scripts/setup-bitwarden-secrets-manager.sh.
    private static SecretMapping[] LoadSecretMappings()
    {
        var ids = new ConfigurationBuilder()
            .AddUserSecrets(Assembly.GetExecutingAssembly())
            .AddEnvironmentVariables()
            .Build();
        return ids.GetSection("Sailfold:Lens:Bills:SecretIds")
            .GetChildren()
            .Where(c => !string.IsNullOrWhiteSpace(c.Value))
            .Select(c => new SecretMapping(c.Value!, c.Key.Replace(".", ":")))
            .ToArray();
    }

    private static IConfiguration BuildConfiguration() =>
        new ConfigurationBuilder()
            .AddUserSecrets(Assembly.GetExecutingAssembly())
            .AddEnvironmentVariables()
            .AddSecretsManager(LoadSecretMappings())
            .Build();
}
