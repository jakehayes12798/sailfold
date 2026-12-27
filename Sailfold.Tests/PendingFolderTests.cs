using System.Diagnostics;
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

    /// <summary>A linked Pending or Processed folder is refused with a readable cause that does not show the host path.</summary>
    [Theory]
    [InlineData("Pending")]
    [InlineData("Processed")]
    public async Task A_linked_import_folder_reaches_the_caller_with_the_cause_and_next_step(string folder)
    {
        var target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        Link(Path.Combine(_root, folder), target);

        var error = await Assert.ThrowsAsync<McpException>(() =>
            ToolErrors.RunAsync("import_call_recording", () =>
                PendingFolder.ReadAsync(_root, "synthetic.json", Allowed)
            )
        );

        Assert.Contains($"The {folder} folder is a symbolic link or reparse point", error.Message);
        Assert.Contains("Next step:", error.Message);
        Assert.DoesNotContain(_root, error.Message);
        Assert.DoesNotContain("unexpected server error", error.Message);
    }

    // A junction needs no special rights on Windows, where creating a symbolic link does.
    private static void Link(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }
        using var process = Process.Start(
            new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { RedirectStandardOutput = true }
        )!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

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
