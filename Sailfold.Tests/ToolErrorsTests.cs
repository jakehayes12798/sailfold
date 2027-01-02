using Sailfold.Core.Tools;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>
/// The MCP library hides the message of every exception except <see cref="McpException">McpException</see> behind "An error occurred invoking",
/// so a tool failure must be converted to one to be readable. Pure, no database.
/// </summary>
public class ToolErrorsTests
{
    [Fact]
    public async Task A_message_written_for_the_caller_reaches_the_caller()
    {
        foreach (
            Exception written in new Exception[]
            {
                new ToolException("No provider matches 'x'. Next step: retry with an id."),
                new CallerFacing("The file is too large. Next step: send a smaller file."),
                new ArgumentException("The slug is unknown. Next step: use a listed slug."),
                new UnauthorizedAccessException(
                    "Only the person can do this. Next step: sign in as them."
                ),
            }
        )
        {
            var error = await Assert.ThrowsAsync<McpException>(() =>
                ToolErrors.RunAsync<string>("a_tool", () => throw written)
            );

            Assert.Contains(written.Message, error.Message);
            Assert.Same(written, error.InnerException);
        }
    }

    [Fact]
    public async Task An_unexpected_fault_names_its_type_and_a_log_reference_but_not_its_message()
    {
        var error = await Assert.ThrowsAsync<McpException>(() =>
            ToolErrors.RunAsync<string>("a_tool", () =>
                throw new InvalidOperationException("relation \"health.provider\" does not exist")
            )
        );

        Assert.Contains("a_tool", error.Message);
        Assert.Contains("InvalidOperationException", error.Message);
        Assert.Contains("reference", error.Message);
        Assert.Contains("server log", error.Message);
        Assert.DoesNotContain("health.provider", error.Message);
    }

    [Fact]
    public async Task An_MCP_error_passes_through_and_cancellation_is_not_an_error()
    {
        var already = new McpException("Already readable. Next step: retry.");
        var same = await Assert.ThrowsAsync<McpException>(() =>
            ToolErrors.RunAsync<string>("a_tool", () => throw already)
        );
        Assert.Same(already, same);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ToolErrors.RunAsync<string>("a_tool", () => throw new OperationCanceledException())
        );
    }

    [Fact]
    public void Saved_failure_text_keeps_caller_messages_and_drops_the_rest()
    {
        var written = new ToolException("No provider matches 'x'. Next step: retry with an id.");
        Assert.Equal(written.Message, ToolErrors.CallerText("Syncing", written));

        var text = ToolErrors.CallerText("Syncing", new IOException("synthetic-runtime-text"));

        Assert.StartsWith("Syncing failed", text);
        Assert.Contains("IOException", text);
        Assert.Contains("under reference", text);
        Assert.DoesNotContain("synthetic-runtime-text", text);
    }

    [Fact]
    public async Task A_successful_tool_returns_its_result()
    {
        Assert.Equal("done", await ToolErrors.RunAsync("a_tool", () => Task.FromResult("done")));
    }

    /// <summary>Only messages Sailfold wrote are passed on; the runtime's own go to the log.</summary>
    [Fact]
    public async Task A_message_the_runtime_wrote_is_not_shown_to_the_caller()
    {
        var folder = Directory.CreateTempSubdirectory("synthetic-tool-error-");
        try
        {
            // Opening a folder as a file is the .NET "Access to the path '...' is denied" failure.
            var denied = await Assert.ThrowsAsync<McpException>(() =>
                ToolErrors.RunAsync("a_tool", () => Task.FromResult(File.ReadAllBytes(folder.FullName)))
            );
            var argument = await Assert.ThrowsAsync<McpException>(() =>
                ToolErrors.RunAsync("a_tool", () => Task.FromResult(Path.GetFullPath(folder.FullName + "\0")))
            );

            foreach (var error in new[] { denied, argument })
            {
                Assert.DoesNotContain(folder.Name, error.Message);
                Assert.Contains("under reference", error.Message);
            }
        }
        finally
        {
            folder.Delete();
        }
    }

    private sealed class CallerFacing(string message) : Exception(message), ICallerFacingException;
}
