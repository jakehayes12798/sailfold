namespace Sailfold.Data;

/// <summary>Who besides the owner (and the owner's active guardians) may see a commitment.</summary>
public static class CommitmentVisibility
{
    /// <summary>Only the owner and the owner's active guardians.</summary>
    public const string Private = "private";

    /// <summary>Also the people named on the commitment.</summary>
    public const string Selected = "selected";

    /// <summary>Also every person in the household who has a linked login.</summary>
    public const string Household = "household";
}

/// <summary>The lifecycle states of a commitment.</summary>
public static class CommitmentStatus
{
    /// <summary>Not yet done.</summary>
    public const string Open = "open";

    /// <summary>Completed.</summary>
    public const string Done = "done";

    /// <summary>No longer needed.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>A household responsibility that one person owns.</summary>
public sealed class Commitment
{
    /// <summary>Gets or sets the commitment id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the owning household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the person who is responsible for it and controls who sees it.</summary>
    public Guid OwnerPersonId { get; set; }

    /// <summary>Gets or sets what has to be done, up to 200 characters.</summary>
    public string Title { get; set; } = "";

    /// <summary>Gets or sets the normalized title that prevents the same open commitment being added twice.</summary>
    public string TitleKey { get; set; } = "";

    /// <summary>Gets or sets the due date, or null when none was given.</summary>
    public DateOnly? DueOn { get; set; }

    /// <summary>Gets or sets one of the <see cref="CommitmentStatus">CommitmentStatus</see> values.</summary>
    public string Status { get; set; } = CommitmentStatus.Open;

    /// <summary>Gets or sets one of the <see cref="CommitmentVisibility">CommitmentVisibility</see> values.</summary>
    public string Visibility { get; set; } = CommitmentVisibility.Private;

    /// <summary>Gets or sets the people who may see it; used only when visibility is selected.</summary>
    public List<Guid> SharedWith { get; set; } = [];

    /// <summary>Gets or sets when it was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the PostgreSQL row version, so two simultaneous changes cannot both apply.</summary>
    public uint Version { get; set; }
}

/// <summary>One entry in a commitment's append-only history. It never holds the title.</summary>
public sealed class CommitmentEvent
{
    /// <summary>Gets or sets the entry id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the owning household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the commitment the entry is about.</summary>
    public Guid CommitmentId { get; set; }

    /// <summary>Gets or sets the person who made the change.</summary>
    public Guid ActorPersonId { get; set; }

    /// <summary>Gets or sets what happened: created, updated, visibility_changed, completed, reopened or cancelled.</summary>
    public string Action { get; set; } = "";

    /// <summary>Gets or sets the due date after the change.</summary>
    public DateOnly? DueOn { get; set; }

    /// <summary>Gets or sets the visibility after the change.</summary>
    public string Visibility { get; set; } = "";

    /// <summary>Gets or sets when it happened.</summary>
    public DateTimeOffset At { get; set; }
}
