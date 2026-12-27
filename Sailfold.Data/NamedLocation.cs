namespace Sailfold.Data;

/// <summary>
/// A place a person chose by name, such as "home", for weather and environment questions. Only the rounded point is kept: no
/// address, no device location and no location history.
/// </summary>
public sealed class NamedLocation
{
    /// <summary>The location's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household the location belongs to.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The person who added it.</summary>
    public Guid OwnerPersonId { get; set; }

    /// <summary>The name the household uses for it, in lower case.</summary>
    public string Name { get; set; } = "";

    /// <summary>Degrees north, rounded before it is stored.</summary>
    public double Latitude { get; set; }

    /// <summary>Degrees east, rounded before it is stored.</summary>
    public double Longitude { get; set; }

    /// <summary>True when everyone in the household may use it and any adult may remove it; otherwise it is the owner's alone.</summary>
    public bool IsShared { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
