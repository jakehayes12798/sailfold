using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.RegularExpressions;
using Sailfold.Core.Tools;
using Sailfold.Lens.Coordination;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>
/// Argument binding failures over a real MCP client and server. No database: binding fails before any tool body runs.
/// </summary>
public sealed partial class ToolArgumentErrorTests
{
    private const string Private = "synthetic-private-value";
    private const string Id = "00000000-0000-0000-0000-000000000001";

    /// <summary>Tools covering argument types the household tools use.</summary>
    [McpServerToolType]
    private sealed class SampleTools
    {
        [McpServerTool(Name = "sample")]
        public static string Sample(Guid id, DateOnly? on = null, int count = 0, bool flag = false) =>
            "ok";

        [McpServerTool(Name = "sample_body_failure")]
        public static string BodyFailure() => throw new ArgumentException(Private);
    }

    private sealed class CapturingLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (IsEnabled(logLevel))
                Lines.Enqueue(formatter(state, exception) + exception);
        }

        public void Dispose() { }
    }

    private static async Task<(CallToolResult Result, string Logs)> CallAsync(
        string tool,
        Dictionary<string, object?> arguments
    )
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var input = new Pipe();
        var output = new Pipe();
        var logs = new CapturingLogs();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(logs));
        // The commitment service is never reached, so it needs no database.
        services.AddSingleton(new CommitmentService(null!, TimeProvider.System));
        services
            .AddMcpServer()
            .WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
            .WithTools<CommitmentTools>()
            .WithTools<SampleTools>()
            .WithRequestFilters(f =>
            {
                // Registered first, like the gateway's audit filter, so it is the outer one.
                f.AddCallToolFilter(next =>
                    async (context, token) =>
                    {
                        var outcome = await next(context, token);
                        logs.Lines.Enqueue($"outer saw error={outcome.IsError == true}");
                        return outcome;
                    }
                );
                f.AddCallToolFilter(ToolArgumentErrors.Filter);
            });
        await using var provider = services.BuildServiceProvider();
        var running = provider.GetRequiredService<McpServer>().RunAsync(stop.Token);
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                cancellationToken: stop.Token
            );
            var result = await client.CallToolAsync(
                tool,
                arguments,
                cancellationToken: stop.Token
            );
            return (result, string.Join('\n', logs.Lines));
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await running;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }

    private static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    /// <summary>The reported failure: a string where an array of strings is expected.</summary>
    [Fact]
    public async Task A_string_for_an_array_names_the_argument_and_type_without_the_value()
    {
        var (result, logs) = await CallAsync(
            "set_commitment_visibility",
            new()
            {
                ["id"] = Id,
                ["visibility"] = "selected",
                ["sharedWith"] = Private,
            }
        );

        Assert.True(result.IsError);
        Assert.Equal(
            "Invalid argument: set_commitment_visibility could not read 'sharedWith'. Expected an array where each item is a string, but received a string. Next step: call set_commitment_visibility again with 'sharedWith' in that form.",
            Text(result)
        );
        Assert.DoesNotContain(Private, logs);
        Assert.Contains("outer saw error=True", logs);
    }

    /// <summary>Each badly formed value is reported against its own argument and expected type.</summary>
    [Theory]
    [InlineData("id", Private, "a UUID string")]
    [InlineData("on", Private, "a date string in yyyy-MM-dd form")]
    [InlineData("count", Private, "a whole number")]
    [InlineData("flag", Private, "true or false")]
    public async Task A_badly_formed_value_names_the_expected_type(
        string argument,
        string value,
        string expected
    )
    {
        var arguments = new Dictionary<string, object?> { ["id"] = Id };
        arguments[argument] = value;

        var (result, logs) = await CallAsync("sample", arguments);

        Assert.True(result.IsError);
        Assert.StartsWith(
            $"Invalid argument: sample could not read '{argument}'. Expected {expected}",
            Text(result),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(Private, Text(result));
        Assert.DoesNotContain(Private, logs);
    }

    /// <summary>A required argument that was left out is named with its type.</summary>
    [Fact]
    public async Task A_missing_required_argument_is_named()
    {
        var (result, _) = await CallAsync("set_commitment_visibility", new() { ["id"] = Id });

        Assert.True(result.IsError);
        Assert.StartsWith(
            "Invalid argument: set_commitment_visibility requires 'visibility', which was not supplied. Expected a string.",
            Text(result),
            StringComparison.Ordinal
        );
    }

    /// <summary>A value the library accepts, such as a number sent as a string, is still accepted.</summary>
    [Fact]
    public async Task Accepted_values_are_not_rejected()
    {
        var (result, _) = await CallAsync("sample", new() { ["id"] = Id, ["count"] = "3" });

        Assert.NotEqual(true, result.IsError);
    }

    /// <summary>A failure that is not about binding is left as it was, so server detail does not reach the caller.</summary>
    [Fact]
    public async Task Other_failures_pass_through()
    {
        var (result, _) = await CallAsync("sample_body_failure", []);

        Assert.True(result.IsError);
        Assert.DoesNotContain("Invalid argument", Text(result));
        Assert.DoesNotContain(Private, Text(result));
    }

    [GeneratedRegex(@"AddMcpServer\(")]
    private static partial Regex ServerRegistration();

    /// <summary>Every program that starts an MCP server, the gateway and each local Lens, registers the filter.</summary>
    [Fact]
    public void Every_MCP_server_registers_the_filter()
    {
        var root = new DirectoryInfo(TestRepository.Root());

        var servers = root
            .GetDirectories("Sailfold.*")
            .Where(project => project.Name != "Sailfold.Tests")
            .Select(project => Path.Combine(project.FullName, "Program.cs"))
            .Where(path => File.Exists(path) && ServerRegistration().IsMatch(File.ReadAllText(path)))
            .ToList();

        Assert.True(servers.Count >= 4, $"Expected at least 4 MCP servers, found {servers.Count}.");
        // The Gateway's filters live in one class, which /mcp and the web chat share.
        var shared = File.ReadAllText(Path.Combine(root.FullName, "Sailfold.Gateway", "GatewayToolFilters.cs"));
        Assert.Contains("ToolArgumentErrors.Filter", shared);
        Assert.All(servers, path =>
        {
            var program = File.ReadAllText(path);
            Assert.True(
                program.Contains("ToolArgumentErrors.Filter", StringComparison.Ordinal)
                    || program.Contains("GatewayToolFilters.Add", StringComparison.Ordinal),
                $"{path} registers an MCP server without the argument error filter."
            );
        });
    }
}
