using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Data;

/// <summary>What the apps show about the household's inbound webhook. It holds no secret.</summary>
/// <param name="Configured">Whether an address has been issued.</param>
/// <param name="IssuedAt">When the current address and secrets were issued.</param>
/// <param name="SignatureAvailable">Whether senders may sign deliveries; false when the host has no document key.</param>
public sealed record InboundWebhookStatus(bool Configured, DateTimeOffset? IssuedAt, bool SignatureAvailable);

/// <summary>A newly issued address and secrets. They are shown once and cannot be read back.</summary>
/// <param name="Token">The token that ends the address.</param>
/// <param name="SecretHeader">The value of the secret header.</param>
/// <param name="SigningSecret">The HMAC key, or null when the host has no document key.</param>
public sealed record InboundWebhookCredentials(string Token, string SecretHeader, string? SigningSecret);

/// <summary>The proof a delivery carries.</summary>
/// <param name="Secret">The secret header's value.</param>
/// <param name="Timestamp">The timestamp header: seconds since 1970 UTC.</param>
/// <param name="Signature">The signature header: <c>sha256=</c> and hex digits.</param>
public sealed record DeliveryProof(string? Secret, string? Timestamp, string? Signature);

/// <summary>How a delivery ended.</summary>
public enum DeliveryStatus
{
    /// <summary>The event was added.</summary>
    Accepted,

    /// <summary>The delivery id was already received, so nothing was added.</summary>
    Duplicate,

    /// <summary>No household has this address.</summary>
    UnknownAddress,

    /// <summary>The proof is missing or wrong.</summary>
    Unauthorized,

    /// <summary>The body is not a usable event.</summary>
    Invalid,
}

/// <summary>The answer to a delivery.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Message">The cause and next step, safe to send back: it holds no secret.</param>
public sealed record DeliveryResult(DeliveryStatus Status, string Message);

/// <summary>An event as callers see it.</summary>
/// <param name="Id">The event's id.</param>
/// <param name="Type">The event type.</param>
/// <param name="Title">The headline, written by the sending app.</param>
/// <param name="Detail">A longer line, if given.</param>
/// <param name="Url">A link back, if given.</param>
/// <param name="OccurredAt">When the sender says it happened.</param>
/// <param name="ReceivedAt">When it was accepted.</param>
public sealed record InboundEventDetails(
    Guid Id,
    string Type,
    string Title,
    string? Detail,
    string? Url,
    DateTimeOffset OccurredAt,
    DateTimeOffset ReceivedAt
);

/// <summary>
/// The household's inbound webhook: issuing its address and secrets, verifying and storing what other apps push to it, and
/// listing those events for members. Row-level security and the household filter keep households apart.
/// </summary>
/// <param name="coreFactory">The core database.</param>
/// <param name="documents">Seals the signing key with the document key.</param>
/// <param name="time">The clock signatures are checked against.</param>
public sealed class InboundWebhookStore(
    IDbContextFactory<CoreDbContext> coreFactory,
    DocumentFiles documents,
    TimeProvider time
)
{
    /// <summary>The path the token is appended to.</summary>
    public const string Path = "/api/webhooks/inbound/";

    /// <summary>The header carrying the secret, for apps that cannot sign.</summary>
    public const string SecretHeader = "X-Webhook-Secret";

    /// <summary>The header carrying the time a signed delivery was made, in seconds since 1970 UTC.</summary>
    public const string TimestampHeader = "X-Webhook-Timestamp";

    /// <summary>The header carrying <c>sha256=</c> and the hex HMAC-SHA256 of timestamp, a full stop and the body.</summary>
    public const string SignatureHeader = "X-Webhook-Signature";

    /// <summary>The largest delivery accepted, in bytes.</summary>
    public const int MaxBody = 16 * 1024;

    /// <summary>The longest delivery id.</summary>
    public const int MaxDeliveryId = 200;

    /// <summary>The longest title.</summary>
    public const int MaxTitle = 200;

    /// <summary>The longest detail.</summary>
    public const int MaxDetail = 1000;

    /// <summary>The longest link.</summary>
    public const int MaxUrl = 500;

    /// <summary>The most events one listing returns.</summary>
    public const int MaxListed = 100;

    /// <summary>How far a signed delivery's timestamp may be from the Gateway's clock.</summary>
    public static readonly TimeSpan SignatureWindow = TimeSpan.FromMinutes(5);

    /// <summary>The event types accepted.</summary>
    public static readonly IReadOnlyList<string> EventTypes = ["media.added", "media.watched", "recipe.planned", "system.alert"];

    private const string Domain = "services";

    private const string Reissue = "Copy it from the app's setup, or issue new ones on the GuardianEye webhook setup screen.";

    /// <summary>Says whether an address has been issued, for a signed-in member.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status, without secrets.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<InboundWebhookStatus> StatusAsync(CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (_, household) = await CallerAsync(core, ct);
        var row = await core.InboundWebhooks.AsNoTracking().FirstOrDefaultAsync(w => w.HouseholdId == household, ct);
        return new(row is not null, row?.IssuedAt, documents.EncryptionEnabled);
    }

    /// <summary>Issues the household's address and secrets. Replacing them stops the old ones at once.</summary>
    /// <param name="replace">Must be true when an address already exists, so a repeated request cannot silently break senders.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The new values, or null when one exists and <paramref name="replace"/> is false.</returns>
    /// <exception cref="ToolException">Another member issued one at the same moment.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<InboundWebhookCredentials?> IssueAsync(bool replace, CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (caller, household) = await CallerAsync(core, ct);
        var row = await core.InboundWebhooks.FirstOrDefaultAsync(w => w.HouseholdId == household, ct);
        if (row is not null && !replace)
            return null;
        if (row is null)
        {
            row = new InboundWebhook { HouseholdId = household };
            core.InboundWebhooks.Add(row);
        }
        var credentials = new InboundWebhookCredentials(
            Random(),
            Random(),
            documents.EncryptionEnabled ? Random() : null
        );
        row.TokenHash = Hash(credentials.Token);
        row.SecretHash = Hash(credentials.SecretHeader);
        row.SealedSigningKey = credentials.SigningSecret is { } key ? documents.SealField(key, row.Id) : null;
        row.IssuedAt = time.GetUtcNow();
        try
        {
            await core.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUnique(ex))
        {
            throw new ToolException(
                "Another change issued a webhook address at the same time. Reload the setup screen and issue new values only if you still need them.",
                ex
            );
        }
        await HouseholdAccess.WriteAccessLogAsync(core, caller, null, Domain, "issue_inbound_webhook", "allowed", 1);
        return credentials;
    }

    /// <summary>
    /// Verifies one delivery and stores its event. The sender has no sign-in: the address token names the household and the
    /// secret header or signature proves the sender.
    /// </summary>
    /// <param name="token">The token at the end of the address.</param>
    /// <param name="proof">The proof headers.</param>
    /// <param name="body">The body exactly as received; a signature covers these bytes.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    public async Task<DeliveryResult> DeliverAsync(
        string token,
        DeliveryProof proof,
        byte[] body,
        CancellationToken ct = default
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var tokenHash = Hash(token);
        var hook = await core.InboundWebhooks.AsNoTracking().FirstOrDefaultAsync(w => w.TokenHash == tokenHash, ct);
        if (hook is null)
            return new(DeliveryStatus.UnknownAddress, $"No household has this webhook address. It may have been replaced. {Reissue}");
        if (Refusal(hook, proof, body) is { } cause)
            return new(DeliveryStatus.Unauthorized, cause);

        InboundEvent received;
        try
        {
            received = Parse(body);
        }
        catch (ToolException ex)
        {
            return new(DeliveryStatus.Invalid, ex.Message);
        }
        received.HouseholdId = hook.HouseholdId;
        const string Repeated = "This delivery id was already received, so nothing was added. Send a new id for a new event.";
        if (await core.InboundEvents.AnyAsync(e => e.HouseholdId == hook.HouseholdId && e.DeliveryId == received.DeliveryId, ct))
            return new(DeliveryStatus.Duplicate, Repeated);
        core.InboundEvents.Add(received);
        try
        {
            await core.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUnique(ex))
        {
            return new(DeliveryStatus.Duplicate, Repeated);
        }
        return new(DeliveryStatus.Accepted, "Accepted.");
    }

    /// <summary>Lists the household's newest events first, for a signed-in member.</summary>
    /// <param name="limit">The most events, 1 to <see cref="MaxListed">MaxListed</see>.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The events.</returns>
    /// <exception cref="ToolException">The limit is out of range.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<IReadOnlyList<InboundEventDetails>> ListAsync(int limit, CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxListed)
            throw new ToolException($"The event limit must be between 1 and {MaxListed}; {limit} was given. Choose a value in that range and retry.");
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (_, household) = await CallerAsync(core, ct);
        return await core
            .InboundEvents.AsNoTracking()
            .Where(e => e.HouseholdId == household)
            .OrderByDescending(e => e.ReceivedAt)
            .ThenByDescending(e => e.Id)
            .Take(limit)
            .Select(e => new InboundEventDetails(e.Id, e.Type, e.Title, e.Detail, e.Url, e.OccurredAt, e.ReceivedAt))
            .ToListAsync(ct);
    }

    /// <summary>The signature a sender must send for a timestamp and body.</summary>
    /// <param name="signingSecret">The signing secret issued at setup.</param>
    /// <param name="timestamp">The timestamp header's text.</param>
    /// <param name="body">The body bytes.</param>
    /// <returns><c>sha256=</c> and lower-case hex.</returns>
    public static string Sign(string signingSecret, string timestamp, byte[] body) =>
        "sha256=" + Convert.ToHexStringLower(
            HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(signingSecret),
                (byte[])[.. Encoding.UTF8.GetBytes(timestamp + "."), .. body]
            )
        );

    private string? Refusal(InboundWebhook hook, DeliveryProof proof, byte[] body)
    {
        if (!string.IsNullOrEmpty(proof.Signature))
        {
            if (hook.SealedSigningKey is null)
                return $"This household's address has no signing secret. Send the {SecretHeader} header instead, or set a document key on the host and issue new values.";
            if (!long.TryParse(proof.Timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                return $"The {TimestampHeader} header is missing or not a whole number of seconds since 1970 UTC. Send the time the delivery is made and sign it with the body.";
            var age = time.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (age.Duration() > SignatureWindow)
                return $"The {TimestampHeader} header is {(long)age.Duration().TotalSeconds} seconds from the server's time; at most {(int)SignatureWindow.TotalSeconds} are allowed. Check the sender's clock and sign the delivery again.";
            var expected = Sign(documents.OpenField(hook.SealedSigningKey, hook.Id), proof.Timestamp!, body);
            return Same(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(proof.Signature.Trim().ToLowerInvariant()))
                ? null
                : $"The {SignatureHeader} header does not match. Sign the timestamp, a full stop and the exact body bytes with HMAC-SHA256 and the signing secret, and send sha256= followed by the hex result. {Reissue}";
        }
        if (string.IsNullOrEmpty(proof.Secret))
            return $"The delivery carries no proof. Send the {SecretHeader} header, or the {TimestampHeader} and {SignatureHeader} headers.";
        return Same(hook.SecretHash, Hash(proof.Secret))
            ? null
            : $"The {SecretHeader} header is wrong. {Reissue}";
    }

    private InboundEvent Parse(byte[] body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new ToolException(
                $"The body is not valid JSON (line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1}). Send one JSON object.",
                ex
            );
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ToolException("The body is not a JSON object. Send one object with id, type and title.");
            var type = Text(root, "type", 40, required: true)!;
            if (!EventTypes.Contains(type))
                throw new ToolException($"The event type '{type}' is not accepted. Use one of: {string.Join(", ", EventTypes)}.");
            var now = time.GetUtcNow();
            var occurred = now;
            if (Text(root, "occurredAt", 40) is { } when)
            {
                // A time without an offset would be read in the server's zone, which the sender does not know.
                if (!Regex.IsMatch(when, @"T.*(Z|[+-]\d{2}:\d{2})\z")
                    || !DateTimeOffset.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.None, out occurred))
                    throw new ToolException("The occurredAt field is not an ISO 8601 time with an offset. Send a value such as 2026-01-31T18:30:00Z, or leave it out.");
                occurred = occurred.ToUniversalTime();
            }
            return new InboundEvent
            {
                DeliveryId = Text(root, "id", MaxDeliveryId, required: true)!,
                Type = type,
                Title = Text(root, "title", MaxTitle, required: true)!,
                Detail = Text(root, "detail", MaxDetail),
                Url = WebAddress.Normalize(Text(root, "url", MaxUrl), "url field", MaxUrl),
                OccurredAt = occurred,
                ReceivedAt = now,
            };
        }
    }

    // Line breaks and other control characters are refused: these lines are shown as they are.
    private static string? Text(JsonElement root, string name, int maximum, bool required = false)
    {
        var text = "";
        if (root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null)
        {
            if (value.ValueKind != JsonValueKind.String)
                throw new ToolException($"The {name} field must be a string. Send it in quotes.");
            try
            {
                text = value.GetString()!.Trim();
            }
            catch (InvalidOperationException ex)
            {
                throw new ToolException($"The {name} field is not valid Unicode text. Send it as UTF-8 with no unpaired surrogate escapes.", ex);
            }
        }
        if (text.Length == 0)
            return required ? throw new ToolException($"The {name} field is missing or empty. Every event needs id, type and title.") : null;
        if (text.Length > maximum || text.Any(char.IsControl))
            throw new ToolException($"The {name} field has no line breaks and at most {maximum} characters; this one has {text.Length}. Send a shorter single line.");
        return text;
    }

    private static Task<(HouseholdCaller Caller, Guid Household)> CallerAsync(CoreDbContext core, CancellationToken ct) =>
        HouseholdAccess.ResolveMemberAsync(core, "events from other apps", ct);

    private static string Random() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    private static bool Same(byte[] expected, byte[] given) => CryptographicOperations.FixedTimeEquals(expected, given);

    private static bool IsUnique(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
