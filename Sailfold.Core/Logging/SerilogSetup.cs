using Serilog;
using Serilog.Events;

namespace Sailfold.Core.Logging;

/// <summary>
/// Configures the shared Serilog pipeline (file + Seq, optionally console) used by every Lens.
/// </summary>
public static class SerilogSetup
{
    /// <summary>
    /// True for ASP.NET request lines whose query string carries a one-use credential. The portal returns its authorization
    /// code and state to <c>/health-systems/callback</c>; the Plaid link page carries a one-use state in <c>/plaid/link</c>, and
    /// the Home Assistant pages in <c>/smarthome/connect</c> and <c>/smarthome/confirm</c>.
    /// Drop those lines from every sink; the handlers log safe outcome details separately.
    /// </summary>
    public static bool CarriesSignInSecrets(LogEvent logEvent) =>
        logEvent.Properties.TryGetValue("Path", out var path)
        && path is ScalarValue { Value: string p }
        && (
            p.StartsWith("/health-systems/callback", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("/plaid/", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("/smarthome/connect", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("/smarthome/confirm", StringComparison.OrdinalIgnoreCase)
        )
        && logEvent.Properties.TryGetValue("QueryString", out var query)
        && query is ScalarValue { Value: string { Length: > 0 } };

    private const string WindowsLogFolder = "C:/Dev/logs/";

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
            ? Path.Combine(localData, "GuardianEye", "Logs", path[WindowsLogFolder.Length..])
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
    /// <param name="path">The log file path, passed through <see cref="ResolveLogPath">ResolveLogPath</see>.</param>
    /// <param name="serverUrl">The Seq server URL. If you don't have Seq installed, get it from
    /// https://datalust.co/download.</param>
    public static void Configure(
        bool includeConsoleSink,
        string path,
        string serverUrl = "http://localhost:5341",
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
            .WriteTo.Seq(serverUrl);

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
