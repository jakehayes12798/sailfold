using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Models;
using Sailfold.Data;
using Sailfold.Core.Tools;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>
/// The owner-portal import validates what it is given, never duplicates what the household already recorded,
/// and keeps the snapshot as a private source document. Fixtures are synthetic. Runs against the scratch database.
/// </summary>
public class PetPortalImportTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private async Task<(PetsTools Tools, string Pet, IDisposable Scope)> NewPet()
    {
        var tools = fx.Get<PetsTools>();
        var scope = DbFixture.As("https://test.example/|test|portal-" + Tag());
        var name = "Portal-" + Tag();
        await tools.AddPet(name, "Dog");
        return (tools, name, scope);
    }

    private static string Snapshot(
        string clinic = "Synthetic Clinic",
        string date = "2026-02-03"
    ) => $$"""
        {"visits":[{"date":"{{date}}","clinic":"{{clinic}}","reason":"Exam","summary":"Healthy."}],
         "weights":[{"date":"{{date}}","value":55,"unit":"lbs"}],
         "vaccinations":[{"vaccine":"Rabies","date":"{{date}}","nextDueOn":"2027-02-03"}]}
        """;

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [DbFact]
    public async Task A_snapshot_imports_once_and_a_repeat_adds_nothing()
    {
        var (tools, pet, scope) = await NewPet();
        using var _ = scope;

        var json = Snapshot(Tag());
        var first = Parse(await tools.ImportPetPortalRecords(pet, json));
        Assert.Equal(1, first.GetProperty("imported").GetProperty("visits").GetInt32());
        Assert.Equal(1, first.GetProperty("imported").GetProperty("weights").GetInt32());
        Assert.Equal(1, first.GetProperty("imported").GetProperty("vaccinations").GetInt32());
        Assert.False(first.GetProperty("alreadyImported").GetBoolean());

        var again = Parse(await tools.ImportPetPortalRecords(pet, json));
        Assert.True(again.GetProperty("alreadyImported").GetBoolean());
        Assert.Equal(0, again.GetProperty("imported").GetProperty("visits").GetInt32());
        Assert.Equal(1, again.GetProperty("skippedAsDuplicates").GetProperty("weights").GetInt32());
        Assert.Equal(
            first.GetProperty("sourceDocumentId").GetGuid(),
            again.GetProperty("sourceDocumentId").GetGuid()
        );
    }

    [DbFact]
    public async Task The_same_snapshot_can_be_imported_for_two_pets()
    {
        var (tools, first, scope) = await NewPet();
        using var _ = scope;
        var second = "Portal-" + Tag();
        await tools.AddPet(second, "Cat");
        var json = Snapshot(Tag());

        await tools.ImportPetPortalRecords(first, json);
        var result = Parse(await tools.ImportPetPortalRecords(second, json));

        Assert.Equal(1, result.GetProperty("imported").GetProperty("visits").GetInt32());
        Assert.Equal(1, result.GetProperty("imported").GetProperty("vaccinations").GetInt32());
    }

    [DbFact]
    public async Task Hand_entered_records_with_different_casing_units_and_blank_fields_are_not_duplicated()
    {
        var (tools, pet, scope) = await NewPet();
        using var _ = scope;
        await tools.RecordMeasurement(pet, "Weight", 24.9m, "2026-02-03", unit: "kg");
        await tools.RecordVaccination(pet, "rabies", "2026-02-03");
        await tools.RecordVisit(pet, "2026-02-03", reason: "exam");

        var result = Parse(await tools.ImportPetPortalRecords(pet, Snapshot(Tag())));

        Assert.Equal(0, result.GetProperty("imported").GetProperty("weights").GetInt32());
        Assert.Equal(0, result.GetProperty("imported").GetProperty("vaccinations").GetInt32());
        Assert.Equal(0, result.GetProperty("imported").GetProperty("visits").GetInt32());
    }

    [DbFact]
    public async Task A_different_weight_on_the_same_day_is_still_imported()
    {
        var (tools, pet, scope) = await NewPet();
        using var _ = scope;
        await tools.RecordMeasurement(pet, "weight", 30m, "2026-02-03", unit: "kg");

        var result = Parse(await tools.ImportPetPortalRecords(pet, Snapshot(Tag())));

        Assert.Equal(1, result.GetProperty("imported").GetProperty("weights").GetInt32());
    }

    [DbFact]
    public async Task Imported_records_link_to_the_retained_source_document()
    {
        var (tools, pet, scope) = await NewPet();
        using var _ = scope;
        var result = Parse(await tools.ImportPetPortalRecords(pet, Snapshot(Tag())));
        var documentId = result.GetProperty("sourceDocumentId").GetGuid();

        await using var db = fx.Pets();
        var doc = await db.SourceDocuments.SingleAsync(d => d.Id == documentId);
        Assert.Equal("application/json", doc.ContentType);
        Assert.True(File.Exists(Path.Combine(fx.DocumentRoot, doc.StoragePath)));
        Assert.Equal(1, await db.Visits.CountAsync(v => v.SourceDocumentId == documentId));
        Assert.Equal(1, await db.Vaccinations.CountAsync(v => v.SourceDocumentId == documentId));
    }

    [DbFact]
    public async Task Invalid_snapshots_are_refused_with_a_next_step()
    {
        var (tools, pet, scope) = await NewPet();
        using var _ = scope;
        var cases = new (string Json, string Expected)[]
        {
            ("""{"visits":[{"date":"02/03/2026"}]}""", "yyyy-MM-dd"),
            (
                """{"weights":[{"date":"2026-02-03","value":55,"unit":"stone"}]}""",
                "not a supported weight unit"
            ),
            ("""{"weights":[{"date":"2026-02-03","value":-1,"unit":"kg"}]}""", "greater than 0"),
            ("""{"vaccinations":[{"date":"2026-02-03"}]}""", "vaccine is required"),
            (
                """{"visits":[],"weights":[],"vaccinations":[]}""",
                "no visits, weights, or vaccinations"
            ),
            ("not json", "could not be parsed"),
        };

        foreach (var (json, expected) in cases)
        {
            var ex = await Assert.ThrowsAsync<McpException>(() =>
                tools.ImportPetPortalRecords(pet, json)
            );
            Assert.Contains(expected, ex.Message);
        }
    }

    /// <summary>A portal vaccination that differs from the saved next due date is not imported and is listed as differing.</summary>
    [DbFact]
    public async Task A_vaccination_with_a_different_next_due_date_is_skipped_and_reported()
    {
        var (tools, pet, scope) = await NewPet();
        using var _ = scope;
        await tools.RecordVaccination(pet, "rabies", "2026-02-03", nextDueOn: "2029-02-03");

        var result = Parse(await tools.ImportPetPortalRecords(pet, Snapshot(Tag())));

        Assert.Equal(0, result.GetProperty("imported").GetProperty("vaccinations").GetInt32());
        var differs = Assert.Single(result.GetProperty("differsFromSaved").EnumerateArray());
        Assert.Contains("2029-02-03", differs.GetString());
    }

    /// <summary>When recording claims fails the imported records stay, and importing again records the claims without duplicates.</summary>
    [DbFact]
    public async Task A_failed_claim_keeps_the_records_and_a_repeat_import_records_the_claims()
    {
        var (_, name, scope) = await NewPet();
        using var __ = scope;
        var json = Snapshot(Tag());
        Pet pet;
        await using (var db = fx.Pets())
        await using (var core = fx.Core())
        {
            var id = (await core.DataSubjects.SingleAsync(s => s.DisplayName == name)).Id;
            pet = await db.Pets.SingleAsync(p => p.SubjectId == id);
        }
        var failing = new DbContextOptionsBuilder<CoreDbContext>(
            fx.Get<DbContextOptions<CoreDbContext>>()
        )
            .AddInterceptors(new FailClaims())
            .Options;

        await using (var db = fx.Pets())
        await using (var core = new CoreDbContext(failing))
        {
            var error = await Assert.ThrowsAsync<ToolException>(() =>
                PetPortalImporter.ImportAsync(db, core, fx.Get<DocumentStore>(), pet, json)
            );
            Assert.Contains("Import the same records again", error.Message);
        }
        await using (var db = fx.Pets())
        {
            Assert.Equal(1, await db.Visits.CountAsync(v => v.PetId == pet.SubjectId));
            await using var core = fx.Core();
            await PetPortalImporter.ImportAsync(db, core, fx.Get<DocumentStore>(), pet, json);
        }

        await using var verify = fx.Core();
        Assert.Equal(
            3,
            await verify.FactClaims.CountAsync(c =>
                c.SubjectId == pet.SubjectId && c.SourceKind == "portal"
            )
        );
    }

    /// <summary>A runtime failure while recording claims is named by a log reference, not its own message.</summary>
    [DbFact]
    public async Task A_runtime_claim_failure_is_reported_without_its_message()
    {
        var (_, name, scope) = await NewPet();
        using var __ = scope;
        await using var db = fx.Pets();
        Pet pet;
        await using (var core = fx.Core())
        {
            var id = (await core.DataSubjects.SingleAsync(s => s.DisplayName == name)).Id;
            pet = await db.Pets.SingleAsync(p => p.SubjectId == id);
        }
        var failing = new DbContextOptionsBuilder<CoreDbContext>(fx.Get<DbContextOptions<CoreDbContext>>())
            .AddInterceptors(new FailClaimsFromRuntime())
            .Options;
        await using var broken = new CoreDbContext(failing);

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            PetPortalImporter.ImportAsync(db, broken, fx.Get<DocumentStore>(), pet, Snapshot(Tag()))
        );

        Assert.Contains("under reference", error.Message);
        Assert.Contains("Import the same records again", error.Message);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), error.Message);
    }

    private sealed class FailClaimsFromRuntime : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            // The runtime throws this, so its message is not one written for a caller.
            if (eventData.Context!.ChangeTracker.Entries<FactClaim>().Any())
                _ = File.ReadAllBytes(Path.GetTempPath());
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FailClaims : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        ) =>
            eventData.Context!.ChangeTracker.Entries<FactClaim>().Any()
                ? throw new InvalidOperationException("Synthetic save failure.")
                : ValueTask.FromResult(result);
    }
}
