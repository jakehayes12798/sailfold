using System.ComponentModel;
using ModelContextProtocol;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Sailfold.Tests;

/// <summary>What a caller and the server log are told when Secrets Manager fails. Not run beside other tests, because it replaces the global logger.</summary>
[Collection(nameof(ToolCallLoggingTests))]
public sealed class SecretStoreErrorTests
{
    private const string HostDetail = @"C:\synthetic\host\path\bws.state";

    private sealed class Sink : ILogEventSink
    {
        public List<string> Lines { get; } = [];

        public void Emit(LogEvent logEvent) =>
            Lines.Add(logEvent.RenderMessage() + " " + logEvent.Exception);
    }

    /// <summary>Command output and start errors reach the log, and the caller gets the failed step and the next one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tool_caller_gets_the_next_step_and_the_log_gets_the_detail(bool cannotStart)
    {
        var store = new BwsSecretStore(
            "synthetic-project",
            "Home Assistant access token",
            (_, _) =>
                cannotStart
                    ? Task.FromException<(int, string, string)>(new Win32Exception("no program in " + HostDetail))
                    : Task.FromResult((1, "", "could not open " + HostDetail))
        );

        var (error, log) = await CallAsync(() => store.ReadAsync("synthetic-id", CancellationToken.None));

        Assert.Contains("secret get", error.Message);
        Assert.Contains("Home Assistant access token", error.Message);
        Assert.Contains("Next step", error.Message);
        Assert.DoesNotContain("synthetic\\host", error.Message);
        Assert.Contains(log, line => line.Contains("synthetic\\host"));
    }

    /// <summary>A secret that is already gone is still recognized, so removing it again succeeds.</summary>
    [Theory]
    [InlineData("404 " + HostDetail)]
    [InlineData("secret not found " + HostDetail)]
    public async Task A_missing_secret_is_still_recognized(string cliError)
    {
        var store = new BwsSecretStore("synthetic-project", "saved sign-in", (_, _) => Task.FromResult((1, "", cliError)));

        await store.DeleteAsync("synthetic-id", CancellationToken.None);
    }

    private static async Task<(McpException Error, List<string> Log)> CallAsync(Func<Task<string>> call)
    {
        var sink = new Sink();
        var previous = Log.Logger;
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        Log.Logger = logger;
        try
        {
            var error = await Assert.ThrowsAsync<McpException>(() => ToolErrors.RunAsync("sync_smart_home", call));
            return (error, sink.Lines);
        }
        finally
        {
            Log.Logger = previous;
        }
    }
}
