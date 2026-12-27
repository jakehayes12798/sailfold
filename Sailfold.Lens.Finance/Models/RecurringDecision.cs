namespace Sailfold.Lens.Finance.Models;

/// <summary>
/// What a person decided about one detected series of charges. Detection is computed from stored transactions on every read, so this
/// row holds only the person's choices and never changes what was observed.
/// </summary>
public class RecurringDecision
{
    /// <summary>The person says this is a real recurring charge.</summary>
    public const string Confirmed = "confirmed";

    /// <summary>The person says this is not a recurring charge.</summary>
    public const string Dismissed = "dismissed";

    /// <summary>The person cancelled it with the merchant; later charges are reported.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>Row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The owning household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The person whose charges these are.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>The stable id of the series: a hash of account, merchant and currency.</summary>
    public string SeriesId { get; set; } = "";

    /// <summary><see cref="Confirmed">Confirmed</see>, <see cref="Dismissed">Dismissed</see>, <see cref="Cancelled">Cancelled</see>, or null when undecided.</summary>
    public string? Status { get; set; }

    /// <summary>The person's own name for the charge, or null to use the merchant's.</summary>
    public string? DisplayName { get; set; }

    /// <summary>The cadence the person confirmed, or null to use the detected one.</summary>
    public string? Cadence { get; set; }

    /// <summary>When the person says it was cancelled.</summary>
    public DateOnly? CancelledOn { get; set; }

    /// <summary>The series this one is part of, such as the same subscription on a replacement card; null when it stands alone.</summary>
    public string? MergedIntoSeriesId { get; set; }

    /// <summary>When the decision last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
