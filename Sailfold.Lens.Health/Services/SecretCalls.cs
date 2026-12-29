using Sailfold.Core.Tools;
using Serilog;

namespace Sailfold.Lens.Health.Services;

/// <summary>A Secrets Manager call that failed, described without anything the secrets reader said.</summary>
public sealed class SecretsUnavailableException : ToolException
{
    /// <summary>Creates the failure.</summary>
    /// <param name="purpose">What the secret is for; it must hold no secret, id, path or personal data.</param>
    /// <param name="reference">The reference written to the log beside the full detail.</param>
    /// <param name="inner">The reader's failure, kept for the log and never shown to the caller.</param>
    public SecretsUnavailableException(string purpose, string reference, Exception inner)
        : base(
            $"The {purpose} could not be read or saved in Secrets Manager. The full reason is in the server log under reference {reference}. Next step: the household administrator should check BWS_ACCESS_TOKEN, that bws is installed, and the machine account's project access, then try again.",
            inner
        ) { }
}

/// <summary>
/// Runs a Secrets Manager call whose failure may reach a caller. The reader's messages can hold <c>bws</c> output, item ids and host
/// paths, so they go to the log only.
/// </summary>
internal static class SecretCalls
{
    public static async Task<T> RunAsync<T>(string purpose, Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            Log.Warning(
                ex,
                "Secrets Manager call for the {Purpose} failed (reference {Reference})",
                purpose,
                reference
            );
            throw new SecretsUnavailableException(purpose, reference, ex);
        }
    }
}
