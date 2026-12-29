using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Lens.Finance.Interfaces;
using Serilog;

namespace Sailfold.Lens.Finance.Services;

/// <summary>
/// Checks a Plaid webhook is really Plaid's: the <c>Plaid-Verification</c> header is an ES256 JWT whose <c>request_body_sha256</c>
/// claim must match the body and whose <c>iat</c> must be recent. Anything else is rejected, so an anonymous caller cannot trigger a sync.
/// </summary>
public sealed class PlaidWebhookVerifier(IFinanceSource source, TimeProvider? clock = null)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan KeyLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan MissLifetime = TimeSpan.FromMinutes(1);
    private const int MaxKeyIdLength = 128;
    private const int MaxMissesPerMinute = 10;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, (WebhookKey? Key, DateTimeOffset Until)> _keys = new(
        StringComparer.Ordinal
    );
    // Key ids Plaid has answered for. Only real ids get in, so invented ones cannot grow it.
    private readonly HashSet<string> _found = new(StringComparer.Ordinal);
    private DateTimeOffset _windowStart;
    private int _misses;

    /// <summary>Verifies that a webhook request was signed by Plaid and matches its body.</summary>
    /// <param name="jwt">The signature header's token.</param>
    /// <param name="body">The raw request body.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>Whether the request is genuine.</returns>
    public async Task<bool> VerifyAsync(string? jwt, string body, CancellationToken ct)
    {
        try
        {
            var parts = jwt?.Split('.');
            if (parts is not { Length: 3 })
                return false;
            using var header = JsonDocument.Parse(Base64Url(parts[0]));
            if (header.RootElement.GetProperty("alg").GetString() != "ES256")
                return false;
            var keyId = header.RootElement.GetProperty("kid").GetString();
            if (string.IsNullOrEmpty(keyId))
                return false;

            if (await KeyAsync(keyId, ct) is not { } key)
                return false;
            using var ecdsa = ECDsa.Create(
                new ECParameters
                {
                    Curve = ECCurve.NamedCurves.nistP256,
                    Q = new ECPoint { X = Base64Url(key.X), Y = Base64Url(key.Y) },
                }
            );
            var signed = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
            if (
                !ecdsa.VerifyData(
                    signed,
                    Base64Url(parts[2]),
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation
                )
            )
                return false;

            using var claims = JsonDocument.Parse(Base64Url(parts[1]));
            var issuedAt = DateTimeOffset.FromUnixTimeSeconds(
                claims.RootElement.GetProperty("iat").GetInt64()
            );
            if (_clock.GetUtcNow() - issuedAt > MaxAge)
                return false;
            var expected = claims.RootElement.GetProperty("request_body_sha256").GetString();
            var actual = Convert
                .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))
                .ToLowerInvariant();
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expected ?? ""),
                Encoding.ASCII.GetBytes(actual)
            );
        }
        catch (Exception ex)
            when (ex
                    is JsonException
                        or KeyNotFoundException
                        or FormatException
                        or CryptographicException
                        or InvalidOperationException
                        or HttpRequestException
                        or FinanceSourceException
            )
        {
            return false;
        }
    }

    /// <summary>
    /// The verification key for a key id, or null. The id comes from an unauthenticated caller, so answers are remembered
    /// (misses briefly) and only so many lookups that find no key are sent to Plaid in a minute. An id that has found a key
    /// before is outside that limit, so invented ids cannot stop it being refreshed.
    /// </summary>
    private async Task<WebhookKey?> KeyAsync(string keyId, CancellationToken ct)
    {
        if (keyId.Length > MaxKeyIdLength)
            return null;
        bool counted;
        lock (_keys)
        {
            var now = _clock.GetUtcNow();
            if (_keys.TryGetValue(keyId, out var cached) && cached.Until > now)
                return cached.Key;
            counted = !_found.Contains(keyId);
            if (counted)
            {
                if (now - _windowStart >= TimeSpan.FromMinutes(1))
                    (_windowStart, _misses) = (now, 0);
                if (_misses >= MaxMissesPerMinute)
                    return null;
                // Counted before the call so that concurrent requests cannot all slip under the limit; given back on success.
                _misses++;
            }
        }
        try
        {
            var key = await source.GetWebhookKeyAsync(keyId, ct);
            lock (_keys)
            {
                if (counted)
                    _misses = Math.Max(0, _misses - 1);
                _found.Add(keyId);
                Remember(keyId, key, KeyLifetime);
            }
            return key;
        }
        catch (FinanceSourceException ex)
        {
            Log.Warning(
                "A Plaid webhook was refused because its verification key could not be fetched (Plaid {ErrorCode}). If real webhooks are refused, check the Plaid client id and secret and that Plaid is reachable.",
                ex.ErrorCode
            );
            lock (_keys)
                Remember(keyId, null, MissLifetime);
            return null;
        }
    }

    private void Remember(string keyId, WebhookKey? key, TimeSpan lifetime)
    {
        var now = _clock.GetUtcNow();
        foreach (var expired in _keys.Where(e => e.Value.Until <= now).Select(e => e.Key).ToList())
            _keys.Remove(expired);
        _keys[keyId] = (key, now + lifetime);
    }

    private static byte[] Base64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
