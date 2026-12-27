using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Tools;

namespace Sailfold.Lens.Mail;

/// <summary>Google refused a refresh token, so the mailbox has to be connected again.</summary>
/// <param name="message">What happened and the next step.</param>
public sealed class MailboxReconnectException(string message) : ToolException(message);

/// <summary>The three calls of Google's OAuth web-server flow. No token, code or secret ever appears in a message.</summary>
/// <param name="http">A client that does not follow redirects.</param>
public sealed class GoogleOAuth(HttpClient http)
{
    /// <summary>The only Gmail scope requested: read-only.</summary>
    public const string Scope = "https://www.googleapis.com/auth/gmail.readonly";

    private const string AuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";

    /// <summary>A new random value for a state or PKCE verifier.</summary>
    /// <returns>43 URL-safe characters.</returns>
    public static string NewSecret() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The Google consent address for one connection attempt.</summary>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="redirectUri">The registered callback.</param>
    /// <param name="state">The one-use state.</param>
    /// <param name="verifier">The PKCE verifier; only its hash is sent.</param>
    /// <returns>The address to open.</returns>
    public static string AuthorizeUrl(
        string clientId,
        string redirectUri,
        string state,
        string verifier
    )
    {
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        (string Name, string Value)[] query =
        [
            ("client_id", clientId),
            ("redirect_uri", redirectUri),
            ("response_type", "code"),
            ("scope", Scope),
            ("access_type", "offline"),
            ("prompt", "consent"),
            ("state", state),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
        ];
        return AuthorizeEndpoint
            + "?"
            + string.Join('&', query.Select(q => $"{q.Name}={Uri.EscapeDataString(q.Value)}"));
    }

    /// <summary>Exchanges an authorization code for a refresh token.</summary>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    /// <param name="code">The code Google returned.</param>
    /// <param name="redirectUri">The registered callback.</param>
    /// <param name="verifier">The PKCE verifier.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The refresh token.</returns>
    /// <exception cref="ToolException">Google refused, or did not grant read access and a refresh token.</exception>
    public async Task<string> ExchangeCodeAsync(
        string clientId,
        string clientSecret,
        string code,
        string redirectUri,
        string verifier,
        CancellationToken ct
    )
    {
        using var json = await TokenAsync(
            new()
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["code_verifier"] = verifier,
            },
            ct
        );
        var granted = Text(json, "scope")?.Split(' ') ?? [];
        if (!granted.Contains(Scope))
            throw new ToolException(
                "Google did not grant permission to read mail. Start again and leave the Gmail read permission ticked."
            );
        return Text(json, "refresh_token")
            ?? throw new ToolException(
                "Google did not return a lasting sign-in. Remove Sailfold under the Google account's third-party connections, then start again."
            );
    }

    /// <summary>Gets a short-lived access token from a refresh token.</summary>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    /// <param name="refreshToken">The stored refresh token.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The access token.</returns>
    /// <exception cref="MailboxReconnectException">The refresh token no longer works.</exception>
    /// <exception cref="ToolException">Google refused for another reason.</exception>
    public async Task<string> AccessTokenAsync(
        string clientId,
        string clientSecret,
        string refreshToken,
        CancellationToken ct
    )
    {
        using var json = await TokenAsync(
            new()
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["refresh_token"] = refreshToken,
            },
            ct
        );
        return Text(json, "access_token")
            ?? throw new ToolException(
                "Google returned no access token. Try again in a few minutes."
            );
    }

    /// <summary>Asks Google to revoke a refresh token.</summary>
    /// <param name="refreshToken">The token.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>True when Google confirmed it.</returns>
    public async Task<bool> RevokeAsync(string refreshToken, CancellationToken ct)
    {
        try
        {
            using var reply = await http.PostAsync(
                RevokeEndpoint,
                new FormUrlEncodedContent(
                    new Dictionary<string, string> { ["token"] = refreshToken }
                ),
                ct
            );
            return reply.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private async Task<JsonDocument> TokenAsync(
        Dictionary<string, string> form,
        CancellationToken ct
    )
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ToolException(
                $"Google's sign-in service could not be reached ({ex.HttpRequestError}). Next step: check this computer's internet connection and try again.",
                ex
            );
        }
        using var reply = response;
        var body = await reply.Content.ReadAsStringAsync(ct);
        if (reply.IsSuccessStatusCode)
            return JsonDocument.Parse(body);
        string? error = null;
        try
        {
            using var json = JsonDocument.Parse(body);
            error = Text(json, "error");
        }
        catch (JsonException)
        { /* not JSON: the status code is enough */
        }
        if (error == "invalid_grant")
            throw new MailboxReconnectException(
                "Google no longer accepts this sign-in (invalid_grant). Next step: connect the mailbox again with start_mailbox_connection."
            );
        throw new ToolException(
            $"Google's sign-in service refused the request (HTTP {(int)reply.StatusCode}, {error ?? "no error code"}). Next step: the household administrator should check the OAuth client id, secret and redirect address in GuardianEye:Google."
        );
    }

    private static string? Text(JsonDocument json, string name) =>
        json.RootElement.TryGetProperty(name, out var v) && v.GetString() is { Length: > 0 } s
            ? s
            : null;

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
