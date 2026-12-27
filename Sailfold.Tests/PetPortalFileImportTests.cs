using Sailfold.Core.Tools;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>
/// The command that previews and imports the portal userscript's file: nothing is written before a typed yes, a rerun adds nothing and a
/// file with any problem imports nothing. The file is the synthetic one the userscript's own tests produce. Runs against the scratch database.
/// </summary>
public class PetPortalFileImportTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed record Household(string Biscuit, string Waffle, string File, IDisposable Scope) : IDisposable
    {
        public void Dispose()
        {
            System.IO.File.Delete(File);
            Scope.Dispose();
        }
    }

    private static string Synthetic() =>
        File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "shepherd-portal.synthetic.json")
        );

    private async Task<Household> NewHousehold(Func<string, string>? edit = null)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var scope = DbFixture.As("https://test.example/|test|portal-file-" + tag);
        var (biscuit, waffle) = ("Biscuit-" + tag, "Waffle-" + tag);
        var tools = fx.Get<PetsTools>();
        await tools.AddPet(biscuit, "Dog");
        await tools.AddPet(waffle, "Cat");
        var json = Synthetic()
            .Replace("Synthetic Biscuit", biscuit)
            .Replace("Synthetic Waffle", waffle);
        var file = Path.Combine(Path.GetTempPath(), $"portal-{tag}.json");
        await File.WriteAllTextAsync(file, edit?.Invoke(json) ?? json);
        return new(biscuit, waffle, file, scope);
    }

    private async Task<(int Added, string Output)> Run(string file, string? answer, params string[] skip)
    {
        await using var db = fx.Pets();
        await using var core = fx.Core();
        var output = new StringWriter();
        var added = await PetPortalFileImport.RunAsync(
            db,
            core,
            fx.Get<DocumentStore>(),
            file,
            skip,
            answer is null ? null : new StringReader(answer),
            output
        );
        return (added, output.ToString());
    }

    private async Task<(int Visits, int Weights, int Vaccinations, int Documents)> Held(string pet)
    {
        await using var db = fx.Pets();
        var id = (await PetLookup.MatchPetsAsync(db, pet)).Single().SubjectId;
        return (
            await db.Visits.CountAsync(x => x.PetId == id),
            await db.Measurements.CountAsync(x => x.PetId == id),
            await db.Vaccinations.CountAsync(x => x.PetId == id),
            await db.SourceDocuments.CountAsync(x => x.SubjectId == id)
        );
    }

    [DbFact]
    public async Task Nothing_is_written_until_the_owner_types_yes()
    {
        using var home = await NewHousehold();

        foreach (var answer in new[] { null, "", "y", "no" })
        {
            var (added, output) = await Run(home.File, answer);
            Assert.Equal(0, added);
            Assert.Contains("weight: 2025-01-15, 52.5 [lb_av]", output);
            Assert.Contains("vaccination: 2026-02-03, Rabies, next due 2027-02-03", output);
            Assert.Equal((0, 0, 0, 0), await Held(home.Biscuit));
        }
    }

    [DbFact]
    public async Task A_confirmed_file_imports_once_and_a_rerun_adds_nothing()
    {
        using var home = await NewHousehold();

        var (added, _) = await Run(home.File, "yes");
        Assert.Equal(5, added);
        Assert.Equal((2, 2, 1, 1), await Held(home.Biscuit));

        var (again, output) = await Run(home.File, "yes");
        Assert.Equal(0, again);
        Assert.Contains("0 to add, 5 already held", output);
        Assert.Contains("Nothing new to import.", output);
        Assert.DoesNotContain("Type yes", output);
        Assert.Equal((2, 2, 1, 1), await Held(home.Biscuit));
    }

    [DbFact]
    public async Task A_hand_entered_record_is_shown_as_held_and_not_added()
    {
        using var home = await NewHousehold();
        await fx.Get<PetsTools>().RecordVaccination(home.Biscuit, "rabies", "2026-02-03");

        var (added, output) = await Run(home.File, "yes");

        Assert.Equal(4, added);
        Assert.Contains("4 to add, 1 already held", output);
    }

    [DbFact]
    public async Task A_pet_the_household_does_not_have_stops_the_whole_import_unless_skipped()
    {
        using var home = await NewHousehold(json =>
            json.Replace(
                "\"visits\": [], \"weights\": []",
                "\"visits\": [{\"date\":\"2026-01-01\"}], \"weights\": []"
            ).Replace("Waffle-", "Stranger-")
        );
        var stranger = home.Waffle.Replace("Waffle-", "Stranger-");

        var ex = await Assert.ThrowsAsync<ToolException>(() => Run(home.File, "yes"));
        Assert.Contains(stranger, ex.Message);
        Assert.Contains("--skip", ex.Message);
        Assert.Equal((0, 0, 0, 0), await Held(home.Biscuit));

        var (added, _) = await Run(home.File, "yes", stranger.ToUpperInvariant());
        Assert.Equal(5, added);
    }

    [DbFact]
    public async Task An_invalid_record_for_a_later_pet_imports_nothing()
    {
        using var home = await NewHousehold(json =>
            json.Replace(
                "\"visits\": [], \"weights\": []",
                "\"visits\": [{\"date\":\"soon\"}], \"weights\": []"
            )
        );

        var ex = await Assert.ThrowsAsync<ToolException>(() => Run(home.File, "yes"));

        Assert.Contains("visits[0].date", ex.Message);
        Assert.Contains(home.Waffle, ex.Message);
        Assert.Equal((0, 0, 0, 0), await Held(home.Biscuit));
    }

    [DbFact]
    public async Task A_missing_or_unrecognized_file_is_refused_with_a_next_step()
    {
        using var home = await NewHousehold();
        var cases = new (string Content, string Expected)[]
        {
            ("not json", "not valid JSON"),
            ("""{"pets":[]}""", "not a version 1 Shepherd portal file"),
            (
                """{"source":"shepherd-pet-portal","version":2,"pets":[{}]}""",
                "not a version 1 Shepherd portal file"
            ),
            (
                """{"source":"shepherd-pet-portal","version":1,"pets":[{"name":"A"}]}""",
                "pets[0] needs a name"
            ),
            (
                """
                {"source":"shepherd-pet-portal","version":1,"pets":[
                {"name":"A","visits":[],"weights":[],"vaccinations":[]},
                {"name":"a","visits":[],"weights":[],"vaccinations":[]}]}
                """,
                "more than one pet named"
            ),
        };

        var missing = await Assert.ThrowsAsync<ToolException>(() =>
            Run(home.File + ".missing", "yes")
        );
        Assert.Contains("does not exist", missing.Message);
        foreach (var (content, expected) in cases)
        {
            await File.WriteAllTextAsync(home.File, content);
            var ex = await Assert.ThrowsAsync<ToolException>(() => Run(home.File, "yes"));
            Assert.Contains(expected, ex.Message);
            Assert.Contains("Next step", ex.Message);
        }
    }
}
