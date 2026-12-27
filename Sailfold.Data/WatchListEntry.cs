namespace Sailfold.Data;

/// <summary>
/// A movie or show on the household's one watch list, owned or not. It holds only what a member typed.
/// </summary>
public sealed class WatchListEntry
{
    /// <summary>The entry's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household the list belongs to.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The title as the member first wrote it.</summary>
    public string Title { get; set; } = "";

    /// <summary>The title reduced to lower-case letters and digits, which is what duplicates are found by.</summary>
    public string TitleKey { get; set; } = "";

    /// <summary>"movie" or "show".</summary>
    public string Kind { get; set; } = "";

    /// <summary>The release year, when a member gave one. It tells remakes apart.</summary>
    public int? Year { get; set; }

    /// <summary>The person who added it.</summary>
    public Guid AddedByPersonId { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}
