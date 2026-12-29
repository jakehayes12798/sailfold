using Sailfold.Core.Configuration;

namespace Sailfold.Lens.Finance.Services;

/// <summary>Where a linked Item's Plaid access token lives. It is a bearer credential for one bank login, so it is never kept in the database.</summary>
public interface IPlaidTokenStore
{
    /// <summary>Stores a new secret and returns its id.</summary>
    Task<string> CreateAsync(string name, string value, CancellationToken ct);

    /// <summary>Reads a stored secret.</summary>
    /// <param name="secretId">The id returned when it was created.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The secret's value.</returns>
    Task<string> ReadAsync(string secretId, CancellationToken ct);

    /// <summary>Permanently deletes a stored secret. Deleting a secret that is already gone succeeds.</summary>
    /// <param name="secretId">The id returned by <see cref="CreateAsync">CreateAsync</see>.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <exception cref="InvalidOperationException">Secrets Manager refused the deletion for a reason other than a missing secret.</exception>
    Task DeleteAsync(string secretId, CancellationToken ct);
}

/// <summary>
/// Keeps Plaid access tokens in Bitwarden Secrets Manager through the <c>bws</c> CLI, which reads its machine-account token
/// from <c>BWS_ACCESS_TOKEN</c> (docs/adr/0004-secrets-stay-on-the-host.md). The CLI takes a secret's value as an
/// argument, so it is visible to other processes of the same Windows user for the moment the command runs; error messages
/// never repeat the arguments.
/// </summary>
public sealed class BwsPlaidTokenStore(string projectId) : IPlaidTokenStore
{
    private readonly BwsSecretStore _store = new(projectId, "Plaid access token");

    /// <summary><inheritdoc/></summary>
    public Task<string> CreateAsync(string name, string value, CancellationToken ct) =>
        _store.CreateAsync(name, value, ct);

    /// <summary><inheritdoc/></summary>
    public Task<string> ReadAsync(string secretId, CancellationToken ct) =>
        _store.ReadAsync(secretId, ct);

    /// <inheritdoc />
    public Task DeleteAsync(string secretId, CancellationToken ct) =>
        _store.DeleteAsync(secretId, ct);
}
