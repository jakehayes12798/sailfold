namespace Sailfold.Lens.Vehicles.Models;

/// <summary>A household vehicle. Its owner is the data subject: access follows the owner and the listed drivers.</summary>
public sealed class Vehicle
{
    /// <summary>Gets or sets the vehicle id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the household, supplied by the scoped database session.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the person who owns the vehicle.</summary>
    public Guid OwnerPersonId { get; set; }

    /// <summary>Gets or sets the household's name for the vehicle.</summary>
    public string Name { get; set; } = "";

    /// <summary>Gets or sets the normalized name, unique per owner.</summary>
    public string NameKey { get; set; } = "";

    /// <summary>Gets or sets the manufacturer.</summary>
    public string? Make { get; set; }

    /// <summary>Gets or sets the model.</summary>
    public string? Model { get; set; }

    /// <summary>Gets or sets the model year.</summary>
    public int? ModelYear { get; set; }

    /// <summary>Gets or sets the odometer unit, <c>mi</c> or <c>km</c>.</summary>
    public string DistanceUnit { get; set; } = "mi";

    /// <summary>Gets or sets the encrypted VIN. The plaintext is never stored.</summary>
    public byte[]? ProtectedVin { get; set; }

    /// <summary>Gets or sets when the vehicle was added.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A person who drives a vehicle they do not own: they can read it and record readings and service.</summary>
public sealed class VehicleDriver
{
    /// <summary>Gets or sets the vehicle.</summary>
    public Guid VehicleId { get; set; }

    /// <summary>Gets or sets the driving person.</summary>
    public Guid PersonId { get; set; }

    /// <summary>Gets or sets the household, supplied by the scoped database session.</summary>
    public Guid HouseholdId { get; set; }
}

/// <summary>Fields shared by the dated records that belong to one vehicle.</summary>
public abstract class VehicleRecord
{
    /// <summary>Gets or sets the record id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the household, supplied by the scoped database session.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the vehicle.</summary>
    public Guid VehicleId { get; set; }

    /// <summary>Gets or sets where the information came from, such as <c>manual</c> or <c>document</c>.</summary>
    public string Source { get; set; } = "manual";

    /// <summary>Gets or sets when the record was saved.</summary>
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the person who saved it.</summary>
    public Guid RecordedByPersonId { get; set; }
}

/// <summary>One odometer reading. A correction adds a new reading and marks the old one superseded; nothing is overwritten.</summary>
public sealed class OdometerReading : VehicleRecord
{
    /// <summary>Gets or sets the date of the reading.</summary>
    public DateOnly ReadOn { get; set; }

    /// <summary>Gets or sets the reading in the vehicle's distance unit.</summary>
    public int Value { get; set; }

    /// <summary>Gets or sets <c>exact</c> or <c>estimated</c>.</summary>
    public string Confidence { get; set; } = "exact";

    /// <summary>Gets or sets the reading this one corrects.</summary>
    public Guid? CorrectsId { get; set; }

    /// <summary>Gets or sets why the correction was made.</summary>
    public string? CorrectionReason { get; set; }

    /// <summary>Gets or sets when a later correction replaced this reading; null while it counts.</summary>
    public DateTimeOffset? SupersededAt { get; set; }
}

/// <summary>A service, repair, part, tire change or recall visit, with an optional next-due schedule.</summary>
public sealed class ServiceRecord : VehicleRecord
{
    /// <summary>Gets or sets the kind of service.</summary>
    public string Category { get; set; } = "";

    /// <summary>Gets or sets what was done.</summary>
    public string Description { get; set; } = "";

    /// <summary>Gets or sets the normalized description used to detect a repeated import.</summary>
    public string DescriptionKey { get; set; } = "";

    /// <summary>Gets or sets when the work was done.</summary>
    public DateOnly PerformedOn { get; set; }

    /// <summary>Gets or sets the odometer at the visit.</summary>
    public int? Odometer { get; set; }

    /// <summary>Gets or sets the cost.</summary>
    public decimal? Cost { get; set; }

    /// <summary>Gets or sets the ISO currency code of the cost.</summary>
    public string? Currency { get; set; }

    /// <summary>Gets or sets who did the work.</summary>
    public string? Vendor { get; set; }

    /// <summary>Gets or sets the date the next service of this kind is due.</summary>
    public DateOnly? NextDueOn { get; set; }

    /// <summary>Gets or sets the odometer at which the next service of this kind is due.</summary>
    public int? NextDueOdometer { get; set; }

    /// <summary>Gets or sets where the next-due interval came from: <c>user_entered</c>, <c>manufacturer</c> or <c>source</c>.</summary>
    public string? NextDueBasis { get; set; }

    /// <summary>Gets or sets when the record was voided as a mistake; null while it counts.</summary>
    public DateTimeOffset? VoidedAt { get; set; }

    /// <summary>Gets or sets why it was voided.</summary>
    public string? VoidReason { get; set; }
}

/// <summary>A registration, inspection, insurance, warranty or other renewal date.</summary>
public sealed class Renewal : VehicleRecord
{
    /// <summary>Gets or sets what renews.</summary>
    public string Kind { get; set; } = "";

    /// <summary>Gets or sets when it is due.</summary>
    public DateOnly DueOn { get; set; }

    /// <summary>Gets or sets a short note.</summary>
    public string? Note { get; set; }

    /// <summary>Gets or sets when the renewal was closed; null while it is open.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Gets or sets <c>completed</c> or <c>cancelled</c>.</summary>
    public string? ClosedAs { get; set; }
}
