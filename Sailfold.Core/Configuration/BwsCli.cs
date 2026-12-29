using System.Diagnostics;

namespace Sailfold.Core.Configuration;

/// <summary>Runs the Bitwarden Secrets Manager CLI. The one place .NET code starts <c>bws</c>.</summary>
internal static class BwsCli
{
    /// <summary>How long one call may take before it is stopped.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Runs <c>bws</c> and collects what it wrote. Cancelling stops the process.</summary>
    /// <param name="args">The arguments, which may hold a secret value.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The exit code, standard output and standard error.</returns>
    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string[] args,
        CancellationToken ct
    )
    {
        var info = new ProcessStartInfo("bws")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args)
            info.ArgumentList.Add(a);
        using var process = Process.Start(info)
            ?? throw new InvalidOperationException(
                "Could not start bws. Install the Bitwarden Secrets Manager CLI on the machine PATH."
            );
        // Both streams are drained while the process runs, so neither can fill its buffer and stall it.
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch
            { /* already gone */
            }
            throw;
        }
        return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
    }
}
