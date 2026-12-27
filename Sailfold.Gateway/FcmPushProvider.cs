using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Sailfold.Core.Configuration;
using Sailfold.Data;

namespace Sailfold.Gateway;

internal sealed partial class FcmPushProvider(
    HttpClient http,
    string projectId,
    Func<CancellationToken, Task<string>> accessToken,
    ILogger<FcmPushProvider> logger
) : IPushProvider
{
    internal const string HttpClientName = "guardianeye-fcm";
    internal const int MaxResponseBytes = 32 * 1024;
    private const string SafeCause = "guardianeye-safe-cause";
    private const string SettingsPath = "GuardianEye:MobilePush:Fcm";
    private const string ResolvedSecret = "MobilePush:Fcm:ResolvedServiceAccount";
    private const string MessagingScope = "https://www.googleapis.com/auth/firebase.messaging";
    private const string GoogleTokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string FcmErrorType = "type.googleapis.com/google.firebase.fcm.v1.FcmError";
    private readonly Uri endpoint = new(
        $"https://fcm.googleapis.com/v1/projects/{projectId}/messages:send"
    );

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{4,28}[a-z0-9]\z")]
    private static partial Regex ProjectIdPattern();

    internal static Func<IHttpClientFactory, ILogger<FcmPushProvider>, FcmPushProvider>? Load(
        IConfiguration configuration,
        Func<string, string?>? readSecret = null
    )
    {
        var settings = configuration.GetSection(SettingsPath);
        var enabled = settings["Enabled"];
        if (enabled is null)
            return null;
        if (!bool.TryParse(enabled, out var send))
            throw new InvalidOperationException($"Set {SettingsPath}:Enabled to true or false.");
        if (!send)
            return null;

        var project = settings["ProjectId"]?.Trim();
        if (project is null || !ProjectIdPattern().IsMatch(project))
            throw new InvalidOperationException(
                $"Set {SettingsPath}:ProjectId to a valid Firebase project ID."
            );
        if (
            !Guid.TryParseExact(settings["ServiceAccountSecretId"]?.Trim(), "D", out var reference)
            || reference == Guid.Empty
        )
            throw new InvalidOperationException(
                $"Set {SettingsPath}:ServiceAccountSecretId to the Bitwarden Secrets Manager reference for the FCM service account JSON."
            );

        ITokenAccess credential;
        var stage = "reading the Bitwarden secret";
        try
        {
            var json = (readSecret ?? ReadFromVault)(reference.ToString("D"));
            if (string.IsNullOrWhiteSpace(json) || json.Length > 16 * 1024)
                throw InvalidServiceAccount("the secret is empty or larger than 16 KiB");
            stage = "reading the service account JSON";
            using var document = JsonDocument.Parse(json);
            if (
                TextProperty(document.RootElement, "type") != "service_account"
                || TextProperty(document.RootElement, "token_uri") != GoogleTokenEndpoint
            )
                throw InvalidServiceAccount(
                    "the secret is not a Google service account key with Google's token endpoint"
                );

            credential = CredentialFactory
                .FromJson<ServiceAccountCredential>(json)
                .ToGoogleCredential()
                .CreateScoped(MessagingScope);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Credential parsing and the secret provider can put credential content in exception messages.
            // Only the stage and exception type are safe to repeat.
            throw ex.Data.Contains(SafeCause)
                ? ex
                : InvalidServiceAccount($"{ex.GetType().Name} while {stage}");
        }

        return (factory, logger) =>
            new FcmPushProvider(
                factory.CreateClient(HttpClientName),
                project,
                ct => credential.GetAccessTokenForRequestAsync(null, ct),
                logger
            );

        string? ReadFromVault(string id)
        {
            BwsAccessToken.Apply(configuration);
            return new ConfigurationBuilder()
                .AddSecretsManager([new SecretMapping(id, ResolvedSecret)])
                .Build()[ResolvedSecret];
        }
    }

    /// <inheritdoc />
    public bool Handles(string provider) => provider == "fcm";

    /// <summary>Submits an authorized Android notification to Firebase Cloud Messaging.</summary>
    /// <param name="message">The authorized destination, provider token and collapse key.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The provider outcome for the existing push delivery ledger.</returns>
    public async Task<PushSendOutcome> SendAsync(
        PushMessage message,
        CancellationToken cancellationToken
    )
    {
        if (message.Provider != "fcm")
            return PushSendOutcome.TransientFailure;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        var stage = "acquiring the Google access token";
        int? status = null;
        try
        {
            var bearer = await accessToken(ct);
            stage = "sending the request to FCM";
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            request.Content = JsonContent.Create(
                new
                {
                    message = new
                    {
                        token = message.Token,
                        notification = new
                        {
                            title = "Sailfold",
                            body = message.PublicBody ?? "Open Sailfold to check Activity.",
                        },
                        data = new { path = message.DeepLink },
                        android = new
                        {
                            collapse_key = message.CollapseKey,
                            ttl = "3600s",
                            notification = new
                            {
                                visibility = "PRIVATE",
                                tag = message.CollapseKey,
                            },
                        },
                    },
                }
            );
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
                return PushSendOutcome.Accepted;

            status = (int)response.StatusCode;
            stage = "reading the FCM error response";
            var (errorStatus, fcmCode) = await ReadError(response.Content, ct);
            if (response.StatusCode == HttpStatusCode.NotFound && fcmCode == "UNREGISTERED")
                return PushSendOutcome.TokenInvalid;

            logger.LogWarning(
                "FCM did not accept a push (HTTP {StatusCode}, status {ErrorStatus}, FCM code {FcmCode}). Check Firebase project access, quota and Gateway FCM configuration before retrying.",
                status,
                errorStatus ?? "not given",
                fcmCode ?? "not given"
            );
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested
            )
        {
            // Provider exception messages can contain the device token or OAuth credentials, so log only categories.
            logger.LogWarning(
                "FCM push failed while {Stage}: {Cause} (HTTP {StatusCode}). Check Gateway connectivity to Google, the server clock and the FCM service account key and permissions before retrying.",
                stage,
                Describe(ex, timeout.IsCancellationRequested),
                status?.ToString() ?? "no response"
            );
        }
        return PushSendOutcome.TransientFailure;
    }

    private static string Describe(Exception ex, bool timedOut) =>
        ex switch
        {
            OperationCanceledException when timedOut => "timed out after 12 seconds",
            TokenResponseException token =>
                $"Google refused the token request ({Code(token.Error?.Error) ?? "no error code"})",
            HttpRequestException request =>
                $"{nameof(HttpRequestException)} ({request.HttpRequestError})",
            _ => ex.GetType().Name,
        };

    // Provider-supplied codes are logged only when they look like an enum name, never free text.
    private static string? Code(string? value) =>
        value is { Length: > 0 and <= 64 } && value.All(c => char.IsAsciiLetter(c) || c == '_')
            ? value
            : null;

    private static async Task<(string? Status, string? FcmCode)> ReadError(
        HttpContent content,
        CancellationToken ct
    )
    {
        var body = await content.ReadAsByteArrayAsync(ct);
        if (body.Length == 0)
            return default;
        using var response = JsonDocument.Parse(body);
        if (
            response.RootElement.ValueKind != JsonValueKind.Object
            || !response.RootElement.TryGetProperty("error", out var error)
            || error.ValueKind != JsonValueKind.Object
        )
            return default;
        var status = Code(TextProperty(error, "status"));
        if (
            !error.TryGetProperty("details", out var details)
            || details.ValueKind != JsonValueKind.Array
        )
            return (status, null);
        var fcmCode = details
            .EnumerateArray()
            .Where(detail => TextProperty(detail, "@type") == FcmErrorType)
            .Select(detail => Code(TextProperty(detail, "errorCode")))
            .FirstOrDefault(code => code is not null);
        return (status, fcmCode);
    }

    private static string? TextProperty(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty(name, out var property)
        && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static InvalidOperationException InvalidServiceAccount(string cause)
    {
        var problem = new InvalidOperationException(
            $"FCM service account credentials could not be loaded: {cause}. Check the Gateway Bitwarden machine account, the FCM secret reference and the service account JSON from Google."
        );
        problem.Data[SafeCause] = true;
        return problem;
    }
}
