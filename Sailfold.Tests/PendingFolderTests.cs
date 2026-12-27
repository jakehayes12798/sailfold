using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>
/// A file the caller cannot import from the Pending folder, reported through the tool error wrapper: the caller gets the cause and
/// the next step, not an unexpected server error. No database.
/// </summary>
public sealed class PendingFolderTests : IDisposable
{
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".json"] = "application/json",
    };

    private readonly string _root = Directory.CreateTempSubdirectory("sailfold-pending-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Each rejection names its cause and a next step.</summary>
    [Theory]
    [InlineData("synthetic-missing.json", -1, "No file named 'synthetic-missing.json' is in the Pending folder")]
    [InlineData("synthetic.exe", 1, "Unsupported file type '.exe'. Allowed: .json")]
    [InlineData("synthetic-large.json", PendingFolder.MaxBytes + 1, "larger than 50 MB")]
    public async Task A_rejected_file_reaches_the_caller_with_the_cause_and_next_step(
        string fileName,
        long length,
        string cause
    )
    {
        if (length >= 0)
        {
            var pending = Directory.CreateDirectory(Path.Combine(_root, "Pending")).FullName;
            using var file = File.Create(Path.Combine(pending, fileName));
            file.SetLength(length);
        }

        var error = await Assert.ThrowsAsync<McpException>(() =>
            ToolErrors.RunAsync("import_health_file", () =>
                PendingFolder.ReadAsync(_root, fileName, Allowed)
            )
        );

        Assert.Contains(cause, error.Message);
        Assert.Contains("Next step:", error.Message);
        Assert.DoesNotContain("unexpected server error", error.Message);
    }
}
