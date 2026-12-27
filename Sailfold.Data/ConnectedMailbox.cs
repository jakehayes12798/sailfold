namespace Sailfold.Data;

/// <summary>
/// One Google mailbox a person connected. No address or message content is stored: only the name the household gave it and
/// where its refresh token lives in Secrets Manager.
/// </summary>
public sealed class ConnectedMailbox
{
    /// <summary>The mailbox's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household the mailbox belongs to.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The person who connected it.</summary>
    public Guid OwnerPersonId { get; set; }

    /// <summary>The name the household uses for it, such as "family".</summary>
    public string Alias { get; set; } = "";

    /// <summary>True when every adult in the household may read and disconnect it; otherwise only the owner may.</summary>
    public bool IsShared { get; set; }

    /// <summary>The Secrets Manager id of the refresh token.</summary>
    public string TokenSecretId { get; set; } = "";

    /// <summary>When the mailbox was last connected.</summary>
    public DateTimeOffset ConnectedAt { get; set; } = DateTimeOffset.UtcNow;
}
