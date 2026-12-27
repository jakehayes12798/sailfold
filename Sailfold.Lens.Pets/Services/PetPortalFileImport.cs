using System.Text.Json;
using System.Text.Json.Nodes;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Pets.Models;

namespace Sailfold.Lens.Pets.Services;

/// <summary>
/// The host command that previews the file saved by <c>scripts/shepherd/shepherd-sync.user.js</c> and imports it after the owner types
/// <c>yes</c>. Each pet goes through <see cref="PetPortalImporter">PetPortalImporter</see>, so validation and duplicate rules are the same
/// as for the <c>import_pet_portal_records</c> tool.
/// </summary>
public static class PetPortalFileImport
{
    /// <summary>The <c>source</c> value the userscript writes into the file.</summary>
    public const string Source = "shepherd-pet-portal";

    private const int Version = 1;
    private const long MaxFileBytes = 10_000_000;

    /// <summary>Checks the whole file, shows what would be added and imports it only when the owner answers <c>yes</c>.</summary>
    /// <param name="db">The pets database context.</param>
    /// <param name="core">The core database context that records claims.</param>
    /// <param name="documents">The private document store that keeps each pet's snapshot.</param>
    /// <param name="path">The file the userscript saved.</param>
    /// <param name="skip">Names in the file to leave out, ignoring case.</param>
    /// <param name="confirmation">Where the owner's answer is read from, or <see langword="null"/> to preview only.</param>
    /// <param name="output">Where the preview and results are written.</param>
    /// <returns>The number of records added.</returns>
    /// <exception cref="ToolException">
    /// The file is missing, too large, not a userscript file, names a pet the household does not have, or holds an invalid record. Nothing
    /// is written when this is thrown before the confirmation.
    /// </exception>
    public static async Task<int> RunAsync(
        PetsDbContext db,
        CoreDbContext core,
        DocumentStore documents,
        string path,
        IReadOnlyCollection<string> skip,
        TextReader? confirmation,
        TextWriter output
    )
    {
        var household = await PetLookup.HouseholdAsync(db);
        var entries = Read(path);
        var pending = new List<(Pet Pet, string Json)>();
        var unknown = new List<string>();
        var total = 0;

        foreach (var (name, json, count) in entries)
        {
            if (skip.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                output.WriteLine($"{name}: skipped with --skip.");
                continue;
            }
            if (entries.Count(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) > 1)
                throw new ToolException(
                    $"The portal file lists more than one pet named '{name}', so their records cannot be told apart and nothing was imported. Next step: leave them out with --skip \"{name}\" and import them with import_pet_portal_records."
                );
            if (count == 0)
            {
                output.WriteLine($"{name}: the portal shows no visits, weights or vaccinations.");
                continue;
            }
            if ((await PetLookup.MatchPetsAsync(db, name)).Count != 1)
            {
                unknown.Add(name);
                continue;
            }
            var pet = await PetLookup.FindPetAsync(db, name);
            IReadOnlyList<string> added;
            int held;
            try
            {
                (added, held) = await PetPortalImporter.PreviewAsync(db, pet, json);
            }
            catch (ArgumentException ex)
            {
                throw new ToolException(
                    $"The portal file '{path}' has an invalid record for pet '{name}', so nothing was imported. {ex.Message}"
                );
            }
            output.WriteLine(
                $"{name} -> {pet.Subject!.DisplayName}: {added.Count} to add, {held} already held."
            );
            foreach (var line in added)
                output.WriteLine("  + " + line);
            if (added.Count > 0)
                pending.Add((pet, json));
            total += added.Count;
        }

        if (unknown.Count > 0)
            throw new ToolException(
                $"The portal file names pets that do not match exactly one household pet: {string.Join(", ", unknown)}. Nothing was imported. Next step: add each pet (add_pet) or give it the portal's name as an alias (update_pet), or leave it out with --skip \"Name\"."
            );
        if (total == 0)
        {
            output.WriteLine("Nothing new to import.");
            return 0;
        }
        if (confirmation is null)
        {
            output.WriteLine(
                $"Preview only: {total} records would be added. Run the command in an interactive terminal to confirm and import."
            );
            return 0;
        }
        output.Write($"Type yes to add these {total} records: ");
        if (!string.Equals(confirmation.ReadLine()?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
        {
            output.WriteLine("Nothing was imported.");
            return 0;
        }

        var done = new List<string>();
        foreach (var (pet, json) in pending)
        {
            try
            {
                await PetPortalImporter.ImportAsync(db, core, documents, household, pet, json);
            }
            catch (Exception ex)
            {
                throw new ToolException(
                    $"Importing '{pet.Subject!.DisplayName}' failed: {ex.Message} Saved before the failure: {(done.Count == 0 ? "no pets" : string.Join(", ", done))}. Next step: fix the cause and run the same command again; records already saved are not added twice."
                );
            }
            done.Add(pet.Subject!.DisplayName);
        }
        output.WriteLine($"Added {total} records for {string.Join(", ", done)}.");
        return total;
    }

    /// <summary>Reads the file into one importer snapshot per pet.</summary>
    private static List<(string Name, string Json, int Count)> Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new ToolException(
                $"The portal file '{info.FullName}' does not exist. Next step: pass the path of the shepherd-portal file the userscript saved, usually in your Downloads folder."
            );
        if (info.Length > MaxFileBytes)
            throw new ToolException(
                $"The portal file '{info.FullName}' is {info.Length} bytes; the limit is {MaxFileBytes}. Next step: pass the file the userscript saved."
            );

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(info.FullName));
        }
        catch (JsonException ex)
        {
            throw new ToolException(
                $"The portal file '{info.FullName}' is not valid JSON (line {ex.LineNumber}): {ex.Message} Next step: save it again with the userscript."
            );
        }

        var file = root as JsonObject;
        if (
            file?["source"]?.ToString() != Source
            || file["version"]?.ToString() != Version.ToString()
            || file["pets"] is not JsonArray { Count: > 0 } pets
        )
            throw new ToolException(
                $"The file '{info.FullName}' is not a version {Version} Shepherd portal file with at least one pet (expected source '{Source}', version {Version} and a pets list). Next step: pass the file the userscript saved, or update the userscript and this checkout together."
            );

        var entries = new List<(string, string, int)>();
        foreach (var (node, index) in pets.Select((x, i) => (x, i)))
        {
            var pet = node as JsonObject;
            var name = pet?["name"]?.ToString().Trim();
            if (
                string.IsNullOrEmpty(name)
                || pet!["visits"] is not JsonArray visits
                || pet["weights"] is not JsonArray weights
                || pet["vaccinations"] is not JsonArray vaccinations
            )
                throw new ToolException(
                    $"The portal file '{info.FullName}' entry pets[{index}] needs a name and the visits, weights and vaccinations lists. Nothing was imported. Next step: save the file again with the userscript."
                );
            var snapshot = new JsonObject
            {
                ["visits"] = visits.DeepClone(),
                ["weights"] = weights.DeepClone(),
                ["vaccinations"] = vaccinations.DeepClone(),
            };
            entries.Add((name, snapshot.ToJsonString(), visits.Count + weights.Count + vaccinations.Count));
        }
        return entries;
    }
}
