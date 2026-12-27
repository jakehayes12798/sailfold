using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Configuration;
using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>
/// The Gateway's VAPID identity (RFC 8292). Browsers subscribe with the public key, and push services accept only messages
/// signed with the private key, which lives in Secrets Manager.
/// </summary>
internal sealed class VapidKey
{
    internal const string SettingPath = "GuardianEye:WebPush:VapidKeySecretId";
    private const string ResolvedSecret = "WebPush:ResolvedVapidKey";
    private readonly ECParameters key;

    private VapidKey(ECParameters key)
    {
        this.key = key;
        PublicKey = Base64Url.EncodeToString(Point(key.Q));
    }

    /// <summary>The uncompressed public point, base64url: what a browser passes as <c>applicationServerKey</c>.</summary>
    public string PublicKey { get; }

    /// <summary>Reads the private key, or returns null when Web Push is not set up.</summary>
    /// <param name="configuration">The Gateway's configuration.</param>
    /// <param name="readSecret">Reads a Secrets Manager secret by id; null reads from Secrets Manager.</param>
    /// <returns>The key, or null when <c>GuardianEye:WebPush:VapidKeySecretId</c> is not set.</returns>
    /// <exception cref="InvalidOperationException">The setting or the secret is unusable; the message names what to fix.</exception>
    internal static VapidKey? Load(
        IConfiguration configuration,
        Func<string, string?>? readSecret = null
    )
    {
        var id = configuration[SettingPath]?.Trim();
        if (string.IsNullOrEmpty(id))
            return null;
        if (!Guid.TryParseExact(id, "D", out var reference) || reference == Guid.Empty)
            throw new InvalidOperationException(
                $"Set {SettingPath} to the Secrets Manager id of the VAPID private key."
            );
        var stage = "reading the secret";
        try
        {
            var pem = (readSecret ?? ReadFromVault)(reference.ToString("D"));
            stage = "reading it as a PEM private key";
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);
            var parameters = ecdsa.ExportParameters(true);
            if (parameters.Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
                throw new CryptographicException();
            return new VapidKey(parameters);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Parser and provider messages can contain key material, so only the stage and type are repeated.
            throw new InvalidOperationException(
                $"The VAPID key could not be loaded: {ex.GetType().Name} while {stage}. Store a P-256 private key in PEM form in the secret named by {SettingPath}, check the Gateway's Secrets Manager access and restart (docs/notifications.md)."
            );
        }

        string? ReadFromVault(string secretId)
        {
            BwsAccessToken.Apply(configuration);
            return new ConfigurationBuilder()
                .AddSecretsManager([new SecretMapping(secretId, ResolvedSecret)])
                .Build()[ResolvedSecret];
        }
    }

    /// <summary>The <c>Authorization</c> value for one push service.</summary>
    /// <param name="endpoint">The subscription endpoint; only its origin is signed.</param>
    /// <param name="subject">A contact the push service can use: an https or mailto address.</param>
    /// <param name="now">The current instant; the token lasts 12 hours.</param>
    /// <returns>The parameter of the <c>vapid</c> scheme.</returns>
    internal string Authorization(Uri endpoint, string subject, DateTimeOffset now)
    {
        var header = Base64Url.EncodeToString("""{"typ":"JWT","alg":"ES256"}"""u8);
        var claims = Base64Url.EncodeToString(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    aud = endpoint.GetLeftPart(UriPartial.Authority),
                    exp = now.AddHours(12).ToUnixTimeSeconds(),
                    sub = subject,
                }
            )
        );
        using var ecdsa = ECDsa.Create(key);
        var signature = ecdsa.SignData(
            Encoding.ASCII.GetBytes($"{header}.{claims}"),
            HashAlgorithmName.SHA256
        );
        return $"t={header}.{claims}.{Base64Url.EncodeToString(signature)}, k={PublicKey}";
    }

    /// <summary>The 65-byte uncompressed form of a P-256 point.</summary>
    internal static byte[] Point(ECPoint q) => [4, .. q.X!, .. q.Y!];
}

/// <summary>Message encryption for Web Push (RFC 8291 over the aes128gcm coding of RFC 8188).</summary>
internal static class WebPushEncryption
{
    private const int RecordSize = 4096;

    /// <summary>Encrypts a message so only the subscribed browser can read it.</summary>
    /// <param name="plaintext">The message, at most one record long.</param>
    /// <param name="p256dh">The browser's public key, 65 bytes.</param>
    /// <param name="auth">The browser's authentication secret, 16 bytes.</param>
    /// <param name="sender">A one-time key pair, with its private part.</param>
    /// <param name="salt">A one-time 16-byte salt.</param>
    /// <returns>The request body.</returns>
    /// <exception cref="CryptographicException">The browser's key is not a point on P-256.</exception>
    internal static byte[] Encrypt(
        ReadOnlySpan<byte> plaintext,
        byte[] p256dh,
        byte[] auth,
        ECDiffieHellman sender,
        byte[] salt
    )
    {
        using var browser = ECDiffieHellman.Create(PublicKey(p256dh));
        var shared = sender.DeriveRawSecretAgreement(browser.PublicKey);
        var senderPublic = VapidKey.Point(sender.ExportParameters(false).Q);
        byte[] keyInfo = [.. "WebPush: info\0"u8, .. p256dh, .. senderPublic];
        var material = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, auth, keyInfo);
        var contentKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            material,
            16,
            salt,
            "Content-Encoding: aes128gcm\0"u8.ToArray()
        );
        var nonce = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            material,
            12,
            salt,
            "Content-Encoding: nonce\0"u8.ToArray()
        );

        // 0x02 marks the last record.
        byte[] record = [.. plaintext, 2];
        var header = 16 + 4 + 1 + senderPublic.Length;
        var body = new byte[header + record.Length + 16];
        salt.CopyTo(body, 0);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(16), RecordSize);
        body[20] = (byte)senderPublic.Length;
        senderPublic.CopyTo(body, 21);
        using var aes = new AesGcm(contentKey, 16);
        aes.Encrypt(
            nonce,
            record,
            body.AsSpan(header, record.Length),
            body.AsSpan(header + record.Length)
        );
        return body;
    }

    /// <summary>Reads a browser's public key.</summary>
    /// <param name="p256dh">The 65-byte uncompressed point.</param>
    /// <returns>The key parameters.</returns>
    /// <exception cref="CryptographicException">The bytes are not an uncompressed P-256 point.</exception>
    internal static ECParameters PublicKey(byte[] p256dh)
    {
        if (p256dh.Length != 65 || p256dh[0] != 4)
            throw new CryptographicException("Not an uncompressed P-256 point.");
        var parameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = p256dh[1..33], Y = p256dh[33..] },
        };
        parameters.Validate();
        return parameters;
    }
}

/// <summary>Sends care reminder notifications to subscribed browsers through their push services.</summary>
internal sealed class WebPushProvider(
    HttpClient http,
    VapidKey vapid,
    string subject,
    TimeProvider time,
    ILogger<WebPushProvider> logger
) : IPushProvider
{
    internal const string HttpClientName = "guardianeye-webpush";

    // The Gateway posts to whatever a browser sends, so only the browser vendors' push services are accepted.
    private static readonly string[] Services =
    [
        "fcm.googleapis.com",
        ".push.services.mozilla.com",
        ".push.apple.com",
        ".notify.windows.com",
    ];

    /// <summary>Tells whether an address is a push service subscription endpoint the Gateway may post to.</summary>
    /// <param name="endpoint">The address a browser sent.</param>
    /// <returns>The address, or null when it is not an https URL of a known push service.</returns>
    internal static Uri? Endpoint(string? endpoint) =>
        endpoint is { Length: > 0 and <= 2048 }
        && !endpoint.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
        && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && uri.Fragment.Length == 0
        && Services.Any(service =>
            service[0] == '.'
                ? uri.IdnHost.EndsWith(service, StringComparison.OrdinalIgnoreCase)
                : uri.IdnHost.Equals(service, StringComparison.OrdinalIgnoreCase)
        )
            ? uri
            : null;

    /// <inheritdoc />
    public bool Handles(string provider) => provider == PushDispatcher.WebPush;

    /// <inheritdoc />
    public async Task<PushSendOutcome> SendAsync(
        PushMessage message,
        CancellationToken cancellationToken
    )
    {
        if (!Handles(message.Provider))
            return PushSendOutcome.TransientFailure;
        if (Endpoint(message.Token) is not { } endpoint)
            return PushSendOutcome.TokenInvalid;

        byte[] body;
        using (var sender = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256))
        {
            try
            {
                body = WebPushEncryption.Encrypt(
                    // The same generic text as the phone: no private label leaves the Gateway.
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            title = "Sailfold",
                            body = message.PublicBody ?? "Open Sailfold to check Activity.",
                            path = message.DeepLink,
                            tag = message.CollapseKey,
                        }
                    ),
                    Base64Url.DecodeFromChars(message.P256dh),
                    Base64Url.DecodeFromChars(message.Auth),
                    sender,
                    RandomNumberGenerator.GetBytes(16)
                );
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return PushSendOutcome.TokenInvalid;
            }
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "vapid",
                vapid.Authorization(endpoint, subject, time.GetUtcNow())
            );
            request.Headers.Add("TTL", "3600");
            request.Headers.Add("Urgency", "normal");
            request.Headers.Add("Topic", message.CollapseKey);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new("application/octet-stream");
            request.Content.Headers.ContentEncoding.Add("aes128gcm");
            using var response = await http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token
            );
            if (response.IsSuccessStatusCode)
                return PushSendOutcome.Accepted;
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                return PushSendOutcome.TokenInvalid;
            // The host names the vendor; the rest of the endpoint is a capability and stays out of the log.
            logger.LogWarning(
                "Push service {Host} did not accept a browser notification (HTTP {StatusCode}). For 401 or 403, check the server clock and that the VAPID key has not changed since browsers subscribed; otherwise it is retried.",
                endpoint.IdnHost,
                (int)response.StatusCode
            );
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested
            )
        {
            logger.LogWarning(
                "Browser push to {Host} failed: {Cause}. Check the Gateway's outbound HTTPS access; it is retried.",
                endpoint.IdnHost,
                ex is OperationCanceledException ? "timed out after 12 seconds" : ex.GetType().Name
            );
        }
        return PushSendOutcome.TransientFailure;
    }
}

/// <summary>Routes each message to the sender of its provider, so phones and browsers share one dispatcher.</summary>
internal sealed class PushProviders(IReadOnlyList<IPushProvider> providers) : IPushProvider
{
    /// <inheritdoc />
    public bool Handles(string provider) => providers.Any(p => p.Handles(provider));

    /// <inheritdoc />
    public Task<PushSendOutcome> SendAsync(PushMessage message, CancellationToken cancellationToken) =>
        providers.FirstOrDefault(p => p.Handles(message.Provider)) is { } sender
            ? sender.SendAsync(message, cancellationToken)
            : Task.FromResult(PushSendOutcome.TransientFailure);
}
