using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Pets.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Pets.Services;

/// <summary>The visits, weights and vaccinations copied from a pet owner's portal session.</summary>
public sealed class PetPortalSnapshot
{
    /// <summary>Pet subject that owns this retained portal snapshot.</summary>
    public Guid? SubjectId { get; set; }

    /// <summary>Visits visible in the portal.</summary>
    public List<PetPortalVisit> Visits { get; set; } = [];

    /// <summary>Weight readings visible in the portal.</summary>
    public List<PetPortalWeight> Weights { get; set; } = [];

    /// <summary>Vaccination history visible in the portal.</summary>
    public List<PetPortalVaccination> Vaccinations { get; set; } = [];
}

/// <summary>One visit as shown in the portal.</summary>
public sealed class PetPortalVisit
{
    /// <summary>Visit date, <c>yyyy-MM-dd</c>.</summary>
    public string Date { get; set; } = "";

    /// <summary>Clinic name as shown, if any.</summary>
    public string? Clinic { get; set; }

    /// <summary>Reason for the visit as shown, if any.</summary>
    public string? Reason { get; set; }

    /// <summary>Visit summary or line items as shown, if any.</summary>
    public string? Summary { get; set; }
}

/// <summary>One weight reading as shown in the portal.</summary>
public sealed class PetPortalWeight
{
    /// <summary>Reading date, <c>yyyy-MM-dd</c>.</summary>
    public string Date { get; set; } = "";

    /// <summary>The weight value in <see cref="Unit">Unit</see>.</summary>
    public decimal Value { get; set; }

    /// <summary>The unit as shown: kg, g, lb or oz.</summary>
    public string Unit { get; set; } = "";
}

/// <summary>One vaccination as shown in the portal.</summary>
public sealed class PetPortalVaccination
{
    /// <summary>Vaccine name as shown.</summary>
    public string Vaccine { get; set; } = "";

    /// <summary>Date given, <c>yyyy-MM-dd</c>.</summary>
    public string Date { get; set; } = "";

    /// <summary>Next due date, <c>yyyy-MM-dd</c>, if shown.</summary>
    public string? NextDueOn { get; set; }

    /// <summary>Manufacturer, if shown.</summary>
    public string? Manufacturer { get; set; }

    /// <summary>Lot number, if shown.</summary>
    public string? LotNumber { get; set; }
}

/// <summary>Validates the user-visible portal snapshot and stores its claims without replacing household records.</summary>
public static class PetPortalImporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private sealed record ParsedVisit(
        DateOnly Date,
        string? Clinic,
        string? Reason,
        string? Summary,
        PetPortalVisit Source,
        string Key
    );

    private sealed record ParsedWeight(
        DateOnly Date,
        decimal Value,
        string Unit,
        PetPortalWeight Source,
        string Key
    );

    private sealed record ParsedVaccination(
        DateOnly Date,
        DateOnly? NextDueOn,
        string Vaccine,
        string? Manufacturer,
        string? LotNumber,
        PetPortalVaccination Source,
        string Key
    );

    /// <summary>Validates a portal snapshot, retains it as a source document and adds the records that are not already held.</summary>
    /// <param name="db">The pets database context.</param>
    /// <param name="documents">The private document store that keeps the snapshot.</param>
    /// <param name="household">The household that owns the pet.</param>
    /// <param name="pet">The pet the records belong to.</param>
    /// <param name="recordsJson">The snapshot as JSON.</param>
    /// <returns>Counts of imported and skipped records and the source document id.</returns>
    /// <exception cref="ArgumentException">The JSON is empty, too large, malformed or holds an invalid value.</exception>
    public static async Task<object> ImportAsync(
        PetsDbContext db,
        CoreDbContext core,
        DocumentStore documents,
        Sailfold.Data.Household household,
        Pet pet,
        string recordsJson
    )
    {
        var (visits, weights, vaccinations) = ParseSnapshot(recordsJson);
        var normalized = new PetPortalSnapshot
        {
            SubjectId = pet.SubjectId,
            Visits = visits.Select(x => x.Source).ToList(),
            Weights = weights.Select(x => x.Source).ToList(),
            Vaccinations = vaccinations.Select(x => x.Source).ToList(),
        };
        var normalizedJson = JsonSerializer.Serialize(normalized, JsonOptions);
        var content = System.Text.Encoding.UTF8.GetBytes(normalizedJson);
        var (document, alreadyImported) = await documents.ImportJsonAsync(
            household.Id,
            pet.SubjectId,
            "shepherd-pet-portal-import.json",
            content,
            "Visible Shepherd Pet Portal history; imported locally."
        );

        var plan = await PlanAsync(db, pet.SubjectId, visits, weights, vaccinations);

        foreach (var item in plan.Visits)
        {
            var visit = new Visit
            {
                Id = StableId(document.Sha256, pet.SubjectId, "visit", item.Key),
                PetId = pet.SubjectId,
                Date = item.Date,
                Clinic = item.Clinic,
                Reason = item.Reason,
                Summary = item.Summary,
                SourceDocumentId = document.Id,
            };
            db.Visits.Add(visit);
            await PetFactClaims.AssertAsync(
                core,
                household.Id,
                pet.SubjectId,
                visit.Id,
                visit,
                document.Id,
                "portal"
            );
            PetAudit.Add(db, "create", "visit", visit.Id, visit.PetId, new { }, visit);
        }

        foreach (var item in plan.Weights)
        {
            var measurement = new Measurement
            {
                Id = StableId(document.Sha256, pet.SubjectId, "weight", item.Key),
                PetId = pet.SubjectId,
                Kind = "weight",
                Value = item.Value,
                Unit = item.Unit,
                ObservedOn = item.Date,
                SourceDocumentId = document.Id,
            };
            db.Measurements.Add(measurement);
            await PetFactClaims.AssertAsync(
                core,
                household.Id,
                pet.SubjectId,
                measurement.Id,
                measurement,
                document.Id,
                "portal"
            );
            PetAudit.Add(
                db,
                "create",
                "measurement",
                measurement.Id,
                measurement.PetId,
                new { },
                measurement
            );
        }

        foreach (var item in plan.Vaccinations)
        {
            var vaccination = new Vaccination
            {
                Id = StableId(document.Sha256, pet.SubjectId, "vaccination", item.Key),
                PetId = pet.SubjectId,
                Vaccine = item.Vaccine,
                AdministeredOn = item.Date,
                NextDueOn = item.NextDueOn,
                Manufacturer = item.Manufacturer,
                LotNumber = item.LotNumber,
                SourceDocumentId = document.Id,
            };
            db.Vaccinations.Add(vaccination);
            await PetFactClaims.AssertAsync(
                core,
                household.Id,
                pet.SubjectId,
                vaccination.Id,
                vaccination,
                document.Id,
                "portal"
            );
            PetAudit.Add(
                db,
                "create",
                "vaccination",
                vaccination.Id,
                vaccination.PetId,
                new { },
                vaccination
            );
        }

        await db.SaveChangesAsync();
        return new
        {
            sourceDocumentId = document.Id,
            alreadyImported,
            imported = new
            {
                visits = plan.Visits.Count,
                weights = plan.Weights.Count,
                vaccinations = plan.Vaccinations.Count,
            },
            skippedAsDuplicates = new
            {
                visits = visits.Count - plan.Visits.Count,
                weights = weights.Count - plan.Weights.Count,
                vaccinations = vaccinations.Count - plan.Vaccinations.Count,
            },
            pet = pet.Subject?.DisplayName,
        };
    }

    /// <summary>Validates a snapshot and lists which of its records an import would add, without writing anything.</summary>
    /// <param name="db">The pets database context.</param>
    /// <param name="pet">The pet the records belong to.</param>
    /// <param name="recordsJson">The snapshot as JSON.</param>
    /// <returns>One line per record that would be added, and how many are already held.</returns>
    /// <exception cref="ArgumentException">The JSON is empty, too large, malformed or holds an invalid value.</exception>
    internal static async Task<(IReadOnlyList<string> New, int AlreadyHeld)> PreviewAsync(
        PetsDbContext db,
        Pet pet,
        string recordsJson
    )
    {
        var (visits, weights, vaccinations) = ParseSnapshot(recordsJson);
        var plan = await PlanAsync(db, pet.SubjectId, visits, weights, vaccinations);
        var lines = new List<string>();
        lines.AddRange(
            plan.Visits.Select(x =>
                Line("visit", x.Source.Date, x.Clinic, x.Reason, x.Summary)
            )
        );
        lines.AddRange(
            plan.Weights.Select(x =>
                Line("weight", x.Source.Date, x.Value.ToString(CultureInfo.InvariantCulture) + " " + x.Unit)
            )
        );
        lines.AddRange(
            plan.Vaccinations.Select(x =>
                Line(
                    "vaccination",
                    x.Source.Date,
                    x.Vaccine,
                    x.Source.NextDueOn is { } due ? "next due " + due : null,
                    x.Manufacturer,
                    x.LotNumber is { } lot ? "lot " + lot : null
                )
            )
        );
        return (lines, visits.Count + weights.Count + vaccinations.Count - lines.Count);
    }

    private static string Line(string kind, params string?[] parts) =>
        $"{kind}: " + string.Join(", ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static (
        List<ParsedVisit> Visits,
        List<ParsedWeight> Weights,
        List<ParsedVaccination> Vaccinations
    ) ParseSnapshot(string recordsJson)
    {
        if (string.IsNullOrWhiteSpace(recordsJson))
            throw new ArgumentException(
                "Provide the visible portal records as JSON.",
                nameof(recordsJson)
            );
        if (recordsJson.Length > 1_000_000)
            throw new ArgumentException(
                "Portal import JSON exceeds 1,000,000 characters; include only this pet's visible visits, weights, and vaccinations.",
                nameof(recordsJson)
            );

        PetPortalSnapshot snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<PetPortalSnapshot>(recordsJson, JsonOptions)
                ?? throw new JsonException("The JSON value was null.");
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(
                $"Portal import JSON could not be parsed at {ex.Path ?? "the document root"} (line {ex.LineNumber}, byte {ex.BytePositionInLine}): {ex.Message} Correct the JSON and retry.",
                nameof(recordsJson),
                ex
            );
        }

        if (snapshot.Visits.Count + snapshot.Weights.Count + snapshot.Vaccinations.Count == 0)
            throw new ArgumentException(
                "Portal import JSON contains no visits, weights, or vaccinations. Include at least one record visible in the owner's portal.",
                nameof(recordsJson)
            );
        if (
            snapshot.Visits.Count > 500
            || snapshot.Weights.Count > 500
            || snapshot.Vaccinations.Count > 500
        )
            throw new ArgumentException(
                "A portal import is limited to 500 visits, 500 weights, and 500 vaccinations per pet. Split larger histories into smaller imports.",
                nameof(recordsJson)
            );

        var visits = snapshot.Visits.Select((x, i) => ValidateVisit(x, i)).ToList();
        var weights = snapshot.Weights.Select((x, i) => ValidateWeight(x, i)).ToList();
        var vaccinations = snapshot
            .Vaccinations.Select((x, i) => ValidateVaccination(x, i))
            .ToList();
        return (visits, weights, vaccinations);
    }

    // Shared by the preview and the import, so the preview shows exactly what an import would add.
    private static async Task<(
        List<ParsedVisit> Visits,
        List<ParsedWeight> Weights,
        List<ParsedVaccination> Vaccinations
    )> PlanAsync(
        PetsDbContext db,
        Guid petId,
        List<ParsedVisit> visits,
        List<ParsedWeight> weights,
        List<ParsedVaccination> vaccinations
    )
    {
        var existingVisits = (
            await db.Visits.AsNoTracking().Where(x => x.PetId == petId).ToListAsync()
        )
            .Select(x => (x.Date, x.Clinic, x.Reason))
            .ToList();
        // Kind is stored as typed ("Weight" from record_measurement, "weight" here), so match it case-insensitively.
        var existingWeights = (
            await db
                .Measurements.AsNoTracking()
                .Where(x => x.PetId == petId && x.Kind.ToLower() == "weight")
                .ToListAsync()
        )
            .Select(x => (x.ObservedOn, x.Value, x.Unit))
            .ToList();
        var existingVaccinations = (
            await db.Vaccinations.AsNoTracking().Where(x => x.PetId == petId).ToListAsync()
        )
            .Select(x => (x.Vaccine, x.AdministeredOn))
            .ToList();

        var newVisits = new List<ParsedVisit>();
        foreach (var item in visits)
        {
            if (
                existingVisits.Any(x =>
                    x.Date == item.Date
                    && PetRecordMatching.Compatible(x.Clinic, item.Clinic)
                    && PetRecordMatching.Compatible(x.Reason, item.Reason)
                )
            )
                continue;
            newVisits.Add(item);
            existingVisits.Add((item.Date, item.Clinic, item.Reason));
        }

        var newWeights = new List<ParsedWeight>();
        foreach (var item in weights)
        {
            if (
                existingWeights.Any(x =>
                    x.ObservedOn == item.Date
                    && PetRecordMatching.SameWeight(x.Value, x.Unit, item.Value, item.Unit)
                )
            )
                continue;
            newWeights.Add(item);
            existingWeights.Add((item.Date, item.Value, item.Unit));
        }

        var newVaccinations = new List<ParsedVaccination>();
        foreach (var item in vaccinations)
        {
            if (
                existingVaccinations.Any(x =>
                    PetRecordMatching.Same(x.Vaccine, item.Vaccine) && x.AdministeredOn == item.Date
                )
            )
                continue;
            newVaccinations.Add(item);
            existingVaccinations.Add((item.Vaccine, item.Date));
        }

        return (newVisits, newWeights, newVaccinations);
    }

    private static ParsedVisit ValidateVisit(PetPortalVisit value, int index)
    {
        var date = ParseDate(value.Date, $"visits[{index}].date");
        var clinic = Text(value.Clinic, 200, $"visits[{index}].clinic");
        var reason = Text(value.Reason, 200, $"visits[{index}].reason");
        var summary = Text(value.Summary, 4000, $"visits[{index}].summary");
        var source = new PetPortalVisit
        {
            Date = date.ToString("yyyy-MM-dd"),
            Clinic = clinic,
            Reason = reason,
            Summary = summary,
        };
        return new(date, clinic, reason, summary, source, JsonSerializer.Serialize(source));
    }

    private static ParsedWeight ValidateWeight(PetPortalWeight value, int index)
    {
        var date = ParseDate(value.Date, $"weights[{index}].date");
        if (value.Value <= 0 || value.Value > 1000)
            throw new ArgumentException(
                $"weights[{index}].value must be greater than 0 and no more than 1000; received {value.Value.ToString(CultureInfo.InvariantCulture)}."
            );
        var unit = PetRecordMatching.NormalizeWeightUnit(value.Unit)
            ?? throw new ArgumentException(
                $"weights[{index}].unit '{value.Unit}' is not a supported weight unit. Use kg, g, lb, or oz as shown in the portal."
            );
        var source = new PetPortalWeight
        {
            Date = date.ToString("yyyy-MM-dd"),
            Value = value.Value,
            Unit = unit,
        };
        return new(date, value.Value, unit, source, JsonSerializer.Serialize(source));
    }

    private static ParsedVaccination ValidateVaccination(PetPortalVaccination value, int index)
    {
        var date = ParseDate(value.Date, $"vaccinations[{index}].date");
        var vaccine = Text(value.Vaccine, 200, $"vaccinations[{index}].vaccine")
            ?? throw new ArgumentException(
                $"vaccinations[{index}].vaccine is required; enter the vaccine name shown in the portal."
            );
        DateOnly? nextDue = string.IsNullOrWhiteSpace(value.NextDueOn)
            ? null
            : ParseDate(value.NextDueOn, $"vaccinations[{index}].nextDueOn");
        var manufacturer = Text(value.Manufacturer, 200, $"vaccinations[{index}].manufacturer");
        var lot = Text(value.LotNumber, 200, $"vaccinations[{index}].lotNumber");
        var source = new PetPortalVaccination
        {
            Vaccine = vaccine,
            Date = date.ToString("yyyy-MM-dd"),
            NextDueOn = nextDue?.ToString("yyyy-MM-dd"),
            Manufacturer = manufacturer,
            LotNumber = lot,
        };
        return new(
            date,
            nextDue,
            vaccine,
            manufacturer,
            lot,
            source,
            JsonSerializer.Serialize(source)
        );
    }

    private static DateOnly ParseDate(string? value, string field) =>
        DateOnly.TryParseExact(
            value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date
        )
            ? date
            : throw new ArgumentException(
                $"{field} value '{value}' is not a valid yyyy-MM-dd date. Copy the date shown in the portal using that format."
            );

    private static string? Text(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var normalized = value.Trim();
        if (normalized.Length > maxLength)
            throw new ArgumentException(
                $"{field} contains {normalized.Length} characters; the supported maximum is {maxLength}. Shorten it to the visible label or summary shown in the portal."
            );
        return normalized;
    }

    // The pet is part of the id: the same snapshot can legitimately be imported for two pets, and a shared id would collide.
    private static Guid StableId(string hash, Guid petId, string kind, string key)
    {
        var bytes = SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{hash}|{petId:N}|{kind}|{key}")
        );
        return new Guid(bytes.AsSpan(0, 16));
    }
}
