using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>
/// A read-only household timeline projected from Health and Pets records at query time. Nothing is copied or stored: each source
/// record stays authoritative and each event points back to it, so a repeated import cannot add a second event for one record.
/// Every query applies the source Lens's own access rule before a row is read: Health follows ADR-0006 (and reads of another
/// person are written to the access log), Pets records are visible to the household.
/// </summary>
[McpServerToolType]
public sealed class TimelineTools(
    IDbContextFactory<HealthDbContext> healthFactory,
    IDbContextFactory<PetsDbContext> petsFactory,
    AccessService access
)
{
    internal const string ListTool = "list_timeline_events";
    private const int DefaultLimit = 50;
    private const int MaximumLimit = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The event types a caller can filter on.</summary>
    private static readonly string[] EventTypes =
    [
        "allergy",
        "appointment",
        "condition",
        "condition-resolved",
        "document",
        "medication",
        "medication-ended",
        "procedure",
        "report",
        "vaccination",
        "visit",
    ];

    /// <summary>Which FHIR resource types appear on the timeline, and as what. Observations are left out as too frequent.</summary>
    private static readonly Dictionary<string, string> HealthTypes = new(StringComparer.Ordinal)
    {
        ["AllergyIntolerance"] = "allergy",
        ["Appointment"] = "appointment",
        ["Condition"] = "condition",
        ["DiagnosticReport"] = "report",
        ["DocumentReference"] = "document",
        ["Encounter"] = "visit",
        ["Immunization"] = "vaccination",
        ["MedicationRequest"] = "medication",
        ["MedicationStatement"] = "medication",
        ["Procedure"] = "procedure",
    };

    private sealed record Navigation(string Tool, Dictionary<string, object> Arguments);

    private sealed record Provenance(
        string Lens,
        string Kind,
        Guid Id,
        string SourceType,
        string? Organization,
        Guid? DocumentId,
        DateTimeOffset? AssertedAt,
        DateTimeOffset? RecordedAt,
        int? Version,
        string Confidence
    );

    private sealed record TimelineEvent(
        string Id,
        string Type,
        string Lens,
        Guid SubjectId,
        string Subject,
        DateOnly OccurredOn,
        string Title,
        string? Status,
        Provenance Provenance,
        Navigation Source
    );

    /// <summary>The validated filters of one query.</summary>
    private sealed record Query(
        DateOnly? From,
        DateOnly? To,
        HashSet<string> Types,
        string? Source,
        int Limit,
        bool OldestFirst
    );

    /// <summary>Lists dated household events from the Health and Pets Lenses that the caller may see.</summary>
    /// <param name="person">Null for everyone visible, or 'me', a person's name, or a pet's name or alias.</param>
    /// <param name="domain">Null for both Lenses, or <c>health</c> or <c>pets</c>.</param>
    /// <param name="eventTypes">Event types to keep, or null for all.</param>
    /// <param name="source">A source type or the name of the providing organization, or null for any.</param>
    /// <param name="from">The first day to include, as yyyy-MM-dd.</param>
    /// <param name="to">The last day to include, as yyyy-MM-dd.</param>
    /// <param name="limit">Maximum events to return, from 1 to 200.</param>
    /// <param name="oldestFirst">True to order oldest first.</param>
    /// <returns>The events, the same-day groups among them, and whether more events matched.</returns>
    [
        McpServerTool(Name = ListTool, ReadOnly = true),
        Description(
            "Use this for 'what happened, when and to whom' questions that span Lenses, such as what happened around an appointment (set from and to). Returns dated events from Health and Pets records the signed-in person may see, newest first, each with its provenance and the tool call that opens the source record. Filters: person (a person's name, 'me', or a pet's name; omit for everyone visible), domain (health or pets), eventTypes (visit, appointment, vaccination, medication, medication-ended, condition, condition-resolved, procedure, report, document, allergy), source (portal, document, user, record, or a provider or clinic name), from and to (yyyy-MM-dd, the day the event happened). Records with no date are not listed, and lab values and measurements are not included. relatedGroups lists events for one subject on one day; that is a coincidence of date and never shows that one caused another. Never guess events that are not returned."
        )
    ]
    public Task<string> List(
        string? person = null,
        string? domain = null,
        string[]? eventTypes = null,
        string? source = null,
        [Description("yyyy-MM-dd")] string? from = null,
        [Description("yyyy-MM-dd")] string? to = null,
        [Description("1 to 200. The default is 50.")] int limit = DefaultLimit,
        bool oldestFirst = false
    ) => ToolErrors.RunAsync(ListTool, async () =>
        {
            var query = Validate(domain, eventTypes, source, from, to, limit, oldestFirst);
            var lens = domain?.Trim().ToLowerInvariant();
            var wanted = string.IsNullOrWhiteSpace(person) ? null : person.Trim();

            await using var pets = await petsFactory.CreateDbContextAsync();
            var petNames = new Dictionary<Guid, string>();
            var people = new List<AccessibleSubject>();
            var caller = await access.GetCallerAsync();
            if (wanted is null)
            {
                petNames = await pets
                    .Pets.AsNoTracking()
                    .Select(p => new { p.SubjectId, p.Subject!.DisplayName })
                    .ToDictionaryAsync(p => p.SubjectId, p => p.DisplayName);
                people = await access.SubjectsAsync(caller);
            }
            else
            {
                var matches = wanted.Equals("me", StringComparison.OrdinalIgnoreCase)
                    ? []
                    : await PetLookup.MatchPetsAsync(pets, wanted);
                petNames = matches.ToDictionary(p => p.SubjectId, p => p.Subject!.DisplayName);
                // A pet's name is not a refused attempt on a person, so only a name that matches no pet goes through
                // ResolveAsync, which logs the refusal.
                if (matches.Count == 0)
                    people = [(await access.ResolveAsync(wanted, ListTool)).Subject];
                else
                    people = (await access.SubjectsAsync(caller))
                        .Where(s => s.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        .ToList();
            }

            var found = new List<TimelineEvent>();
            if (lens is null or "pets" && petNames.Count > 0)
                found.AddRange(await PetEventsAsync(pets, petNames, query));
            if (lens is null or "health")
                foreach (var subject in people)
                    found.AddRange(await HealthEventsAsync(subject, query));

            var ordered = (
                query.OldestFirst
                    ? found.OrderBy(e => e.OccurredOn)
                    : found.OrderByDescending(e => e.OccurredOn)
            )
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            var page = ordered.Take(query.Limit).ToList();

            if (lens is null or "health")
                foreach (var subject in people)
                    await access.LogReadAsync(
                        caller,
                        subject.Id,
                        ListTool,
                        page.Count(e => e.Lens == "health" && e.SubjectId == subject.Id)
                    );

            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = 1,
                    count = page.Count,
                    truncated = ordered.Count > page.Count,
                    events = page,
                    relatedGroups = page.GroupBy(e => (e.SubjectId, e.OccurredOn))
                        .Where(g => g.Count() > 1)
                        .Select(g => new
                        {
                            rule = "same-subject-same-day",
                            explanation = "These events are recorded for the same subject on the same day. That alone does not show that one caused another.",
                            subjectId = g.Key.SubjectId,
                            date = g.Key.OccurredOn,
                            eventIds = g.Select(e => e.Id),
                        }),
                },
                Json
            );
        });

    private static Query Validate(
        string? domain,
        string[]? eventTypes,
        string? source,
        string? from,
        string? to,
        int limit,
        bool oldestFirst
    )
    {
        if (limit is < 1 or > MaximumLimit)
            throw new ToolException(
                $"The timeline limit {limit} is outside 1 to {MaximumLimit}. Choose a value in that range and retry."
            );
        if (domain is not null && domain.Trim().ToLowerInvariant() is not ("health" or "pets"))
            throw new ToolException(
                $"The timeline has no domain '{domain}'. Use 'health' or 'pets', or omit domain for both."
            );
        var types = (eventTypes ?? [])
            .Select(t => t.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);
        if (types.FirstOrDefault(t => !EventTypes.Contains(t)) is { } unknown)
            throw new ToolException(
                $"The timeline has no event type '{unknown}'. Use any of: {string.Join(", ", EventTypes)}."
            );
        var first = Date(from, nameof(from));
        var last = Date(to, nameof(to));
        if (first > last)
            throw new ToolException(
                $"The timeline range starts on {from} and ends earlier on {to}. Swap from and to and retry."
            );
        return new Query(
            first,
            last,
            types,
            string.IsNullOrWhiteSpace(source) ? null : source.Trim().ToLowerInvariant(),
            limit,
            oldestFirst
        );
    }

    private static DateOnly? Date(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? null
        : DateOnly.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date
        )
            ? date
        : throw new ToolException(
            $"The timeline '{name}' value '{value}' is not a date. Use yyyy-MM-dd."
        );

    private static bool Wants(Query query, string type) =>
        query.Types.Count == 0 || query.Types.Contains(type);

    private async Task<List<TimelineEvent>> HealthEventsAsync(
        AccessibleSubject subject,
        Query query
    )
    {
        var resourceTypes = HealthTypes
            .Where(t => Wants(query, t.Value))
            .Select(t => t.Key)
            .ToArray();
        var events = new List<TimelineEvent>();
        if (resourceTypes.Length == 0)
            return events;

        await using var db = await healthFactory.CreateDbContextAsync();
        var providers = await db.Providers.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);
        var records = db
            .Resources.AsNoTracking()
            .VisibleTo(subject)
            .Where(r =>
                r.IsCurrent && resourceTypes.Contains(r.ResourceType) && r.EffectiveAt != null
            );
        if (query.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            records = records.Where(r => r.EffectiveAt >= start);
        }
        if (query.To is { } to && to < DateOnly.MaxValue)
        {
            var end = new DateTimeOffset(
                to.AddDays(1).ToDateTime(TimeOnly.MinValue),
                TimeSpan.Zero
            );
            records = records.Where(r => r.EffectiveAt < end);
        }
        if (query.Source is { } source)
        {
            var named = providers
                .Where(p => p.Value.Equals(source, StringComparison.OrdinalIgnoreCase))
                .Select(p => (Guid?)p.Key)
                .ToArray();
            records = records.Where(r => r.SourceType == source || named.Contains(r.ProviderId));
        }
        records = query.OldestFirst
            ? records.OrderBy(r => r.EffectiveAt).ThenBy(r => r.Id)
            : records.OrderByDescending(r => r.EffectiveAt).ThenBy(r => r.Id);

        // Streamed rather than limited in SQL, because withdrawn records and things that did not happen are only recognizable
        // from the resource itself.
        await foreach (var r in records.AsAsyncEnumerable())
        {
            using var resource = JsonDocument.Parse(r.Resource);
            if (
                FhirFields.IsRetracted(resource.RootElement)
                || FhirFields.DidNotHappen(r.ResourceType, resource.RootElement)
            )
                continue;
            var type = HealthTypes[r.ResourceType];
            events.Add(
                new TimelineEvent(
                    $"health:{type}:{r.Id}",
                    type,
                    "health",
                    subject.Id,
                    subject.Name,
                    DateOnly.FromDateTime(r.EffectiveAt!.Value.UtcDateTime),
                    r.Display ?? r.ResourceType,
                    // A fact the person stopped says so; otherwise the record's own FHIR status, such as booked or on-hold.
                    r.ClaimStatus == "stopped"
                        ? r.ClaimStatus
                        : FhirFields.Status(resource.RootElement) ?? r.ClaimStatus,
                    new Provenance(
                        "health",
                        r.ResourceType,
                        r.Id,
                        r.SourceType,
                        r.ProviderId is { } p ? providers.GetValueOrDefault(p) : null,
                        r.SourceDocumentId,
                        r.AssertedAt,
                        r.IngestedAt,
                        r.Version,
                        r.SourceKind == "self_reported" ? "self-reported" : "source-record"
                    ),
                    new Navigation("get_health_record", new() { ["id"] = r.Id })
                )
            );
            // One more than the limit, so the caller learns that the list was cut.
            if (events.Count > query.Limit)
                break;
        }
        return events;
    }

    private static async Task<List<TimelineEvent>> PetEventsAsync(
        PetsDbContext db,
        Dictionary<Guid, string> pets,
        Query query
    )
    {
        var ids = pets.Keys.ToArray();
        var events = new List<TimelineEvent>();

        TimelineEvent Event(
            string type,
            string kind,
            Guid id,
            Guid petId,
            DateOnly on,
            string title,
            Guid? documentId,
            string? organization = null,
            string? status = null
        ) =>
            new(
                $"pets:{type}:{id}",
                type,
                "pets",
                petId,
                pets[petId],
                on,
                title,
                status,
                new Provenance(
                    "pets",
                    kind,
                    id,
                    documentId is null ? "record" : "document",
                    organization,
                    documentId,
                    null,
                    null,
                    null,
                    "source-record"
                ),
                new Navigation("get_pet_record", new() { ["petId"] = petId })
            );

        // Only visits name a clinic, so a clinic-name filter matches no other pet record.
        bool Matches(TimelineEvent e) =>
            query.Source is null
            || e.Provenance.SourceType == query.Source
            || string.Equals(
                e.Provenance.Organization,
                query.Source,
                StringComparison.OrdinalIgnoreCase
            );

        bool InRange(DateOnly on) =>
            (query.From is null || on >= query.From) && (query.To is null || on <= query.To);

        void Add(TimelineEvent e)
        {
            if (Wants(query, e.Type) && InRange(e.OccurredOn) && Matches(e))
                events.Add(e);
        }

        // A household's pet history is small, so the filters that SQL does not express are applied here.
        foreach (
            var v in await db.Visits.AsNoTracking().Where(x => ids.Contains(x.PetId)).ToListAsync()
        )
            Add(
                Event(
                    "visit",
                    "visit",
                    v.Id,
                    v.PetId,
                    v.Date,
                    v.Reason ?? "Vet visit",
                    v.SourceDocumentId,
                    v.Clinic
                )
            );
        foreach (
            var v in await db
                .Vaccinations.AsNoTracking()
                .Where(x => ids.Contains(x.PetId))
                .ToListAsync()
        )
            Add(
                Event(
                    "vaccination",
                    "vaccination",
                    v.Id,
                    v.PetId,
                    v.AdministeredOn,
                    v.Vaccine,
                    v.SourceDocumentId
                )
            );
        foreach (
            var m in await db
                .Medications.AsNoTracking()
                .Where(x => ids.Contains(x.PetId))
                .ToListAsync()
        )
        {
            if (m.StartedOn is { } started)
                Add(
                    Event(
                        "medication",
                        "medication",
                        m.Id,
                        m.PetId,
                        started,
                        m.Name,
                        m.SourceDocumentId
                    )
                );
            if (m.EndedOn is { } ended)
                Add(
                    Event(
                        "medication-ended",
                        "medication",
                        m.Id,
                        m.PetId,
                        ended,
                        m.Name,
                        m.SourceDocumentId
                    )
                );
        }
        foreach (
            var c in await db
                .Conditions.AsNoTracking()
                .Where(x => ids.Contains(x.PetId))
                .ToListAsync()
        )
        {
            if (c.OnsetOn is { } onset)
                Add(
                    Event(
                        "condition",
                        "condition",
                        c.Id,
                        c.PetId,
                        onset,
                        c.Name,
                        c.SourceDocumentId,
                        status: c.Status
                    )
                );
            if (c.ResolvedOn is { } resolved)
                Add(
                    Event(
                        "condition-resolved",
                        "condition",
                        c.Id,
                        c.PetId,
                        resolved,
                        c.Name,
                        c.SourceDocumentId,
                        status: c.Status
                    )
                );
        }
        return events;
    }
}
