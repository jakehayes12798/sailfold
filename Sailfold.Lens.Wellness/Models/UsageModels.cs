namespace Sailfold.Lens.Wellness.Models;

/// <summary>One install of the Android app that reports usage, owned by the person who first uploaded from it.</summary>
public sealed class UsageDevice
{
    /// <summary>Gets or sets the random identifier the phone generated for this install.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the person the phone belongs to.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Gets or sets the short display label, or null when none was given.</summary>
    public string? Label { get; set; }

    /// <summary>Gets or sets the last reported Usage Access state: <c>granted</c> or <c>revoked</c>.</summary>
    public string Access { get; set; } = "";

    /// <summary>Gets or sets the phone's time zone at its last report.</summary>
    public string TimeZone { get; set; } = "";

    /// <summary>Gets or sets when the phone last collected, by its own clock.</summary>
    public DateTimeOffset LastCollectedAt { get; set; }

    /// <summary>Gets or sets when the server last accepted an upload.</summary>
    public DateTimeOffset LastSyncedAt { get; set; }

    /// <summary>Gets or sets when the device was removed and its usage deleted, or null while it is connected.</summary>
    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>One device-local calendar day of screen time.</summary>
public sealed class UsageDay
{
    /// <summary>Gets or sets the device.</summary>
    public Guid DeviceId { get; set; }

    /// <summary>Gets or sets the local calendar date on the device.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Gets or sets the household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the person the usage belongs to.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Gets or sets when the local day started.</summary>
    public DateTimeOffset StartsAt { get; set; }

    /// <summary>Gets or sets when the day ended, or when it was collected if it had not ended.</summary>
    public DateTimeOffset EndsAt { get; set; }

    /// <summary>Gets or sets the time zone the day boundaries were computed in.</summary>
    public string TimeZone { get; set; } = "";

    /// <summary>Gets or sets a value indicating whether the day had ended when it was collected.</summary>
    public bool Complete { get; set; }

    /// <summary>Gets or sets the seconds during which any app was in the foreground, counting overlaps once.</summary>
    public int TotalSeconds { get; set; }

    /// <summary>Gets or sets when the phone collected these figures.</summary>
    public DateTimeOffset CollectedAt { get; set; }

    /// <summary>Gets or sets the per-app totals.</summary>
    public List<AppUsage> Apps { get; set; } = [];
}

/// <summary>One app's foreground seconds on one device and day.</summary>
public sealed class AppUsage
{
    /// <summary>Gets or sets the device.</summary>
    public Guid DeviceId { get; set; }

    /// <summary>Gets or sets the local calendar date on the device.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Gets or sets the Android package name, which stays the app's identity if it is renamed or removed.</summary>
    public string Package { get; set; } = "";

    /// <summary>Gets or sets the household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the person the usage belongs to.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Gets or sets the foreground seconds.</summary>
    public int Seconds { get; set; }

    /// <summary>Gets or sets the app's display name at collection time, when the phone could read it.</summary>
    public string? Label { get; set; }

    /// <summary>Gets or sets the Android app category, when the app declares one.</summary>
    public string? Category { get; set; }
}
