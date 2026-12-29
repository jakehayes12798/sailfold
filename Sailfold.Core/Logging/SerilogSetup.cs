using Serilog;
using Serilog.Events;

namespace Sailfold.Core.Logging;

/// <summary>
/// Configures the shared Serilog pipeline (file + Seq, optionally console) used by every Lens.
/// </summary>
public static class SerilogSetup
{
    /// <summary>The path prefixes whose query strings carry one-use sign-in values.</summary>
    private static readonly string[] SignInPaths =
    [
        "/google/",
        "/health-systems/",
        "/plaid/",
        "/smarthome/confirm",
        "/smarthome/connect",
        "/web/signin",
    ];

    /// <summary>
    /// True for ASP.NET log lines that hold a sign-in value: a request line for one of the sign-in or provider callback
    /// addresses that has a query string, or a redirect line whose destination has one. Drop those lines from every sink; the
    /// handlers log safe outcome details separately.
    /// </summary>
    /// <param name="logEvent">The line being written.</param>
    /// <returns>True when the line must not be written.</returns>
    public static bool CarriesSignInSecrets(LogEvent logEvent) =>
        (Text(logEvent, "Destination")?.Contains('?') ?? false)
        || Text(logEvent, "Path") is { } path
            && SignInPaths.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            && Text(logEvent, "QueryString") is { Length: > 0 };

    private static string? Text(LogEvent logEvent, string property) =>
        logEvent.Properties.TryGetValue(property, out var value) && value is ScalarValue scalar
            ? scalar.Value?.ToString()
            : null;

    /// <summary>The local Seq server that receives the logs. Seq is optional: https://datalust.co/download.</summary>
    private const string SeqServerUrl = "http://localhost:5341";

    private const string WindowsLogFolder = "C:/Dev/logs/";

    /// <summary>The Gateway's log file when <c>Sailfold:Logging:FilePath</c> is not set.</summary>
    public const string DefaultGatewayLogPath = WindowsLogFolder + "sailfold-gateway.log";

    /// <summary>
    /// Replaces the built-in Windows default log folder on other operating systems, where <c>C:/Dev/logs</c> would be a
    /// relative folder named <c>C:</c> under the working directory. Windows paths and configured paths are returned unchanged.
    /// </summary>
    /// <param name="path">The log file path a program asked for.</param>
    /// <param name="isWindows">Whether the program runs on Windows.</param>
    /// <param name="localData">The user's local application data folder.</param>
    /// <returns>The path to log to.</returns>
    public static string ResolveLogPath(string path, bool isWindows, string localData) =>
        !isWindows && path.StartsWith(WindowsLogFolder, StringComparison.Ordinal)
            ? Path.Combine(localData, "Sailfold", "Logs", path[WindowsLogFolder.Length..])
            : path;

    /// <summary>Where a log file asked for at <paramref name="path">path</paramref> is really written on this machine.</summary>
    /// <param name="path">The log file path a program asked for.</param>
    /// <returns>The path to log to.</returns>
    public static string ResolveLogPath(string path) =>
        ResolveLogPath(
            path,
            OperatingSystem.IsWindows(),
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify
            )
        );

    /// <summary>
    /// Builds and installs <see cref="Log.Logger">Log.Logger</see>.
    /// </summary>
    /// <param name="includeConsoleSink">Whether to also log to the console. Must be false in MCP stdio server
    /// mode, since stdout is the MCP transport.</param>
    /// <param name="path">The log file path, passed through <see cref="ResolveLogPath(string)">ResolveLogPath</see>.</param>
    /// <param name="minimumLevel">The lowest level written to the log.</param>
    /// <param name="quietFrameworkCategories">Whether to raise the minimum level for noisy framework categories.</param>
    public static void Configure(
        bool includeConsoleSink,
        string path,
        LogEventLevel minimumLevel = LogEventLevel.Debug,
        bool quietFrameworkCategories = false
    )
    {
        path = ResolveLogPath(path);
        string outputTemplate =
            @"[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}";

        var loggerConfiguration = new LoggerConfiguration().MinimumLevel.Is(minimumLevel);
        if (quietFrameworkCategories)
        {
            loggerConfiguration.MinimumLevel.Override(
                "Microsoft.AspNetCore",
                LogEventLevel.Warning
            );
            loggerConfiguration.MinimumLevel.Override(
                "Microsoft.EntityFrameworkCore.Database.Command",
                LogEventLevel.Warning
            );
        }

        loggerConfiguration = Protect(loggerConfiguration)
            .WriteTo.File(
                formatter: new Serilog.Formatting.Compact.RenderedCompactJsonFormatter(),
                path,
                rollingInterval: RollingInterval.Day
            )
            .WriteTo.Seq(SeqServerUrl);

        if (includeConsoleSink)
        {
            loggerConfiguration = loggerConfiguration.WriteTo.Console(
                outputTemplate: outputTemplate,
                theme: Serilog.Sinks.SystemConsole.Themes.AnsiConsoleTheme.Code
            );
        }

        Log.Logger = loggerConfiguration.CreateLogger();
    }

    /// <summary>The rules that keep secrets out of every sink. Every logger of the Gateway is built through it.</summary>
    /// <param name="configuration">The logger being built.</param>
    /// <returns>The same configuration.</returns>
    public static LoggerConfiguration Protect(LoggerConfiguration configuration) =>
        configuration
            .Enrich.FromLogContext()
            .Enrich.With<WebhookTokenRedactor>()
            .Filter.ByExcluding(CarriesSignInSecrets);
}
