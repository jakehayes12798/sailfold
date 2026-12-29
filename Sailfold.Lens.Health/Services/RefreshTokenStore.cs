using Sailfold.Core.Configuration;
using Serilog;

namespace Sailfold.Lens.Health.Services;

/// <summary>Where the rotating health portal refresh tokens live. Each token is a bearer credential for one person's record, so it is never kept in the database.</summary>
public interface IRefreshTokenStore : ISecretStore;

/// <summary>Keeps health portal refresh tokens in Secrets Manager through the shared <see cref="BwsSecretStore">BwsSecretStore</see>.</summary>
/// <param name="projectId">The Secrets Manager project new tokens are created in.</param>
public sealed class BwsRefreshTokenStore(string projectId)
    : BwsSecretStore(projectId),
        IRefreshTokenStore;

/// <summary>What every part that retires a saved portal sign-in does to it.</summary>
public static class RefreshTokenDestruction
{
    /// <summary>Destroys a saved sign-in. One that is already gone counts as destroyed.</summary>
    /// <param name="tokens">Where the sign-in is kept.</param>
    /// <param name="secretId">The sign-in's secret id.</param>
    /// <returns>A task that completes when the sign-in is gone.</returns>
    /// <exception cref="InvalidOperationException">Secrets Manager refused; the sign-in may still exist.</exception>
    public static async Task DestroyAsync(this IRefreshTokenStore tokens, string secretId)
    {
        try
        {
            // Overwrite first: the token stops being usable even if this account may not delete secrets.
            await tokens.WriteAsync(secretId, "deleted", CancellationToken.None);
            await tokens.DeleteAsync(secretId, CancellationToken.None);
        }
        catch (InvalidOperationException ex)
            when (ex.Message.Contains("404", StringComparison.Ordinal))
        {
            Log.Information("A saved sign-in was already gone from Secrets Manager");
        }
    }
}
