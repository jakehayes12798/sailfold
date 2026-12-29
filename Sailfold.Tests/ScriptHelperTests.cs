namespace Sailfold.Tests;

/// <summary>Checks the shared helpers of the host scripts and of the tests that run scripts.</summary>
public sealed class ScriptHelperTests
{
    /// <summary>Runs <c>ScriptHelpers.Tests.ps1</c>: connection strings, passwords, finding psql and no copied helpers.</summary>
    [Fact]
    public async Task Shared_script_helper_checks_pass()
    {
        var (exitCode, output, error) = await PwshScript.RunAsync(
            Path.Combine(TestRepository.Root(), "Sailfold.Tests", "ScriptHelpers.Tests.ps1")
        );

        Assert.True(exitCode == 0, $"The script helper checks failed with exit code {exitCode}.{Environment.NewLine}{output}{Environment.NewLine}{error}");
        Assert.Contains("Script helper checks passed", output);
    }

    /// <summary>A script that hangs is stopped and reported, instead of stalling the test run.</summary>
    [Fact]
    public async Task A_script_that_runs_too_long_is_stopped()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sailfold-hang-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(path, "Start-Sleep -Seconds 120");
        try
        {
            var exception = await Assert.ThrowsAsync<TimeoutException>(
                () => PwshScript.RunAsync(path, timeout: TimeSpan.FromSeconds(2))
            );

            Assert.Contains("was stopped", exception.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
