using System.Diagnostics;
using System.Text.Json;

namespace Sailfold.Core.Configuration;

/// <summary>Stores, reads, replaces and removes secrets such as per-connection refresh tokens, which are never kept in the database.</summary>
public interface ISecretStore
{
    /// <summary>Stores a new secret and returns its id.</summary>
    /// <param name="name">A name that holds no personal data.</param>
    /// <param name="value">The secret value.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The new secret's id.</returns>
    Task<string> CreateAsync(string name, string value, CancellationToken ct);

    /// <summary>Reads a secret's value.</summary>
    /// <param name="secretId">The secret's id.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The value.</returns>
    Task<string> ReadAsync(string secretId, CancellationToken ct);

    /// <summary>Replaces a secret's value.</summary>
    /// <param name="secretId">The secret's id.</param>
    /// <param name="value">The new value.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>A task that completes when the value is stored.</returns>
    Task WriteAsync(string secretId, string value, CancellationToken ct);

    /// <summary>Permanently removes a secret. Removing one that is already gone succeeds.</summary>
    /// <param name="secretId">The secret's id.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>A task that completes when the secret is gone.</returns>
    Task DeleteAsync(string secretId, CancellationToken ct);
}

/// <summary>
/// Keeps per-connection credentials in Bitwarden Secrets Manager through the <c>bws</c> CLI, which reads its machine-account token
/// from <c>BWS_ACCESS_TOKEN</c> (docs/adr/0004-secrets-stay-on-the-host.md). The CLI takes a secret's value only as an argument
/// (not on standard input or from a file), so it is part of the process's command line while the command runs. Keep the host to
/// accounts you trust, and on Linux see the <c>hidepid</c> setting in docs/quickstart-linux.md. Error messages never repeat the
/// arguments, and a value echoed by the CLI is removed from them. A call that takes longer than 30 seconds is stopped and reported as
/// an <see cref="InvalidOperationException">InvalidOperationException</see> with a <see cref="TimeoutException">TimeoutException</see>
/// inside; an <see cref="OperationCanceledException">OperationCanceledException</see> means only that the caller cancelled.
/// </summary>
public class BwsSecretStore : ISecretStore
{
    private readonly string _projectId;
    private readonly string _what;
    private readonly Func<
        string[],
        CancellationToken,
        Task<(int ExitCode, string Output, string Error)>
    > _run;
    private readonly TimeSpan _timeout;

    /// <summary>Creates a store that runs the real <c>bws</c> CLI.</summary>
    /// <param name="projectId">The Secrets Manager project new secrets are created in.</param>
    /// <param name="what">What is stored, such as <c>Plaid access token</c>, used in error messages.</param>
    public BwsSecretStore(string projectId, string what = "saved sign-in")
        : this(projectId, what, RunBwsAsync) { }

    internal BwsSecretStore(
        string projectId,
        string what,
        Func<string[], CancellationToken, Task<(int ExitCode, string Output, string Error)>> run,
        TimeSpan? timeout = null
    )
    {
        _timeout = timeout ?? TimeSpan.FromSeconds(30);
        _projectId = projectId;
        _what = what;
        _run = run;
    }

    /// <inheritdoc />
    public async Task<string> CreateAsync(string name, string value, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(
            await RunAsync(["secret", "create", name, value, _projectId], value, ct)
        );
        return
            json.RootElement.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } s
            ? s
            : throw new InvalidOperationException(
                $"Secrets Manager did not return an id for the new {_what}. Check the bws version and the project id, then try again."
            );
    }

    /// <inheritdoc />
    public async Task<string> ReadAsync(string secretId, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(await RunAsync(["secret", "get", secretId], null, ct));
        return
            json.RootElement.TryGetProperty("value", out var v)
            && v.GetString() is { Length: > 0 } s
            ? s
            : throw new InvalidOperationException(
                $"The {_what} is empty in Secrets Manager (item '{secretId}'). Connect again to store a new one."
            );
    }

    /// <inheritdoc />
    public async Task WriteAsync(string secretId, string value, CancellationToken ct) =>
        await RunAsync(["secret", "edit", "--value", value, secretId], value, ct);

    /// <inheritdoc />
    public async Task DeleteAsync(string secretId, CancellationToken ct)
    {
        try
        {
            await RunAsync(["secret", "delete", secretId], null, ct);
        }
        catch (InvalidOperationException ex)
            when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("404", StringComparison.Ordinal)
            ) { }
    }

    private async Task<string> RunAsync(string[] args, string? sensitive, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        int exitCode;
        string output,
            error;
        try
        {
            (exitCode, output, error) = await _run(args, limit.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"bws {args[0]} {args[1]} for the {_what} did not finish within {_timeout.TotalSeconds:0.###} seconds and was stopped. Check the network connection to Bitwarden Secrets Manager, then try again. A create or edit may still have been applied.",
                new TimeoutException("bws did not finish in time.", ex)
            );
        }
        if (exitCode != 0)
        {
            var detail = error.Trim();
            if (sensitive is { Length: > 0 })
                detail = detail.Replace(sensitive, "[redacted]", StringComparison.Ordinal);
            throw new InvalidOperationException(
                $"bws {args[0]} {args[1]} failed for the {_what} (exit {exitCode}): {detail} Check BWS_ACCESS_TOKEN, the project id and the machine account's project access."
            );
        }
        return output;
    }

    private static async Task<(int, string, string)> RunBwsAsync(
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
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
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
        return (process.ExitCode, await output, await error);
    }
}
