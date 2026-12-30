using Microsoft.Extensions.Configuration;

namespace Sailfold.Core.Configuration;

/// <summary>
/// Finds the shared database connection string for any Lens or the gateway, so each one does not carry its own copy of the lookup.
/// An explicit connection string wins (the installed gateway service uses its own least-privilege role this way, and a developer can
/// override); otherwise the string is read from Bitwarden Secrets Manager using the secret id in configuration. Only the id is kept in
/// User Secrets or settings files, never the password.
/// </summary>
public static class DatabaseConnection
{
    /// <summary>Same key as <c>DatabaseConfig.ConnectionStringKey</c> in Sailfold.Data (a test keeps the two equal).</summary>
    public const string ConnectionStringKey = "Sailfold:Database:ConnectionString";

    /// <summary>The Bitwarden Secrets Manager id of the secret that holds the connection string.</summary>
    public const string SecretIdKey = "Sailfold:Database:ConnectionStringSecretId";

    /// <param name="configuration">The app's configuration.</param>
    /// <param name="project">The project whose User Secrets the setup message names, such as <c>Sailfold.Lens.Pets</c>.</param>
    /// <param name="readSecret">
    /// Reads one secret's value by id, with the cause when it cannot; null uses the <c>bws</c> CLI. Tests pass their own.
    /// </param>
    /// <returns>The connection string.</returns>
    /// <exception cref="InvalidOperationException">No secret id is configured, or the secret could not be read.</exception>
    public static string Resolve(
        IConfiguration configuration,
        string project,
        Func<string, (string? Value, string? Failure)>? readSecret = null
    )
    {
        if (configuration[ConnectionStringKey] is { Length: > 0 } direct)
            return direct;

        var secretId = configuration[SecretIdKey];
        if (string.IsNullOrWhiteSpace(secretId))
            throw new InvalidOperationException(
                $"Missing '{SecretIdKey}'. Store the Bitwarden Secrets Manager secret id with: dotnet user-secrets set \"{SecretIdKey}\" <secret-id> --project {project}"
            );

        var (value, failure) = (readSecret ?? (id => SecretsManagerConfigurationExtensions.TryReadSecret(id)))(secretId);
        return value is { Length: > 0 }
            ? value
            : throw new InvalidOperationException(
                $"Could not read the database connection string from Bitwarden Secrets Manager. {failure ?? $"Secret id '{secretId}' gave no value. Confirm BWS_ACCESS_TOKEN, the bws CLI and that the secret is not empty."}"
            );
    }

}
