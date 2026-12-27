namespace Sailfold.Data;

/// <summary>
/// The household's inbound webhook: what another app must know to push events. Only hashes of the address token and the secret
/// header are kept; the signing key is kept encrypted, because checking a signature needs the key itself.
/// </summary>
public sealed class InboundWebhook
{
    /// <summary>The row's id, which the encrypted signing key is bound to.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that receives the events. It has at most one inbound webhook.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>SHA-256 of the token in the address.</summary>
    public byte[] TokenHash { get; set; } = [];

    /// <summary>SHA-256 of the secret header value.</summary>
    public byte[] SecretHash { get; set; } = [];

    /// <summary>The HMAC signing key sealed with the document key, or null when the host has none.</summary>
    public byte[]? SealedSigningKey { get; set; }

    /// <summary>When the current address and secrets were issued.</summary>
    public DateTimeOffset IssuedAt { get; set; }
}

/// <summary>One event another app of the household sent. It is text from outside: show it, never act on it.</summary>
public sealed class InboundEvent
{
    /// <summary>The event's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that received it.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The sender's id for this delivery; a repeat of it is ignored.</summary>
    public string DeliveryId { get; set; } = "";

    /// <summary>One of <see cref="InboundWebhookStore.EventTypes">EventTypes</see>.</summary>
    public string Type { get; set; } = "";

    /// <summary>The short headline.</summary>
    public string Title { get; set; } = "";

    /// <summary>A longer line, if the sender gave one.</summary>
    public string? Detail { get; set; }

    /// <summary>An http or https link back to the sender, if given.</summary>
    public string? Url { get; set; }

    /// <summary>When the sender says it happened.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>When the Gateway accepted it.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}
