using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Pets.Models;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.Vehicles.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Changed messages that need no database: each names the cause and the next step.</summary>
public sealed class ChangedMessageTextTests
{
    /// <summary>The file check names the report file it was told to write and what else to check.</summary>
    [Fact]
    public void File_check_failure_names_the_configured_report_file()
    {
        var path = Path.Combine("synthetic-folder", "synthetic-report.json");
        var worker = new FileCheckWorker(null!, null!, path, null!, TimeProvider.System, null!);

        var help = (string)
            typeof(FileCheckWorker)
                .GetProperty("FailureHelp", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(worker)!;

        Assert.Contains($"can write '{path}'", help);
        Assert.Contains("Check the database connection", help);
    }

    /// <summary>Each refused Pending-folder import names the file, the cause and what to do.</summary>
    /// <param name="fileName">The synthetic file asked for.</param>
    /// <param name="length">Its size in bytes, or -1 for a file that is not there.</param>
    /// <param name="cause">What the message says went wrong.</param>
    /// <param name="next">What the message says to do.</param>
    /// <returns>A task that completes with the test.</returns>
    [Theory]
    [InlineData("synthetic-missing.pdf", -1, "No file named 'synthetic-missing.pdf' is in the Pending folder", "Put it there, check the spelling and retry")]
    [InlineData("synthetic.exe", 1, "Unsupported file type '.exe'", "Convert the file to one of:")]
    [InlineData("synthetic-large.pdf", 50 * 1024 * 1024 + 1, "'synthetic-large.pdf' is larger than 50 MB", "Split or compress it")]
    public async Task Document_import_refusals_name_the_file_and_the_next_step(
        string fileName,
        int length,
        string cause,
        string next
    )
    {
        using var folder = new Scratch();
        if (length >= 0)
        {
            using var file = File.Create(Path.Combine(folder.Pending, fileName));
            file.SetLength(length);
        }

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new DocumentStore(null!, folder.Root).ImportAsync(null, "pets", fileName, null)
        );

        Assert.Contains(cause, error.Message);
        Assert.Contains(next, error.Message);
    }

    /// <summary>A link in the Pending folder is refused with what to do instead.</summary>
    /// <returns>A task that completes with the test.</returns>
    [Fact]
    public async Task A_linked_pending_file_is_refused_with_the_next_step()
    {
        using var folder = new Scratch();
        var target = Path.Combine(folder.Root, "synthetic-target.pdf");
        await File.WriteAllBytesAsync(target, [1]);
        try
        {
            File.CreateSymbolicLink(Path.Combine(folder.Pending, "synthetic-link.pdf"), target);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return; // Windows refuses links without Developer Mode; CI runs this on Linux.
        }

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            new DocumentStore(null!, folder.Root).ImportAsync(null, "pets", "synthetic-link.pdf", null)
        );

        Assert.Contains("'synthetic-link.pdf' is a symbolic link or reparse point", error.Message);
        Assert.Contains("Copy the file itself into the Pending folder and retry", error.Message);
    }

    /// <summary>A throwaway document root with a Pending folder.</summary>
    private sealed class Scratch : IDisposable
    {
        /// <summary>The document root, a new folder under the system temporary folder.</summary>
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "sailfold-msg-" + Guid.NewGuid().ToString("N"));

        /// <summary>The Pending folder under <see cref="Root">Root</see>.</summary>
        public string Pending => Path.Combine(Root, "Pending");

        /// <summary>Creates the root and its Pending folder.</summary>
        public Scratch() => Directory.CreateDirectory(Pending);

        /// <summary>Deletes the root and everything in it.</summary>
        public void Dispose() => Directory.Delete(Root, true);
    }
}

/// <summary>Changed messages reached through the database: each names the cause and the next step.</summary>
public sealed class ChangedMessageDatabaseTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private PetsTools Pets => fx.Get<PetsTools>();
    private HealthTools Health => fx.Get<HealthTools>();

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private static async Task<string> RefusalAsync(Func<Task> call) =>
        (await Assert.ThrowsAsync<McpException>(call)).Message;

    private static void AssertSays(string message, params string[] parts) =>
        Assert.All(parts, part => Assert.Contains(part, message));

    /// <summary>Each invalid claim argument says what is allowed and what to pass.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Fact_claim_refusals_say_what_to_pass()
    {
        await using var db = fx.Core();
        async Task Refused(string lens, string key, string source, string kind, string type, params string[] parts)
        {
            var error = await Assert.ThrowsAsync<ArgumentException>(() =>
                FactClaims.AssertAsync(db, Guid.NewGuid(), lens, key, "{}", kind, source, claimType: type)
            );
            AssertSays(error.Message, parts);
        }

        await Refused("", "k", "s", "user", "fact", "Lens must contain 1 to 50 characters.", "Pass the name of the lens");
        await Refused("health", "", "s", "user", "fact", "Fact key must contain 1 to 500", "Pass a shorter or non-blank key");
        await Refused("health", "k", "", "user", "fact", "Claim source must contain 1 to 500", "Pass a shorter or non-blank source name");
        await Refused("health", "k", "s", "rumor", "fact", "Source kind 'rumor' must be", "Pass one of those three");
        await Refused("health", "k", "s", "user", "guess", "Claim type 'guess' must be", "Pass one of those three");
    }

    /// <summary>Renaming to a taken or blank name says why and what to give instead.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Household_name_refusals_say_what_to_give()
    {
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        await using var core = fx.Core();
        var people = new HouseholdPeople(core);

        var taken = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            people.RenamePersonAsync(first.Name, second.Name)
        );
        AssertSays(taken.Message, $"'{second.Name}' is already another person", "Choose a different name");
        var blank = await Assert.ThrowsAsync<ArgumentException>(() => people.RenamePersonAsync(first.Name, " "));
        AssertSays(blank.Message, "name is blank", "Give a name of at least one character and retry");
        var relinked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            people.LinkAccountAsync(first.Login, second.Name)
        );
        AssertSays(relinked.Message, "already linked to a different person", "--remove-member first");
    }

    /// <summary>Pet edits refused for an unknown id, a blank date or an unknown kind say what to do.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Pet_edit_refusals_say_what_to_do()
    {
        var name = Unique("Pet");
        await Pets.AddPet(name, "Cat");
        using var list = JsonDocument.Parse(await Pets.ListPets());
        var petId = list
            .RootElement.EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == name)
            .GetProperty("id")
            .GetGuid();
        var day = new DateOnly(2026, 1, 2);
        var visit = new Visit { PetId = petId, Date = day };
        var shot = new Vaccination { PetId = petId, Vaccine = "Synthetic", AdministeredOn = day };
        var weight = new Measurement { PetId = petId, Kind = "weight", Value = 1, ObservedOn = day };
        await using (var db = fx.Pets())
        {
            db.AddRange(visit, shot, weight);
            await db.SaveChangesAsync();
        }
        var missing = Guid.NewGuid();

        AssertSays(
            await RefusalAsync(() => Pets.UpdateVisit(missing.ToString())),
            $"No visit with id {missing}",
            "Read the pet's records again"
        );
        AssertSays(
            await RefusalAsync(() => Pets.UpdateVisit(visit.Id.ToString(), date: "")),
            "visit date is blank",
            "Give it as yyyy-MM-dd"
        );
        AssertSays(
            await RefusalAsync(() => Pets.UpdateVaccination(shot.Id.ToString(), administeredOn: "")),
            "vaccination date is blank",
            "Give it as yyyy-MM-dd"
        );
        AssertSays(
            await RefusalAsync(() => Pets.UpdateMeasurement(weight.Id.ToString(), observedOn: "")),
            "measurement date is blank",
            "Give it as yyyy-MM-dd"
        );
        AssertSays(
            await RefusalAsync(() => Pets.DeleteRecord("toy", missing.ToString())),
            "kind 'toy' must be visit",
            "Retry with one of those"
        );
        AssertSays(
            await RefusalAsync(() => Pets.UpdateVisit("not-an-id")),
            "'not-an-id' is not a valid id",
            "Use an id returned by a Pets tool"
        );
    }

    /// <summary>Refused pet details name the bad value and what to give instead.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Pet_detail_refusals_say_what_to_give()
    {
        var name = Unique("Pet");
        var alias = Unique("Alias");
        await Pets.AddPet(name, "Cat");

        AssertSays(
            await RefusalAsync(() => Pets.UpdatePet(name, status: "Asleep")),
            "status 'Asleep' must be",
            "Retry with one of those three"
        );
        AssertSays(
            await RefusalAsync(() => Pets.UpdatePet(name, birthDate: "someday")),
            "'someday' is not a valid yyyy-MM-dd date",
            "written like 2026-01-31"
        );
        AssertSays(
            await RefusalAsync(() => Pets.AddPet(name, "Dog")),
            $"'{name}' is already the name or alias of",
            "Choose a different name or alias"
        );
        AssertSays(
            await RefusalAsync(() => Pets.AddPet(Unique("Other"), "Dog", aliases: [alias, alias])),
            $"'{alias.ToLowerInvariant()}' was given twice",
            "Give each name only once"
        );
    }

    /// <summary>A name two stored pets share is reported with how to tell them apart.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task A_shared_pet_name_says_how_to_tell_the_pets_apart()
    {
        var shared = Unique("Twin");
        await using (var core = fx.Core())
        await using (var db = fx.Pets())
        {
            // The tools refuse an alias that is another pet's name, so the rows are stored directly.
            var named = new DataSubject { Kind = DataSubjectKind.Pet, DisplayName = shared };
            var other = new DataSubject { Kind = DataSubjectKind.Pet, DisplayName = Unique("Other") };
            core.DataSubjects.AddRange(named, other);
            db.Pets.Add(new Pet { SubjectId = named.Id, Species = "Cat" });
            db.Pets.Add(new Pet { SubjectId = other.Id, Species = "Cat", Aliases = [new PetAlias { Alias = shared }] });
            await core.SaveChangesAsync();
            await db.SaveChangesAsync();
        }
        await using var pets = fx.Pets();

        var error = await Assert.ThrowsAsync<ToolException>(() => PetLookup.FindPetAsync(pets, shared));

        AssertSays(error.Message, $"More than one pet is named '{shared}'", "Use list_pets to find them");
    }

    /// <summary>Refused vehicle values are named with what to do, and a VIN is never repeated.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Vehicle_tool_refusals_name_the_value_and_the_next_step()
    {
        const string vin = "1HGCM82633A004352";
        var files = new DocumentFiles(RandomNumberGenerator.GetBytes(32));
        using var _ = DbFixture.As(fx.NewPerson().Login);
        var read = ActivatorUtilities.CreateInstance<VehicleReadTools>(fx.Services!, files);
        var write = ActivatorUtilities.CreateInstance<VehicleWriteTools>(fx.Services!, files);

        AssertSays(
            await RefusalAsync(() => read.DueAsync(days: 4000)),
            "days 4000 must be between 0 and 3650",
            "Choose a smaller date window and retry"
        );
        AssertSays(
            await RefusalAsync(() => read.DueAsync(distance: -7)),
            "distance -7 must be between 0 and",
            "Check the odometer reading and retry"
        );
        AssertSays(
            await RefusalAsync(() => write.AddAsync("Synthetic cart", modelYear: 1700)),
            "modelYear 1700 must be between 1886 and 2200",
            "Correct it, or leave it out"
        );
        AssertSays(
            await RefusalAsync(() => write.AddAsync("Synthetic cart", distanceUnit: "furlong")),
            "distanceUnit 'furlong' is not allowed. Use one of:"
        );
        var hidden = await RefusalAsync(() => write.AddAsync("Synthetic cart", distanceUnit: vin));
        AssertSays(hidden, "'(not shown)' is not allowed. Use one of:");
        Assert.DoesNotContain(vin, hidden, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A login that is linked to no one is told who can link it, on every tool that needs a person.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task An_unlinked_login_is_told_how_to_be_linked()
    {
        using var _ = DbFixture.As("https://test.example/|test|unlinked-" + Guid.NewGuid().ToString("N"));

        foreach (
            var call in new Func<Task>[]
            {
                () => Health.ListHealthShares(),
                () => Health.GetHealthAccessLog(),
                () => Health.ShareHealthData("anyone"),
                () => Health.ImportHealthFile("synthetic.json", "Synthetic provider"),
            }
        )
            AssertSays(
                await RefusalAsync(call),
                "not linked to a person",
                "Ask the household administrator to link it"
            );
    }

    /// <summary>A bad sensitivity, a missing person and an unconfigured health sign-in each say what to do.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Health_tool_refusals_say_what_to_do()
    {
        using var _ = DbFixture.As(fx.NewPerson().Login);

        AssertSays(
            await RefusalAsync(() =>
                Health.ImportHealthFile("synthetic.json", "Synthetic provider", sensitivity: "secret")
            ),
            "sensitivity 'secret' is not standard or sensitive",
            "Call import_health_file again"
        );
        AssertSays(
            await RefusalAsync(() => Health.GetCurrentHealthList(kind: "pets")),
            "kind \"pets\" is not medications, problems, allergies or vaccinations",
            "Call get_current_health_list again"
        );
        AssertSays(
            await RefusalAsync(() => Health.ShareHealthData(" ")),
            "No person was named",
            "Call list_health_people"
        );
        AssertSays(
            await RefusalAsync(() => Health.ListConnectableHealthSystems()),
            "is not set up",
            "Next step: the household administrator must"
        );
    }
}
