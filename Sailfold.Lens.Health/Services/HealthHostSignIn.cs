using Sailfold.Lens.Health.Models;

namespace Sailfold.Lens.Health.Services;

/// <summary>
/// The sign-ins started on the host (<c>--health-connect</c> and <c>--health-sync</c>). Both take their OAuth client settings from
/// <see cref="HealthSystemOptions.ResolveHostProfileAsync">ResolveHostProfileAsync</see>, so a system that works from chat works from the host.
/// </summary>
public static class HealthHostSignIn
{
    /// <summary>Signs a person in once with the configured system's client settings, saves the connection and imports their record.</summary>
    /// <param name="options">The configured health systems.</param>
    /// <param name="connector">Saves the connection and imports the record.</param>
    /// <param name="http">The client used for requests to the health system.</param>
    /// <param name="fhirBase">The FHIR address given on the command line.</param>
    /// <param name="secretIdOverride">A client secret item id given on the command line, which wins over configuration.</param>
    /// <param name="readSecret">Reads a Secrets Manager item, given its id and what it is for.</param>
    /// <param name="port">The local port that receives the sign-in redirect.</param>
    /// <param name="say">Shows a message to the person signing in.</param>
    /// <param name="subjectId">The person whose record is connected.</param>
    /// <param name="provider">The provider the record comes from.</param>
    /// <param name="ct">Cancellation.</param>
    /// <param name="openBrowser">Opens the sign-in address; null opens the system browser.</param>
    /// <returns>What was imported.</returns>
    /// <exception cref="InvalidOperationException">No client id is configured, a secret cannot be read, or the sign-in or import fails.</exception>
    public static async Task<HealthImportSummary> ConnectAsync(
        HealthSystemOptions options,
        HealthSystemConnector connector,
        HttpClient http,
        string fhirBase,
        string? secretIdOverride,
        Func<string?, string, CancellationToken, Task<string?>> readSecret,
        int port,
        Action<string> say,
        Guid subjectId,
        Provider provider,
        CancellationToken ct,
        Action<string>? openBrowser = null
    )
    {
        var profile = await options.ResolveHostProfileAsync(
            fhirBase,
            secretIdOverride,
            readSecret,
            ct
        );
        return await connector.ConnectAsync(
            http,
            fhirBase,
            profile.ClientId,
            profile.ClientSecret,
            port,
            say,
            subjectId,
            provider,
            ct,
            options.RedirectUri,
            profile.ClientSecretId,
            profile.PublicClient,
            profile.TrustedAuthorizationHost,
            openBrowser
        );
    }

    /// <summary>Signs a person in once and reads their record without saving a connection.</summary>
    /// <param name="options">The configured health systems.</param>
    /// <param name="sandboxProfile">The sandbox's own client settings, or null to use the configured system's.</param>
    /// <param name="http">The client used for requests to the health system.</param>
    /// <param name="fhirBase">The FHIR address given on the command line.</param>
    /// <param name="readSecret">Reads a Secrets Manager item, given its id and what it is for.</param>
    /// <param name="port">The local port that receives the sign-in redirect.</param>
    /// <param name="say">Shows a message to the person signing in.</param>
    /// <param name="probeRefresh">Whether to ask for a refresh token and try it (sandbox only).</param>
    /// <param name="ct">Cancellation.</param>
    /// <param name="openBrowser">Opens the sign-in address; null opens the system browser.</param>
    /// <returns>The fetched record.</returns>
    /// <exception cref="InvalidOperationException">No client id is configured, a secret cannot be read, or the sign-in fails.</exception>
    public static async Task<SmartFhirFetch> ReadOnceAsync(
        HealthSystemOptions options,
        HealthClientProfile? sandboxProfile,
        HttpClient http,
        string fhirBase,
        Func<string?, string, CancellationToken, Task<string?>> readSecret,
        int port,
        Action<string> say,
        bool probeRefresh,
        CancellationToken ct,
        Action<string>? openBrowser = null
    )
    {
        var profile =
            sandboxProfile
            ?? await options.ResolveHostProfileAsync(fhirBase, null, readSecret, ct);
        return await SmartFhirSync.RunAsync(
            http,
            fhirBase,
            profile.ClientId,
            port,
            say,
            ct,
            probeRefresh,
            profile.ClientSecret,
            profile.TrustedAuthorizationHost,
            openBrowser
        );
    }
}
