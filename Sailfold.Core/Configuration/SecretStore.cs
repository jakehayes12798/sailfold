using System.Text.Json;
using Sailfold.Core.Tools;
using Serilog;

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
/// A secret could not be stored, read, replaced or removed. The message is written for the caller: what the CLI or the operating system
/// said can name files and accounts on the host, so it goes to the server log only.
/// </summary>
/// <param name="message">What failed and what to do next, without command output, paths or ids.</param>
/// <param name="inner">The underlying error, kept for the log and never shown to the caller.</param>
public sealed class SecretStoreException(string message, Exception? inner = null)
    : InvalidOperationException(message, inner),
        ICallerFacingException;

/// <summary>
/// Keeps per-connection credentials in Bitwarden Secrets Manager through the <c>bws</c> CLI, which reads its machine-account token
/// from <c>BWS_ACCESS_TOKEN</c> (docs/adr/0004-secrets-stay-on-the-host.md). The CLI takes a secret's value only as an argument
/// (not on standard input or from a file), so it is part of the process's command line while the command runs. Keep the host to
/// accounts you trust, and on Linux see the <c>hidepid</c> setting in docs/quickstart-linux.md. A failure is reported as a
/// <see cref="SecretStoreException">SecretStoreException</see>, whose message holds neither the arguments nor what the CLI wrote; that
/// detail is logged, with a value echoed by the CLI and the access token removed. A call that takes longer than 30 seconds is stopped
/// and reported with a <see cref="TimeoutException">TimeoutException</see>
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
        : this(projectId, what, BwsCli.RunAsync) { }

    internal BwsSecretStore(
        string projectId,
        string what,
        Func<string[], CancellationToken, Task<(int ExitCode, string Output, string Error)>> run,
        TimeSpan? timeout = null
    )
    {
        _timeout = timeout ?? BwsCli.Timeout;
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
        if (
            json.RootElement.TryGetProperty("value", out var v)
            && v.GetString() is { Length: > 0 } s
        )
            return s;

        Log.Warning("Secrets Manager item {SecretId} for the {What} is empty", secretId, _what);
        throw new SecretStoreException(
            $"The {_what} is empty in Secrets Manager. Connect again to store a new one. The item id is in the server log."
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
            throw new SecretStoreException(
                $"bws {args[0]} {args[1]} for the {_what} did not finish within {_timeout.TotalSeconds:0.###} seconds and was stopped. Check the network connection to Bitwarden Secrets Manager, then try again. A create or edit may still have been applied.",
                new TimeoutException("bws did not finish in time.", ex)
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The operating system's message can name folders on the host.
            Log.Error(ex, "bws {Verb} {Action} could not be run for the {What}", args[0], args[1], _what);
            throw new SecretStoreException(
                $"bws {args[0]} {args[1]} could not be run for the {_what} ({ex.GetType().Name}). The full reason is in the server log. Next step: the household administrator should check that the bws CLI is installed and on the PATH of the account that runs Sailfold, then try again.",
                ex
            );
        }
        if (exitCode != 0)
        {
            var detail = error.Trim();
            if (sensitive is { Length: > 0 })
                detail = detail.Replace(sensitive, "[redacted]", StringComparison.Ordinal);
            if (Environment.GetEnvironmentVariable(BwsAccessToken.EnvironmentVariable) is { Length: > 0 } token)
                detail = detail.Replace(token, "[redacted]", StringComparison.Ordinal);
            Log.Error(
                "bws {Verb} {Action} failed for the {What} (exit {ExitCode}): {Detail}",
                args[0],
                args[1],
                _what,
                exitCode,
                detail
            );
            // DeleteAsync and its callers tell a secret that is already gone by these words, so they are carried over.
            var missing =
                (detail.Contains("404", StringComparison.Ordinal) ? " Secrets Manager answered 404." : "")
                + (detail.Contains("not found", StringComparison.OrdinalIgnoreCase) ? " The item was not found." : "");
            throw new SecretStoreException(
                $"bws {args[0]} {args[1]} failed for the {_what} (exit {exitCode}).{missing} The full reason is in the server log. Next step: the household administrator should check BWS_ACCESS_TOKEN, the project id and the machine account's project access, then try again."
            );
        }
        return output;
    }
}
