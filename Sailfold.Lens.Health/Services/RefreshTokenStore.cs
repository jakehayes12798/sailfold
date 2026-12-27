using Sailfold.Core.Configuration;

namespace Sailfold.Lens.Health.Services;

/// <summary>Where the rotating health portal refresh tokens live. Each token is a bearer credential for one person's record, so it is never kept in the database.</summary>
public interface IRefreshTokenStore : ISecretStore;

/// <summary>Keeps health portal refresh tokens in Secrets Manager through the shared <see cref="BwsSecretStore">BwsSecretStore</see>.</summary>
/// <param name="projectId">The Secrets Manager project new tokens are created in.</param>
public sealed class BwsRefreshTokenStore(string projectId)
    : BwsSecretStore(projectId),
        IRefreshTokenStore;
