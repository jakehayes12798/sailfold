using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Pets.Models;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>PostgreSQL integration coverage for the Pets Lens persistence behaviors in issue #15.</summary>
public class PetsPostgresIntegrationTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private PetsTools Tools => fx.Get<PetsTools>();

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    [DbFact]
    public async Task Pet_names_and_aliases_are_unique_case_insensitively_across_the_household()
    {
        var name = Unique("Pet");
        var alias = Unique("Alias");
        await Tools.AddPet(name, "Cat", aliases: [alias]);

        await Assert.ThrowsAsync<McpException>(() => Tools.AddPet(name.ToUpperInvariant(), "Dog"));
        await Assert.ThrowsAsync<McpException>(() =>
            Tools.AddPet(Unique("Other"), "Dog", aliases: [alias.ToUpperInvariant()])
        );
        await Assert.ThrowsAsync<McpException>(() => Tools.AddPet(alias, "Dog"));
        await Assert.ThrowsAsync<McpException>(() =>
            Tools.AddPet(Unique("Other"), "Dog", aliases: [name.ToUpperInvariant()])
        );
    }

    [DbFact]
    public async Task List_pets_hides_inactive_pets_unless_requested()
    {
        var active = Unique("Active");
        var inactive = Unique("Inactive");
        await Tools.AddPet(active, "Cat");
        await Tools.AddPet(inactive, "Dog");
        await Tools.UpdatePet(inactive, status: "Deceased");

        using var defaultList = JsonDocument.Parse(await Tools.ListPets());
        var defaultNames = defaultList
            .RootElement.EnumerateArray()
            .Select(p => p.GetProperty("name").GetString())
            .ToArray();
        Assert.Contains(active, defaultNames);
        Assert.DoesNotContain(inactive, defaultNames);

        using var allPets = JsonDocument.Parse(await Tools.ListPets(includeInactive: true));
        var allNames = allPets
            .RootElement.EnumerateArray()
            .Select(p => p.GetProperty("name").GetString())
            .ToArray();
        Assert.Contains(active, allNames);
        Assert.Contains(inactive, allNames);
    }

    /// <summary>Checks stable list IDs, a rename, isolated care records, and an unknown ID.</summary>
    [DbFact]
    public async Task Pet_record_by_id_keeps_selected_pet_after_rename()
    {
        var cat = Unique("DetailCat");
        var dog = Unique("DetailDog");
        await Tools.AddPet(cat, "Cat");
        await Tools.AddPet(dog, "Dog");
        using var list = JsonDocument.Parse(await Tools.ListPets());
        var ids = list
            .RootElement.EnumerateArray()
            .Where(p =>
                p.GetProperty("name").GetString() is string name && (name == cat || name == dog)
            )
            .ToDictionary(
                p => p.GetProperty("name").GetString()!,
                p => p.GetProperty("id").GetGuid()
            );

        await using (var db = fx.Pets())
        {
            var subject = await db.DataSubjects.SingleAsync(p => p.Id == ids[cat]);
            subject.DisplayName = Unique("RenamedCat");
            db.Measurements.AddRange(
                new Measurement
                {
                    PetId = ids[cat],
                    Kind = "weight",
                    Value = 3m,
                },
                new Measurement
                {
                    PetId = ids[dog],
                    Kind = "weight",
                    Value = 12m,
                }
            );
            await db.SaveChangesAsync();
        }

        using var catRecord = JsonDocument.Parse(await Tools.GetPetRecord(petId: ids[cat]));
        using var dogRecord = JsonDocument.Parse(await Tools.GetPetRecord(petId: ids[dog]));
        Assert.Equal(
            ids[cat],
            catRecord.RootElement.GetProperty("profile").GetProperty("id").GetGuid()
        );
        Assert.StartsWith(
            "RenamedCat",
            catRecord.RootElement.GetProperty("profile").GetProperty("name").GetString()
        );
        Assert.Equal(
            ids[dog],
            dogRecord.RootElement.GetProperty("profile").GetProperty("id").GetGuid()
        );
        Assert.Equal(
            3m,
            catRecord
                .RootElement.GetProperty("latestMeasurements")[0]
                .GetProperty("Value")
                .GetDecimal()
        );
        Assert.Equal(
            12m,
            dogRecord
                .RootElement.GetProperty("latestMeasurements")[0]
                .GetProperty("Value")
                .GetDecimal()
        );
        var unknown = await Assert.ThrowsAsync<McpException>(() =>
            Tools.GetPetRecord(petId: Guid.NewGuid())
        );
        Assert.Contains("not found in this household. Use list_pets", unknown.Message);

        await using var otherScope = fx.Pets();
        await otherScope.Database.OpenConnectionAsync();
        await otherScope.Database.ExecuteSqlAsync(
            $"SELECT set_config('guardianeye.household_id', {Guid.NewGuid().ToString()}, false)"
        );
        var hidden = await Assert.ThrowsAsync<ToolException>(() =>
            PetLookup.FindPetByIdAsync(otherScope, ids[cat])
        );
        Assert.Contains("not found in this household. Use list_pets", hidden.Message);
    }

    /// <summary>Checks that the default reply leaves out lab values and empty fields but keeps correction ids.</summary>
    [DbFact]
    public async Task Pet_record_is_compact_unless_the_full_record_is_requested()
    {
        var name = Unique("CompactPet");
        await Tools.AddPet(name, "Cat");
        var summary = new string('a', PetRecordReply.MaxSummaryChars) + " synthetic end of visit text";
        static Guid Id(string json) =>
            JsonDocument.Parse(json).RootElement.GetProperty("Id").GetGuid();
        var visitId = Id(await Tools.RecordVisit(name, "2026-02-10", summary: summary));
        var weightId = Id(
            await Tools.RecordMeasurement(
                name,
                "Weight",
                4.25m,
                "2026-02-10",
                unit: "kg",
                visitId: visitId.ToString()
            )
        );
        var labId = Id(
            await Tools.RecordMeasurement(name, "Creatinine", 1.375m, "2026-02-10", unit: "mg/dL")
        );

        var compactText = await Tools.GetPetRecord(name);
        using var compact = JsonDocument.Parse(compactText);
        var root = compact.RootElement;

        Assert.DoesNotContain("1.375", compactText);
        Assert.DoesNotContain("synthetic end of visit text", compactText);
        Assert.DoesNotContain("null", compactText);
        Assert.DoesNotContain("\"PetId\"", compactText);
        Assert.Equal("Creatinine", root.GetProperty("labTestsOnRecord")[0].GetString());
        Assert.Contains("full=true", root.GetProperty("moreAvailable").GetString());
        Assert.Contains("get_measurement_history", root.GetProperty("moreAvailable").GetString());
        Assert.False(root.GetProperty("profile").TryGetProperty("aliases", out _));
        Assert.Equal(0, root.GetProperty("medications").GetArrayLength());
        var visit = root.GetProperty("visits")[0];
        Assert.Equal(visitId, visit.GetProperty("Id").GetGuid());
        Assert.EndsWith("…", visit.GetProperty("Summary").GetString());
        var weight = Assert.Single(root.GetProperty("latestMeasurements").EnumerateArray());
        Assert.Equal(weightId, weight.GetProperty("Id").GetGuid());
        Assert.Equal(4.25m, weight.GetProperty("Value").GetDecimal());

        using var full = JsonDocument.Parse(await Tools.GetPetRecord(name, full: true));
        var everything = full.RootElement;
        Assert.Equal(summary, everything.GetProperty("visits")[0].GetProperty("Summary").GetString());
        Assert.Equal(
            JsonValueKind.Null,
            everything.GetProperty("visits")[0].GetProperty("Clinic").ValueKind
        );
        var lab = everything
            .GetProperty("latestMeasurements")
            .EnumerateArray()
            .Single(m => m.GetProperty("Kind").GetString() == "Creatinine");
        Assert.Equal(labId, lab.GetProperty("Id").GetGuid());
        Assert.Equal(1.375m, lab.GetProperty("Value").GetDecimal());
        Assert.False(everything.TryGetProperty("moreAvailable", out _));
    }

    /// <summary>Rejects ambiguous and empty selectors before loading any household data.</summary>
    [Fact]
    public async Task Pet_record_requires_one_non_empty_selector()
    {
        var tools = new PetsTools(null!, null!, null!, null!, null!);
        foreach (
            var (name, id) in new (string?, Guid?)[]
            {
                (null, null),
                (" ", null),
                ("Fixture name", Guid.NewGuid()),
                (null, Guid.Empty),
            }
        )
        {
            var error = await Assert.ThrowsAsync<McpException>(() => tools.GetPetRecord(name, id));
            Assert.Contains("requires exactly one pet name or a non-empty petId", error.Message);
            Assert.Contains("Use list_pets", error.Message);
        }
    }

    [DbFact]
    public async Task Deleting_a_pet_cascades_to_its_medical_records()
    {
        var subject = new DataSubject
        {
            HouseholdId = fx.HouseholdId,
            Kind = DataSubjectKind.Pet,
            DisplayName = Unique("CascadePet"),
        };

        await using (var db = fx.Pets())
        {
            db.DataSubjects.Add(subject);
            db.Pets.Add(new Pet { SubjectId = subject.Id, Species = "Cat" });
            db.Visits.Add(new Visit { PetId = subject.Id, Date = new DateOnly(2026, 1, 2) });
            db.Vaccinations.Add(
                new Vaccination
                {
                    PetId = subject.Id,
                    Vaccine = "Test vaccine",
                    AdministeredOn = new DateOnly(2026, 1, 2),
                }
            );
            db.Medications.Add(new Medication { PetId = subject.Id, Name = "Test medication" });
            db.Conditions.Add(new Condition { PetId = subject.Id, Name = "Test condition" });
            db.Measurements.Add(
                new Measurement
                {
                    PetId = subject.Id,
                    Kind = "weight",
                    Value = 4.2m,
                    ObservedOn = new DateOnly(2026, 1, 2),
                }
            );
            await db.SaveChangesAsync();
        }

        // ExecuteDelete bypasses EF's client-side cascade behavior, so this verifies the PostgreSQL FK rules.
        await using (var db = fx.Pets())
            Assert.Equal(
                1,
                await db.Pets.Where(p => p.SubjectId == subject.Id).ExecuteDeleteAsync()
            );

        await using (var db = fx.Pets())
        {
            Assert.Empty(await db.Visits.Where(x => x.PetId == subject.Id).ToListAsync());
            Assert.Empty(await db.Vaccinations.Where(x => x.PetId == subject.Id).ToListAsync());
            Assert.Empty(await db.Medications.Where(x => x.PetId == subject.Id).ToListAsync());
            Assert.Empty(await db.Conditions.Where(x => x.PetId == subject.Id).ToListAsync());
            Assert.Empty(await db.Measurements.Where(x => x.PetId == subject.Id).ToListAsync());
        }
    }

    [DbFact]
    public async Task Importing_the_same_document_twice_reuses_the_existing_database_record()
    {
        var content = $"duplicate-document-{Guid.NewGuid():N}";
        var firstName = $"{Unique("first")}.txt";
        var secondName = $"{Unique("second")}.txt";
        var pending = Path.Combine(fx.DocumentRoot, "Pending");
        await File.WriteAllTextAsync(Path.Combine(pending, firstName), content);
        await File.WriteAllTextAsync(Path.Combine(pending, secondName), content);

        var store = fx.Get<DocumentStore>();
        var first = await store.ImportAsync(fx.HouseholdId, null, "pets", firstName, null);
        var second = await store.ImportAsync(fx.HouseholdId, null, "pets", secondName, null);

        Assert.False(first.AlreadyImported);
        Assert.True(second.AlreadyImported);
        Assert.Equal(first.Document.Id, second.Document.Id);
        await using var db = fx.Pets();
        Assert.Equal(
            1,
            await db.SourceDocuments.CountAsync(d =>
                d.HouseholdId == fx.HouseholdId && d.Sha256 == first.Document.Sha256
            )
        );
    }
}
