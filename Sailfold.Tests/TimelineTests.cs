using System.Globalization;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>The cross-Lens timeline: ordering, filters, provenance, duplicates and, above all, who sees which person's events.</summary>
public class TimelineTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private TimelineTools Timeline =>
        new(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<PetsDbContext>>(),
            fx.Get<AccessService>()
        );

    private sealed record Scenario(
        (Guid Id, string Login, string Name) Owner,
        (Guid Id, string Login, string Name) Other,
        string Tag,
        string Pet,
        string Clinic,
        Provider Provider,
        DateOnly Day
    )
    {
        public string From => Iso(Day.AddDays(-30));
        public string To => Iso(Day.AddDays(30));
    }

    private static string Iso(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static readonly int FirstMonth = Random.Shared.Next(600);
    private static int scenarios;

    /// <summary>
    /// Pets are visible to the whole household and every test shares one, so each scenario takes a month three months after the
    /// last one. The random start keeps a reused scratch database from lining up with an earlier run.
    /// </summary>
    private static DateOnly NextDay() =>
        new DateOnly(1950, 1, 15).AddMonths(
            (FirstMonth + 3 * Interlocked.Increment(ref scenarios)) % 600
        );

    [Fact]
    public void Scenario_date_windows_never_overlap()
    {
        var days = Enumerable.Range(0, 100).Select(_ => NextDay()).Order().ToArray();

        // Each test queries 30 days either side of its day, so two days need more than 60 between them.
        Assert.All(
            days.Zip(days.Skip(1)),
            pair =>
                Assert.True(
                    pair.Second.DayNumber - pair.First.DayNumber > 60,
                    $"The test days {pair.First} and {pair.Second} are close enough to see each other's records."
                )
        );
    }

    /// <summary>
    /// One owner with an ordinary and a sensitive health record, a withdrawn one, and a household pet. The dates fall in a
    /// past month that no other scenario's records fall near, so they do not land in the queried range.
    /// </summary>
    private async Task<Scenario> Arrange()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        var day = NextDay();
        var s = new Scenario(
            fx.NewPerson("Owner"),
            fx.NewPerson("Other"),
            tag,
            "Cat-" + tag,
            "Synthetic Vet " + tag,
            fx.NewHealthProvider("Synthetic Clinic"),
            day
        );
        var sensitive = fx.NewHealthProvider("Synthetic Private Clinic");
        sensitive.DefaultSensitivity = Sensitivity.Sensitive;
        await using (var db = fx.Health())
        {
            db.Providers.AddRange(s.Provider, sensitive);
            await db.SaveChangesAsync();
        }

        await Import(
            s,
            s.Provider,
            "ordinary",
            new
            {
                resourceType = "Appointment",
                id = "appt-" + tag,
                status = "booked",
                serviceType = new[] { new { text = "Synthetic follow-up" } },
                start = Iso(day) + "T15:00:00Z",
            },
            new
            {
                resourceType = "Condition",
                id = "wrong-" + tag,
                verificationStatus = new { coding = new[] { new { code = "entered-in-error" } } },
                code = new { text = "Withdrawn entry " + tag },
                onsetDateTime = Iso(day),
            }
        );
        await Import(
            s,
            sensitive,
            "private",
            new
            {
                resourceType = "Encounter",
                id = "enc-" + tag,
                status = "finished",
                type = new[] { new { text = "Private visit " + tag } },
                period = new { start = Iso(day.AddDays(-2)) },
            }
        );

        using (DbFixture.As(s.Owner.Login))
        {
            var pets = fx.Get<PetsTools>();
            await pets.AddPet(s.Pet, "Cat");
            await pets.RecordVisit(
                s.Pet,
                Iso(day),
                clinic: s.Clinic,
                reason: "Synthetic check-up " + tag
            );
            await pets.RecordMedication(
                s.Pet,
                "Synthetic medicine " + tag,
                startedOn: Iso(day.AddDays(1))
            );
        }
        return s;
    }

    private async Task Import(
        Scenario s,
        Provider provider,
        string label,
        params object[] resources
    )
    {
        var file = $"timeline-{label}-{s.Tag}.json";
        File.WriteAllText(
            Path.Combine(fx.DocumentRoot, "Pending", file),
            JsonSerializer.Serialize(
                new
                {
                    resourceType = "Bundle",
                    type = "collection",
                    entry = resources.Select(resource => new { resource }),
                }
            )
        );
        await fx.Get<HealthImporter>()
            .ImportAsync(fx.HouseholdId, s.Owner.Id, provider, "standard", file, null);
    }

    private static List<JsonElement> Events(string json) =>
        [.. JsonDocument.Parse(json).RootElement.GetProperty("events").EnumerateArray()];

    private static string Title(JsonElement e) => e.GetProperty("title").GetString()!;

    [DbFact]
    public async Task Events_from_both_lenses_are_chronological_with_provenance_and_explained_groups()
    {
        var s = await Arrange();
        using var _ = DbFixture.As(s.Owner.Login);

        var json = await Timeline.List(from: s.From, to: s.To);
        var events = Events(json);

        Assert.Equal(
            ["medication", "appointment", "visit", "visit"],
            events
                .OrderByDescending(
                    e => e.GetProperty("occurredOn").GetString(),
                    StringComparer.Ordinal
                )
                .Select(e => e.GetProperty("type").GetString())
        );
        Assert.Equal(
            events.Select(e => e.GetProperty("occurredOn").GetString()),
            events.Select(e => e.GetProperty("occurredOn").GetString()).OrderDescending()
        );
        Assert.DoesNotContain("Withdrawn entry", json);
        var appointment = events.Single(e => e.GetProperty("type").GetString() == "appointment");
        var provenance = appointment.GetProperty("provenance");
        Assert.Equal(s.Provider.Name, provenance.GetProperty("organization").GetString());
        Assert.Equal("document", provenance.GetProperty("sourceType").GetString());
        Assert.NotEqual(JsonValueKind.Null, provenance.GetProperty("recordedAt").ValueKind);
        Assert.Equal(
            "get_health_record",
            appointment.GetProperty("source").GetProperty("tool").GetString()
        );
        var record = appointment.GetProperty("source").GetProperty("arguments").GetProperty("id");
        Assert.Contains(
            "Synthetic follow-up",
            await fx.Get<HealthTools>().GetHealthRecord(record.GetString()!)
        );

        // The appointment and the pet visit share a date but not a subject, so nothing groups them.
        Assert.Empty(
            JsonDocument.Parse(json).RootElement.GetProperty("relatedGroups").EnumerateArray()
        );
        await fx.Get<PetsTools>().RecordVaccination(s.Pet, "Synthetic vaccine", Iso(s.Day));
        using var grouped = JsonDocument.Parse(await Timeline.List(s.Pet, from: s.From, to: s.To));
        var group = Assert.Single(
            grouped.RootElement.GetProperty("relatedGroups").EnumerateArray()
        );
        Assert.Equal(2, group.GetProperty("eventIds").GetArrayLength());
        Assert.Contains("does not show", group.GetProperty("explanation").GetString());
    }

    [DbFact]
    public async Task Filters_select_person_domain_type_source_dates_and_order()
    {
        var s = await Arrange();
        using var _ = DbFixture.As(s.Owner.Login);
        async Task<List<JsonElement>> List(
            string? person = null,
            string? domain = null,
            string[]? types = null,
            string? source = null,
            string? from = null,
            string? to = null,
            int limit = 50,
            bool oldest = false
        ) =>
            Events(
                await Timeline.List(
                    person,
                    domain,
                    types,
                    source,
                    from ?? s.From,
                    to ?? s.To,
                    limit,
                    oldest
                )
            );

        Assert.All(await List("me"), e =>
            Assert.Equal("health", e.GetProperty("lens").GetString())
        );
        Assert.All(await List(s.Pet), e => Assert.Equal("pets", e.GetProperty("lens").GetString()));
        Assert.Equal(2, (await List(domain: "pets")).Count);
        Assert.Equal(2, (await List(types: ["visit"])).Count);
        Assert.Single(await List(source: s.Clinic.ToUpperInvariant()));
        Assert.Single(await List(source: s.Provider.Name));
        Assert.Equal(2, (await List(source: "record")).Count);
        Assert.Equal(2, (await List(from: Iso(s.Day), to: Iso(s.Day))).Count);
        var first = Assert.Single(await List(limit: 1, oldest: true));
        Assert.Contains("Private visit", Title(first));
        using var cut = JsonDocument.Parse(await Timeline.List(from: s.From, to: s.To, limit: 1));
        Assert.True(cut.RootElement.GetProperty("truncated").GetBoolean());
    }

    [DbFact]
    public async Task Another_persons_health_events_need_a_share_and_sensitive_ones_stay_hidden()
    {
        var s = await Arrange();
        using var _ = DbFixture.As(s.Other.Login);

        var unshared = await Timeline.List(from: s.From, to: s.To);
        Assert.DoesNotContain("Synthetic follow-up", unshared);
        Assert.DoesNotContain("Private visit", unshared);
        Assert.Contains("Synthetic check-up", unshared);
        foreach (var name in new[] { s.Owner.Name, s.Owner.Name[..^1] })
        {
            var refused = await Assert.ThrowsAsync<McpException>(() => Timeline.List(name));
            Assert.Contains("do not have access", refused.Message);
        }

        await using var core = fx.Core();
        var grant = new AccessGrant
        {
            HouseholdId = fx.HouseholdId,
            SubjectId = s.Owner.Id,
            GranteeId = s.Other.Id,
            Domain = "health",
            CreatedBy = s.Owner.Id,
        };
        core.AccessGrants.Add(grant);
        await core.SaveChangesAsync();
        var shared = await Timeline.List(s.Owner.Name, from: s.From, to: s.To);
        Assert.Contains("Synthetic follow-up", shared);
        Assert.DoesNotContain("Private visit", shared);

        grant.RevokedAt = DateTimeOffset.UtcNow;
        await core.SaveChangesAsync();
        Assert.DoesNotContain("Synthetic follow-up", await Timeline.List(from: s.From, to: s.To));

        var log = await core
            .AccessLog.AsNoTracking()
            .Where(e => e.SubjectId == s.Owner.Id && e.Tool == TimelineTools.ListTool)
            .ToListAsync();
        Assert.Equal(2, log.Count(e => e.Outcome == "denied"));
        Assert.Contains(log, e => e.Outcome == "allowed" && e.Count == 1);
    }

    [DbFact]
    public async Task Records_of_things_that_did_not_happen_are_left_out_and_status_is_the_records_own()
    {
        var s = await Arrange();
        var on = Iso(s.Day);
        object Text(string label) => new { text = $"{label} {s.Tag}" };
        object Appointment(string label, string status) =>
            new
            {
                resourceType = "Appointment",
                id = $"{label}-{s.Tag}",
                status,
                serviceType = new[] { Text(label) },
                start = on + "T09:00:00Z",
            };
        object Immunization(string label, string status) =>
            new
            {
                resourceType = "Immunization",
                id = $"{label}-{s.Tag}",
                status,
                vaccineCode = Text(label),
                occurrenceDateTime = on,
            };
        await Import(
            s,
            s.Provider,
            "not-happened",
            Appointment("Dropped-cancelled", "cancelled"),
            Appointment("Dropped-noshow", "noshow"),
            Immunization("Dropped-immunization", "not-done"),
            Immunization("Kept-immunization", "completed"),
            new
            {
                resourceType = "Procedure",
                id = "proc-" + s.Tag,
                status = "not-done",
                code = Text("Dropped-procedure"),
                performedDateTime = on,
            },
            new
            {
                resourceType = "MedicationStatement",
                id = "statement-" + s.Tag,
                status = "not-taken",
                medicationCodeableConcept = Text("Dropped-statement"),
                effectiveDateTime = on,
            },
            new
            {
                resourceType = "MedicationRequest",
                id = "request-" + s.Tag,
                status = "cancelled",
                medicationCodeableConcept = Text("Dropped-request"),
                authoredOn = on,
            },
            new
            {
                resourceType = "MedicationRequest",
                id = "prohibit-" + s.Tag,
                status = "active",
                doNotPerform = true,
                medicationCodeableConcept = Text("Dropped-prohibition"),
                authoredOn = on,
            },
            new
            {
                resourceType = "Encounter",
                id = "cancelled-enc-" + s.Tag,
                status = "cancelled",
                type = new[] { Text("Dropped-encounter") },
                period = new { start = on },
            },
            new
            {
                resourceType = "DiagnosticReport",
                id = "report-" + s.Tag,
                status = "cancelled",
                code = Text("Dropped-report"),
                effectiveDateTime = on,
            }
        );

        using var _ = DbFixture.As(s.Owner.Login);
        var json = await Timeline.List("me", from: s.From, to: s.To);

        Assert.DoesNotContain("Dropped-", json);
        var events = Events(json);
        string? Status(string title) =>
            events.Single(e => Title(e).Contains(title)).GetProperty("status").GetString();
        Assert.Equal("completed", Status("Kept-immunization"));
        Assert.Equal("booked", Status("Synthetic follow-up"));
    }

    [DbFact]
    public async Task Importing_the_same_record_again_adds_no_second_event()
    {
        var s = await Arrange();
        using var _ = DbFixture.As(s.Owner.Login);
        var before = Events(await Timeline.List("me", from: s.From, to: s.To));

        await Import(
            s,
            s.Provider,
            "again",
            new
            {
                resourceType = "Appointment",
                id = "appt-" + s.Tag,
                status = "booked",
                serviceType = new[] { new { text = "Synthetic follow-up" } },
                start = Iso(s.Day) + "T15:00:00Z",
            }
        );

        var after = Events(await Timeline.List("me", from: s.From, to: s.To));
        Assert.Equal(
            before.Select(e => e.GetProperty("id").GetString()),
            after.Select(e => e.GetProperty("id").GetString())
        );
    }

    [Theory]
    [InlineData(0, null, null, null, null, "limit 0")]
    [InlineData(201, null, null, null, null, "limit 201")]
    [InlineData(5, "finance", null, null, null, "no domain 'finance'")]
    [InlineData(5, null, "party", null, null, "no event type 'party'")]
    [InlineData(5, null, null, "tomorrow", null, "'from' value 'tomorrow'")]
    [InlineData(5, null, null, "2001-02-02", "2001-02-01", "Swap from and to")]
    public async Task Bad_filters_are_refused_with_the_cause(
        int limit,
        string? domain,
        string? type,
        string? from,
        string? to,
        string expected
    )
    {
        var tool = new TimelineTools(null!, null!, null!);

        var error = await Assert.ThrowsAsync<McpException>(() =>
            tool.List(
                domain: domain,
                eventTypes: type is null ? null : [type],
                from: from,
                to: to,
                limit: limit
            )
        );

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void Read_accounts_may_call_the_timeline() =>
        Assert.True(GatewayPolicy.Allows("read", TimelineTools.ListTool));
}
