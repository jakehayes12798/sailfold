using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Text;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Vehicles.Models;
using Sailfold.Lens.Vehicles.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Vehicles.Tools;

/// <summary>Write tools for the Vehicles Lens. History is append-only: mistakes are corrected or voided, not overwritten.</summary>
/// <param name="dbFactory">The vehicles context factory.</param>
/// <param name="coreFactory">The core context factory, for people.</param>
/// <param name="access">The vehicle access policy.</param>
/// <param name="files">The codec that protects the VIN.</param>
/// <param name="time">The clock.</param>
[McpServerToolType]
public sealed class VehicleWriteTools(
    IDbContextFactory<VehiclesDbContext> dbFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    VehicleAccess access,
    DocumentFiles files,
    TimeProvider time
)
{
    private const string AddTool = "add_vehicle";
    private const string VinTool = "set_vehicle_vin";
    private const string AddDriverTool = "add_vehicle_driver";
    private const string RemoveDriverTool = "remove_vehicle_driver";
    private const string OdometerTool = "record_vehicle_odometer";
    private const string CorrectTool = "correct_vehicle_odometer";
    private const string ServiceTool = "record_vehicle_service";
    private const string VoidTool = "void_vehicle_service";
    private const string RenewalTool = "add_vehicle_renewal";
    private const string CloseTool = "close_vehicle_renewal";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Units = ["mi", "km"];
    private static readonly string[] Sources = ["manual", "document"];
    private static readonly string[] Confidences = ["exact", "estimated"];
    private static readonly string[] Bases = ["user_entered", "manufacturer", "source"];
    private static readonly string[] Outcomes = ["completed", "cancelled"];
    private static readonly string[] Categories =
    [
        "oil_change",
        "tire_rotation",
        "tire_replacement",
        "brakes",
        "battery",
        "filter",
        "fluid",
        "inspection",
        "recall",
        "repair",
        "part",
        "other",
    ];
    private static readonly string[] Kinds =
    [
        "registration",
        "inspection",
        "insurance",
        "warranty",
        "other",
    ];

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    /// <summary>Adds a vehicle owned by the caller or their child.</summary>
    /// <param name="name">The household's name for it.</param>
    /// <param name="owner"><c>me</c> or a child's name.</param>
    /// <param name="make">Manufacturer.</param>
    /// <param name="model">Model.</param>
    /// <param name="modelYear">Model year.</param>
    /// <param name="distanceUnit">mi or km.</param>
    /// <returns>The new vehicle id.</returns>
    [
        McpServerTool(Name = AddTool),
        Description(
            "Add a vehicle. name is the household's own name for it; owner is 'me' (default) or a child's name you are guardian of; distanceUnit is mi (default) or km. Do not put a VIN in any field: use set_vehicle_vin."
        )
    ]
    public Task<string> AddAsync(
        string name,
        string? owner = null,
        string? make = null,
        string? model = null,
        int? modelYear = null,
        string? distanceUnit = null
    ) => ToolErrors.RunAsync(AddTool, async () =>
        {
            var caller = await access.CallerAsync();
            var vehicle = new Vehicle
            {
                Name = VehicleInput.Required(name, nameof(name), 100),
                Make = VehicleInput.Text(make, nameof(make), 100),
                Model = VehicleInput.Text(model, nameof(model), 100),
                ModelYear = modelYear is null or (>= 1886 and <= 2200)
                    ? modelYear
                    : throw new ArgumentException($"modelYear {modelYear} must be between 1886 and 2200. Correct it, or leave it out."),
                DistanceUnit = VehicleInput.Choice(distanceUnit, nameof(distanceUnit), Units, "mi"),
            };
            vehicle.NameKey = NameKey.Normalize(vehicle.Name);
            if (vehicle.NameKey.Length == 0)
                throw new ArgumentException("name must contain at least one letter or digit.");

            await using var core = await coreFactory.CreateDbContextAsync();
            var wanted = owner?.Trim();
            if (
                string.IsNullOrEmpty(wanted)
                || wanted.Equals("me", StringComparison.OrdinalIgnoreCase)
            )
                vehicle.OwnerPersonId = caller.PersonId!.Value;
            else
            {
                var person = await PersonAsync(core, wanted);
                if (!await HouseholdAccess.CanManageAsync(core, caller.PersonId!.Value, person.Id))
                    throw new UnauthorizedAccessException(
                        "You can add a vehicle only for yourself or a child you are guardian of. Ask that person to add it."
                    );
                vehicle.OwnerPersonId = person.Id;
            }

            await using var db = await dbFactory.CreateDbContextAsync();
            var existing = await db.Vehicles.FirstOrDefaultAsync(v =>
                v.OwnerPersonId == vehicle.OwnerPersonId && v.NameKey == vehicle.NameKey
            );
            if (existing is not null)
                return Result(
                    new
                    {
                        vehicleId = existing.Id,
                        added = false,
                        note = "That owner already has a vehicle with this name; nothing was changed.",
                    }
                );
            db.Vehicles.Add(vehicle);
            await VehicleInput.SaveAsync(db);
            return Result(new { vehicleId = vehicle.Id, added = true });
        });

    /// <summary>Stores a vehicle's VIN encrypted, or removes it.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="vin">The VIN, or blank to remove the stored one.</param>
    /// <returns>Whether a VIN is now stored; never the VIN.</returns>
    [
        McpServerTool(Name = VinTool),
        Description(
            "Save a vehicle's VIN, encrypted, or remove it by leaving vin blank. Owner or guardian only. Needs document encryption configured on the household PC."
        )
    ]
    public Task<string> SetVinAsync(string vehicle, string? vin = null) =>
        ToolErrors.RunAsync(VinTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, VinTool, requireManage: true);
            var row = found.Vehicle;
            if (string.IsNullOrWhiteSpace(vin))
                row.ProtectedVin = null;
            else
            {
                var checkedVin = VehicleInput.Vin(vin);
                if (!files.EncryptionEnabled)
                    throw new ToolException(
                        "The VIN was not saved because document encryption is not configured, and VINs are only stored encrypted. Set Sailfold:Documents:EncryptionKeySecretId on the household PC, restart the gateway and retry."
                    );
                row.ProtectedVin = files.SealField(checkedVin, row.Id);
            }
            await db.SaveChangesAsync();
            return Result(new { vehicleId = row.Id, hasVin = row.ProtectedVin is not null });
        });

    /// <summary>Lets another household person see a vehicle and record its readings and service.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="person">The person's full name.</param>
    /// <returns>Whether the association was added.</returns>
    [
        McpServerTool(Name = AddDriverTool),
        Description(
            "Add a household person as a driver of a vehicle: they can see its history and renewals and record odometer readings and service. Owner or guardian only."
        )
    ]
    public Task<string> AddDriverAsync(string vehicle, string person) =>
        ToolErrors.RunAsync(AddDriverTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, AddDriverTool, requireManage: true);
            await using var core = await coreFactory.CreateDbContextAsync();
            var driver = await PersonAsync(core, person);
            var id = found.Vehicle.Id;
            var add =
                driver.Id != found.Vehicle.OwnerPersonId
                && !await db.Drivers.AnyAsync(d => d.VehicleId == id && d.PersonId == driver.Id);
            if (add)
            {
                db.Drivers.Add(new VehicleDriver { VehicleId = id, PersonId = driver.Id });
                await VehicleInput.SaveAsync(db);
            }
            return Result(new { vehicleId = id, added = add });
        });

    /// <summary>Removes a driver's access.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="person">The driver's full name.</param>
    /// <returns>Whether an association was removed.</returns>
    [
        McpServerTool(Name = RemoveDriverTool, Destructive = true),
        Description(
            "Remove a driver from a vehicle, ending their access to it. Owner or guardian only."
        )
    ]
    public Task<string> RemoveDriverAsync(string vehicle, string person) =>
        ToolErrors.RunAsync(RemoveDriverTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(
                db,
                vehicle,
                RemoveDriverTool,
                requireManage: true
            );
            await using var core = await coreFactory.CreateDbContextAsync();
            var driver = await PersonAsync(core, person);
            var removed = await db
                .Drivers.Where(d => d.VehicleId == found.Vehicle.Id && d.PersonId == driver.Id)
                .ExecuteDeleteAsync();
            return Result(new { vehicleId = found.Vehicle.Id, removed = removed > 0 });
        });

    /// <summary>Records an odometer reading.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="value">The reading in the vehicle's unit.</param>
    /// <param name="readOn">Date of the reading.</param>
    /// <param name="source">manual or document.</param>
    /// <param name="confidence">exact or estimated.</param>
    /// <param name="allowOutOfSequence">Accept a value that contradicts other readings, such as after an odometer replacement.</param>
    /// <returns>The reading id.</returns>
    [
        McpServerTool(Name = OdometerTool),
        Description(
            "Record an odometer reading. readOn is yyyy-MM-dd; source is manual (default) or document; confidence is exact (default) or estimated. A value lower than an earlier reading or higher than a later one is refused: fix a wrong reading with correct_vehicle_odometer, or set allowOutOfSequence only when the person confirms the odometer was replaced or rolled over."
        )
    ]
    public Task<string> RecordOdometerAsync(
        string vehicle,
        int value,
        string readOn,
        string? source = null,
        string? confidence = null,
        bool allowOutOfSequence = false
    ) => ToolErrors.RunAsync(OdometerTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, OdometerTool);
            var reading = new OdometerReading
            {
                VehicleId = found.Vehicle.Id,
                Value = VehicleInput.Distance(value, nameof(value)),
                ReadOn = VehicleInput.Date(readOn, nameof(readOn), Today, past: true),
                Source = VehicleInput.Choice(source, nameof(source), Sources, "manual"),
                Confidence = VehicleInput.Choice(
                    confidence,
                    nameof(confidence),
                    Confidences,
                    "exact"
                ),
                RecordedByPersonId = found.PersonId,
            };
            var active = await ActiveReadingsAsync(db, found.Vehicle.Id);
            var same = active.FirstOrDefault(r =>
                r.ReadOn == reading.ReadOn && r.Value == reading.Value
            );
            if (same is not null)
                return Result(
                    new
                    {
                        readingId = same.Id,
                        added = false,
                        note = "This reading is already recorded.",
                    }
                );
            if (!allowOutOfSequence)
                CheckSequence(active, reading);
            db.OdometerReadings.Add(reading);
            await VehicleInput.SaveAsync(db);
            return Result(new { readingId = reading.Id, added = true });
        });

    /// <summary>Corrects a wrong reading, keeping the original.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="readingId">The wrong reading.</param>
    /// <param name="value">The right value.</param>
    /// <param name="reason">Why it was wrong.</param>
    /// <param name="readOn">The right date, when the date was wrong.</param>
    /// <param name="allowOutOfSequence">Accept a value that contradicts other readings.</param>
    /// <param name="confidence">exact or estimated; the original reading's when omitted.</param>
    /// <returns>The new reading id.</returns>
    [
        McpServerTool(Name = CorrectTool),
        Description(
            "Correct a wrong odometer reading (readingId from get_vehicle_history). The original is kept and marked corrected. Give the right value, a short reason and, if the date was wrong, readOn. confidence (exact or estimated) stays as the original unless given. A driver can correct only their own readings."
        )
    ]
    public Task<string> CorrectOdometerAsync(
        string vehicle,
        Guid readingId,
        int value,
        string reason,
        string? readOn = null,
        bool allowOutOfSequence = false,
        string? confidence = null
    ) => ToolErrors.RunAsync(CorrectTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, CorrectTool);
            var active = await ActiveReadingsAsync(db, found.Vehicle.Id);
            var old = active.FirstOrDefault(r => r.Id == readingId)
                ?? throw new ToolException(
                    "That readingId is not a current reading of this vehicle (it may already be corrected). Use one from get_vehicle_history whose corrected flag is false."
                );
            RequireOwnEntry(found, old);
            var reading = new OdometerReading
            {
                VehicleId = found.Vehicle.Id,
                Value = VehicleInput.Distance(value, nameof(value)),
                ReadOn = readOn is null
                    ? old.ReadOn
                    : VehicleInput.Date(readOn, nameof(readOn), Today, past: true),
                Source = old.Source,
                Confidence = VehicleInput.Choice(
                    confidence,
                    nameof(confidence),
                    Confidences,
                    old.Confidence
                ),
                RecordedByPersonId = found.PersonId,
                CorrectsId = old.Id,
                CorrectionReason = VehicleInput.Required(reason, nameof(reason), 500),
            };
            if (active.Any(r => r.ReadOn == reading.ReadOn && r.Value == reading.Value))
                throw new ToolException(
                    "A current reading with that date and value already exists, so nothing was changed."
                );
            if (!allowOutOfSequence)
                CheckSequence(active.Where(r => r.Id != old.Id), reading);
            old.SupersededAt = time.GetUtcNow();
            db.OdometerReadings.Add(reading);
            await VehicleInput.SaveAsync(db);
            return Result(new { readingId = reading.Id, corrected = old.Id });
        });

    /// <summary>Records a service, repair, part, tire change or recall visit.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="category">Kind of service.</param>
    /// <param name="description">What was done.</param>
    /// <param name="performedOn">When.</param>
    /// <param name="odometer">Odometer at the visit.</param>
    /// <param name="cost">Cost.</param>
    /// <param name="currency">ISO currency code.</param>
    /// <param name="vendor">Who did it.</param>
    /// <param name="source">manual or document.</param>
    /// <param name="nextDueOn">Next due date.</param>
    /// <param name="nextDueOdometer">Next due odometer.</param>
    /// <param name="nextDueBasis">Where the next-due interval came from.</param>
    /// <returns>The record id, and what an existing duplicate gained or disagrees on.</returns>
    [
        McpServerTool(Name = ServiceTool),
        Description(
            "Record vehicle service. category: oil_change, tire_rotation, tire_replacement, brakes, battery, filter, fluid, inspection, recall, repair, part or other. Dates are yyyy-MM-dd; currency defaults to USD when cost is given. With nextDueOn or nextDueOdometer, nextDueBasis is user_entered (default), manufacturer or source; never invent an interval. The newest record of a kind replaces the older schedule; for brakes, filter, fluid, recall, repair, part and other, a kind also needs the same description. Re-importing the same date, category and description adds nothing: blank fields are filled and differences reported."
        )
    ]
    public Task<string> RecordServiceAsync(
        string vehicle,
        string category,
        string description,
        string performedOn,
        int? odometer = null,
        decimal? cost = null,
        string? currency = null,
        string? vendor = null,
        string? source = null,
        string? nextDueOn = null,
        int? nextDueOdometer = null,
        string? nextDueBasis = null
    ) => ToolErrors.RunAsync(ServiceTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, ServiceTool);
            var record = new ServiceRecord
            {
                VehicleId = found.Vehicle.Id,
                Category = VehicleInput.Choice(category, nameof(category), Categories),
                Description = VehicleInput.Required(description, nameof(description), 500),
                PerformedOn = VehicleInput.Date(
                    performedOn,
                    nameof(performedOn),
                    Today,
                    past: true
                ),
                Odometer = odometer is { } o ? VehicleInput.Distance(o, nameof(odometer)) : null,
                Cost = Cost(cost),
                Currency = Currency(currency, cost),
                Vendor = VehicleInput.Text(vendor, nameof(vendor), 200),
                Source = VehicleInput.Choice(source, nameof(source), Sources, "manual"),
                NextDueOn = string.IsNullOrWhiteSpace(nextDueOn)
                    ? null
                    : VehicleInput.Date(nextDueOn, nameof(nextDueOn), Today, past: false),
                NextDueOdometer = nextDueOdometer is { } n
                    ? VehicleInput.Distance(n, nameof(nextDueOdometer))
                    : null,
                RecordedByPersonId = found.PersonId,
            };
            record.DescriptionKey = NameKey.Normalize(record.Description);
            if (record.DescriptionKey.Length == 0)
                throw new ArgumentException(
                    "description must contain at least one letter or digit."
                );
            if (record.NextDueOn <= record.PerformedOn)
                throw new ArgumentException("nextDueOn must be after performedOn.");
            if (record.NextDueOdometer <= record.Odometer)
                throw new ArgumentException("nextDueOdometer must be greater than odometer.");
            if (record.NextDueOn is not null || record.NextDueOdometer is not null)
                record.NextDueBasis = VehicleInput.Choice(
                    nextDueBasis,
                    nameof(nextDueBasis),
                    Bases,
                    "user_entered"
                );

            var existing = await db.ServiceRecords.FirstOrDefaultAsync(s =>
                s.VehicleId == record.VehicleId
                && s.PerformedOn == record.PerformedOn
                && s.Category == record.Category
                && s.DescriptionKey == record.DescriptionKey
                && s.VoidedAt == null
            );
            if (existing is null)
            {
                db.ServiceRecords.Add(record);
                await VehicleInput.SaveAsync(db);
                return Result(new { serviceId = record.Id, added = true });
            }
            if (!found.Manages && existing.RecordedByPersonId != found.PersonId)
                return Result(
                    new
                    {
                        serviceId = existing.Id,
                        added = false,
                        note = "This service was already recorded by someone else and was left unchanged.",
                    }
                );
            var (filled, differs) = Merge(existing, record);
            await db.SaveChangesAsync();
            return Result(
                new
                {
                    serviceId = existing.Id,
                    added = false,
                    filled,
                    differs,
                    note = differs.Count == 0
                        ? "This service was already recorded."
                        : "This service was already recorded with different values, which were kept. If they are wrong, void it with void_vehicle_service and record it again.",
                }
            );
        });

    /// <summary>Voids a service record entered by mistake.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="serviceId">The record.</param>
    /// <param name="reason">Why.</param>
    /// <returns>The voided id.</returns>
    [
        McpServerTool(Name = VoidTool, Destructive = true),
        Description(
            "Void a mistaken service record (serviceId from get_vehicle_history). It stays in history marked voided and no longer counts toward costs or due dates. A driver can void only their own records."
        )
    ]
    public Task<string> VoidServiceAsync(string vehicle, Guid serviceId, string reason) =>
        ToolErrors.RunAsync(VoidTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, VoidTool);
            var record = await db.ServiceRecords.FirstOrDefaultAsync(s =>
                s.Id == serviceId && s.VehicleId == found.Vehicle.Id && s.VoidedAt == null
            )
                ?? throw new ToolException(
                    "That serviceId is not a current service record of this vehicle. Use one from get_vehicle_history."
                );
            RequireOwnEntry(found, record);
            record.VoidReason = VehicleInput.Required(reason, nameof(reason), 500);
            record.VoidedAt = time.GetUtcNow();
            await db.SaveChangesAsync();
            return Result(new { serviceId = record.Id, voided = true });
        });

    /// <summary>Adds a renewal date.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="kind">What renews.</param>
    /// <param name="dueOn">When.</param>
    /// <param name="note">Short note.</param>
    /// <param name="source">manual or document.</param>
    /// <returns>The renewal id.</returns>
    [
        McpServerTool(Name = RenewalTool),
        Description(
            "Add a renewal date. kind is registration, inspection, insurance, warranty (use its end date) or other; dueOn is yyyy-MM-dd. Do not put policy, plate or VIN numbers in note. Owner or guardian only."
        )
    ]
    public Task<string> AddRenewalAsync(
        string vehicle,
        string kind,
        string dueOn,
        string? note = null,
        string? source = null
    ) => ToolErrors.RunAsync(RenewalTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, RenewalTool, requireManage: true);
            var renewal = new Renewal
            {
                VehicleId = found.Vehicle.Id,
                Kind = VehicleInput.Choice(kind, nameof(kind), Kinds),
                DueOn = VehicleInput.Date(dueOn, nameof(dueOn), Today, past: false),
                Note = VehicleInput.Text(note, nameof(note), 500),
                Source = VehicleInput.Choice(source, nameof(source), Sources, "manual"),
                RecordedByPersonId = found.PersonId,
            };
            var existing = await db.Renewals.FirstOrDefaultAsync(r =>
                r.VehicleId == renewal.VehicleId
                && r.Kind == renewal.Kind
                && r.DueOn == renewal.DueOn
                && r.ClosedAs != "cancelled"
            );
            if (existing is not null)
                return Result(
                    new
                    {
                        renewalId = existing.Id,
                        added = false,
                        status = existing.ClosedAs ?? "open",
                    }
                );
            db.Renewals.Add(renewal);
            await VehicleInput.SaveAsync(db);
            return Result(
                new
                {
                    renewalId = renewal.Id,
                    added = true,
                    status = "open",
                }
            );
        });

    /// <summary>Marks a renewal completed or cancelled.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <param name="renewalId">The renewal.</param>
    /// <param name="outcome">completed or cancelled.</param>
    /// <returns>The closed renewal.</returns>
    [
        McpServerTool(Name = CloseTool),
        Description(
            "Close a renewal (renewalId from get_vehicle_history): outcome completed when it was renewed, or cancelled when the date was entered in error or no longer applies. Then add the next date with add_vehicle_renewal. Owner or guardian only."
        )
    ]
    public Task<string> CloseRenewalAsync(string vehicle, Guid renewalId, string outcome) =>
        ToolErrors.RunAsync(CloseTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, CloseTool, requireManage: true);
            var closedAs = VehicleInput.Choice(outcome, nameof(outcome), Outcomes);
            var renewal = await db.Renewals.FirstOrDefaultAsync(r =>
                r.Id == renewalId && r.VehicleId == found.Vehicle.Id && r.ClosedAt == null
            )
                ?? throw new ToolException(
                    "That renewalId is not an open renewal of this vehicle. Use one from get_vehicle_history whose status is open."
                );
            renewal.ClosedAs = closedAs;
            renewal.ClosedAt = time.GetUtcNow();
            await db.SaveChangesAsync();
            return Result(new { renewalId, status = closedAs });
        });

    private static string Result(object value) => JsonSerializer.Serialize(value, Json);

    private static async Task<DataSubject> PersonAsync(CoreDbContext core, string name)
    {
        var wanted = name?.Trim() ?? "";
        var people = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .ToListAsync();
        var matches = people
            .Where(p => p.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count == 1
            ? matches[0]
            : throw new ArgumentException(
                "No single household person has that name. Give the person's full name as the household records it."
            );
    }

    private static Task<List<OdometerReading>> ActiveReadingsAsync(
        VehiclesDbContext db,
        Guid vehicleId
    ) =>
        db
            .OdometerReadings.Where(r => r.VehicleId == vehicleId && r.SupersededAt == null)
            .ToListAsync();

    private static void CheckSequence(IEnumerable<OdometerReading> others, OdometerReading reading)
    {
        var conflict = others.FirstOrDefault(r =>
            (r.ReadOn < reading.ReadOn && r.Value > reading.Value)
            || (r.ReadOn > reading.ReadOn && r.Value < reading.Value)
        );
        if (conflict is not null)
            throw new ToolException(
                $"The value was not saved: it contradicts the reading of {conflict.Value} on {conflict.ReadOn:yyyy-MM-dd}. Check both; correct the wrong one with correct_vehicle_odometer (readingId {conflict.Id}), or set allowOutOfSequence if the odometer was replaced or rolled over."
            );
    }

    private static void RequireOwnEntry(VehicleAccessResult found, VehicleRecord record)
    {
        if (!found.Manages && record.RecordedByPersonId != found.PersonId)
            throw new UnauthorizedAccessException(
                "A driver can change only entries they recorded. Ask the vehicle's owner to make this change."
            );
    }

    private static decimal? Cost(decimal? cost) =>
        cost is not { } value
        || (value is >= 0 and <= 1_000_000_000 && value == Math.Round(value, 2))
            ? cost
            : throw new ArgumentException(
                "cost must be from 0 to 1000000000 with at most two decimals."
            );

    private static string? Currency(string? currency, decimal? cost)
    {
        if (cost is null)
            return null;
        var code = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();
        return code.Length == 3 && code.All(char.IsAsciiLetterUpper)
            ? code
            : throw new ArgumentException("currency must be a three-letter code such as USD.");
    }

    // A repeated import fills what the earlier entry left blank and never overwrites what it holds.
    private static (List<string> Filled, List<string> Differs) Merge(
        ServiceRecord kept,
        ServiceRecord incoming
    )
    {
        List<string> filled = [];
        List<string> differs = [];
        void Field<T>(string name, T have, T offered, Action<T> set, bool equal)
        {
            if (offered is null)
                return;
            if (have is null)
            {
                set(offered);
                filled.Add(name);
            }
            else if (!equal)
                differs.Add(name);
        }
        Field(
            "odometer",
            kept.Odometer,
            incoming.Odometer,
            v => kept.Odometer = v,
            kept.Odometer == incoming.Odometer
        );
        if (kept.Cost is null && incoming.Cost is not null)
        {
            (kept.Cost, kept.Currency) = (incoming.Cost, incoming.Currency);
            filled.Add("cost");
        }
        else if (
            incoming.Cost is not null
            && (kept.Cost != incoming.Cost || kept.Currency != incoming.Currency)
        )
            differs.Add("cost");
        Field(
            "vendor",
            kept.Vendor,
            incoming.Vendor,
            v => kept.Vendor = v,
            NameKey.Normalize(kept.Vendor) == NameKey.Normalize(incoming.Vendor)
        );
        var hadSchedule = kept.NextDueBasis is not null;
        Field(
            "nextDueOn",
            kept.NextDueOn,
            incoming.NextDueOn,
            v => kept.NextDueOn = v,
            kept.NextDueOn == incoming.NextDueOn
        );
        Field(
            "nextDueOdometer",
            kept.NextDueOdometer,
            incoming.NextDueOdometer,
            v => kept.NextDueOdometer = v,
            kept.NextDueOdometer == incoming.NextDueOdometer
        );
        if (!hadSchedule)
            kept.NextDueBasis = incoming.NextDueBasis;
        return (filled, differs);
    }
}
