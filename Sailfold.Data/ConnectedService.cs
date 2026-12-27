namespace Sailfold.Data;

/// <summary>
/// Another app the household opens from the launcher, such as its recipe or photo app. The household enters the address itself,
/// so the repository holds none.
/// </summary>
public sealed class ConnectedService
{
    /// <summary>The service's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that uses it.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The name shown in the launcher.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name reduced to lower-case letters and digits, which is what duplicates are found by.</summary>
    public string NameKey { get; set; } = "";

    /// <summary>A short line saying what the service is for.</summary>
    public string? Subtitle { get; set; }

    /// <summary>The http or https address it opens, or null until a member enters one.</summary>
    public string? Url { get; set; }

    /// <summary>Which of the built-in icons it shows.</summary>
    public string IconKey { get; set; } = ConnectedServiceStore.DefaultIcon;

    /// <summary>Its place in the launcher, lowest first.</summary>
    public int SortOrder { get; set; }

    /// <summary>False when it is kept but left out of the launcher.</summary>
    public bool IsEnabled { get; set; } = true;
}
