namespace Sailfold.Data;

/// <summary>One session-bound action proposal and its single durable outcome.</summary>
public sealed class ConfirmedActionProposal
{
    /// <summary>The identifier used to review and confirm the proposal.</summary>
    public Guid Id { get; set; }

    /// <summary>The login account that prepared the proposal.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The person who owns the affected resource.</summary>
    public Guid PersonId { get; set; }

    /// <summary>The authenticated native session that may confirm the proposal.</summary>
    public Guid SessionId { get; set; }

    /// <summary>The server-owned action name.</summary>
    public string Action { get; set; } = "";

    /// <summary>The version of the resource included in the review. For an action on one stored record (a bank connection) it is that record's id.</summary>
    public Guid ResourceVersion { get; set; }

    /// <summary>Canonical typed inputs and the reviewed resource state for a chat action.</summary>
    public string? ReviewPayload { get; set; }

    /// <summary>The SHA-256 digest of the immutable review details.</summary>
    public string Hash { get; set; } = "";

    /// <summary>The exact key to send on confirmation and retry.</summary>
    public Guid IdempotencyKey { get; set; }

    /// <summary>The time at which the proposal was prepared.</summary>
    public DateTimeOffset PreparedAt { get; set; }

    /// <summary>The exclusive deadline to confirm an unconsumed proposal.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>The receipt ID once the proposal has been consumed.</summary>
    public Guid? ReceiptId { get; set; }

    /// <summary>The time at which the outcome was recorded.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>The durable outcome, or null until confirmation.</summary>
    public string? Outcome { get; set; }
}
