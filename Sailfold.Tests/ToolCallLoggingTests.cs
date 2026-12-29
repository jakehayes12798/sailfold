using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Sailfold.Tests;

/// <summary>Runs alone, because it replaces the process-wide logger.</summary>
[CollectionDefinition(nameof(ToolCallLoggingTests), DisableParallelization = true)]
public sealed class ToolCallLoggingCollection;

/// <summary>A tool call through the gateway's filters is audited without what was asked or answered.</summary>
[Collection(nameof(ToolCallLoggingTests))]
public sealed class ToolCallLoggingTests
{
    [McpServerToolType]
    private sealed class EchoTool
    {
        [McpServerTool(Name = "search_email", ReadOnly = true), Description("Searches email.")]
        public string SearchEmail(string account, string query) => "synthetic-result-value for " + query;
    }

    /// <summary>Neither the arguments nor the result of a call reach the log, at any level.</summary>
    [Fact]
    public async Task A_tool_call_logs_its_name_and_outcome_and_neither_arguments_nor_result()
    {
        var sink = new Sink();
        var previous = Log.Logger;
        using var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(sink).CreateLogger();
        Log.Logger = logger;
        try
        {
            var model = new LocalChatTests.FakeModel()
                .Calls(("search_email", new { account = "synthetic-account-value", query = "synthetic-query-value" }))
                .Says("Done.");
            var answer = await LocalChatTests.Ask(
                model,
                LocalChatTests.Member("read"),
                tools: (services, server) =>
                {
                    services.AddLogging(logging => logging.AddSerilog(logger));
                    server.WithTools<EchoTool>();
                }
            );
            Assert.Contains("synthetic-result-value", Assert.Single(answer.Sources).Records);
        }
        finally
        {
            Log.Logger = previous;
        }

        var written = sink.Events.Select(e => e.RenderMessage() + string.Join(' ', e.Properties.Values) + e.Exception).ToList();
        Assert.Contains(written, line => line.Contains("AUDIT tool") && line.Contains("search_email"));
        foreach (var value in new[] { "synthetic-account-value", "synthetic-query-value", "synthetic-result-value" })
            Assert.DoesNotContain(written, line => line.Contains(value));
    }

    private sealed class Sink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}
