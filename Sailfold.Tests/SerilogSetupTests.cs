using System.Collections.Concurrent;
using Sailfold.Core.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Sailfold.Tests;

/// <summary>The request log lines that would carry a one-time health portal sign-in code are dropped; everything else is kept.</summary>
public class SerilogSetupTests
{
    private static LogEvent Event(string path, string? query)
    {
        var props = new List<LogEventProperty> { new("Path", new ScalarValue(path)) };
        if (query is not null)
            props.Add(new LogEventProperty("QueryString", new ScalarValue(query)));
        return new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            null,
            new MessageTemplateParser().Parse("Request starting"),
            props
        );
    }

    [Theory]
    [InlineData("/health-systems/callback", "?code=abc&state=xyz")]
    [InlineData("/health-systems/connect", "?state=xyz")]
    [InlineData("/Health-Systems/Callback", "?code=abc")]
    [InlineData("/plaid/link", "?state=abc123")]
    [InlineData("/Plaid/Link", "?state=abc123")]
    [InlineData("/plaid/callback", "?state=abc123")]
    [InlineData("/smarthome/connect", "?state=abc123")]
    [InlineData("/SmartHome/Connect", "?state=abc123")]
    [InlineData("/google/connect", "?state=abc123")]
    [InlineData("/Google/Callback", "?code=abc&state=xyz")]
    [InlineData("/web/signin-callback", "?code=abc&state=xyz")]
    public void Sign_in_request_lines_with_credentials_are_dropped(string path, string query) =>
        Assert.True(SerilogSetup.CarriesSignInSecrets(Event(path, query)));

    [Theory]
    [InlineData("/mcp", "")]
    [InlineData("/mcp", "?x=1")]
    [InlineData("/healthz", null)]
    [InlineData("/health-systems/callback", "")]
    [InlineData("/health-systems/callback", null)]
    [InlineData("/plaid/link", "")]
    [InlineData("/plaid/webhook", null)]
    public void Other_request_lines_are_kept(string path, string? query) =>
        Assert.False(SerilogSetup.CarriesSignInSecrets(Event(path, query)));

    /// <summary>With every framework line on, no callback request or redirect writes its query string.</summary>
    [Fact]
    public async Task A_callback_request_writes_no_query_value_to_the_log()
    {
        var sink = new Sink();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        using var logger = SerilogSetup
            .Protect(new LoggerConfiguration().MinimumLevel.Verbose())
            .WriteTo.Sink(sink)
            .CreateLogger();
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddSerilog(logger);
        await using var app = builder.Build();
        app.MapGet("/google/connect", () => "ok");
        app.MapGet("/google/callback", () => "ok");
        app.MapGet("/web/signin-callback", () => "ok");
        app.MapGet("/health-systems/callback", (HttpContext c) =>
            Results.Redirect("http://localhost:8765/callback" + c.Request.QueryString.Value));
        await app.StartAsync();

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(app.Urls.First()),
        };
        foreach (var path in new[] { "/google/connect", "/google/callback", "/web/signin-callback", "/health-systems/callback" })
            await client.GetAsync(path + "?code=synthetic-code-value&state=synthetic-state-value");
        await app.StopAsync();

        var written = sink.Events.Select(e => e.RenderMessage() + string.Join(' ', e.Properties.Values)).ToList();
        Assert.NotEmpty(written);
        Assert.DoesNotContain(written, line => line.Contains("synthetic-code-value") || line.Contains("synthetic-state-value"));
    }

    private sealed class Sink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }

    [Fact]
    public void A_line_with_no_path_is_kept() =>
        Assert.False(
            SerilogSetup.CarriesSignInSecrets(
                new LogEvent(
                    DateTimeOffset.UtcNow,
                    LogEventLevel.Information,
                    null,
                    new MessageTemplateParser().Parse("hello"),
                    []
                )
            )
        );

    /// <summary>Only the built-in Windows default folder moves, and only away from Windows.</summary>
    /// <param name="path">The requested path.</param>
    /// <param name="isWindows">The operating system.</param>
    /// <param name="expectedFolder">The folder the file should land in, or null when the path must not change.</param>
    [Theory]
    [InlineData("C:/Dev/logs/sailfold-pets.log", false, "/synthetic/data")]
    [InlineData("C:/Dev/logs/sailfold-pets.log", true, null)]
    [InlineData("/var/log/sailfold/sailfold-gateway.log", false, null)]
    public void Default_windows_log_folder_is_replaced_off_windows(
        string path,
        bool isWindows,
        string? expectedFolder
    )
    {
        var expected = expectedFolder is null
            ? path
            : Path.Combine(expectedFolder, "Sailfold", "Logs", "sailfold-pets.log");

        Assert.Equal(expected, SerilogSetup.ResolveLogPath(path, isWindows, "/synthetic/data"));
    }
}
