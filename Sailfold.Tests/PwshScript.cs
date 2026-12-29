using System.Diagnostics;

namespace Sailfold.Tests;

/// <summary>Runs a PowerShell script for a test, and stops it when it takes too long.</summary>
internal static class PwshScript
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Runs <c>pwsh -NoProfile -NonInteractive -File</c> and captures what it prints.</summary>
    /// <param name="scriptPath">The script's full path.</param>
    /// <param name="arguments">The arguments passed to the script.</param>
    /// <param name="configure">Changes the start settings, such as the environment.</param>
    /// <param name="timeout">How long the script may run. Five minutes when not given.</param>
    /// <returns>The exit code, standard output and standard error.</returns>
    /// <exception cref="TimeoutException">The script was still running after the timeout, and was stopped.</exception>
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string scriptPath,
        IEnumerable<string>? arguments = null,
        Action<ProcessStartInfo>? configure = null,
        TimeSpan? timeout = null
    )
    {
        Assert.True(File.Exists(scriptPath), $"Expected a PowerShell script at '{scriptPath}'.");
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in (string[])["-NoProfile", "-NonInteractive", "-File", scriptPath, .. arguments ?? []])
        {
            start.ArgumentList.Add(argument);
        }

        configure?.Invoke(start);
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var limit = timeout ?? DefaultTimeout;
        using var cancellation = new CancellationTokenSource(limit);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(
                $"'{Path.GetFileName(scriptPath)}' was still running after {limit.TotalSeconds:0} seconds and was stopped. "
                    + "Look for a prompt, a network call or a loop in the script, or pass a longer timeout."
            );
        }

        return (process.ExitCode, await output, await error);
    }
}
