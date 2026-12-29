using Sailfold.Core.Tools;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sailfold.Lens.Pets.Models;

namespace Sailfold.Lens.Pets.Services;

/// <summary>Builds the compact form of the <c>get_pet_record</c> reply.</summary>
internal static class PetRecordReply
{
    /// <summary>The most characters of a visit summary that the compact reply carries.</summary>
    internal const int MaxSummaryChars = 160;

    private const string HowToGetMore =
        "Lab results are left out and long visit summaries are cut off with '…'. Call get_pet_record again with full=true for the latest value of every lab test and the full visit text (do this before correcting a visit summary), or get_measurement_history with a test name for every value of that test.";

    // Measurement kinds shown by default. Kind is free text, so anything else is treated as a lab result.
    private static readonly HashSet<string> VitalKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "weight",
        "body weight",
        "temperature",
        "body temperature",
        "heart rate",
        "pulse",
        "respiratory rate",
        "body condition score",
    };

    /// <summary>
    /// Returns the reply without lab values, internal link ids or empty fields, with long visit summaries cut off.
    /// Each record keeps its own <c>id</c> so it can still be corrected.
    /// </summary>
    /// <param name="profile">The profile fields of the full reply.</param>
    /// <param name="conditions">The pet's conditions.</param>
    /// <param name="medications">The pet's medications.</param>
    /// <param name="vaccinations">The pet's vaccinations.</param>
    /// <param name="visits">The pet's visits.</param>
    /// <param name="latestMeasurements">The latest measurement of each kind.</param>
    /// <returns>The compact reply.</returns>
    internal static JsonObject Compact(
        object profile,
        IEnumerable<Condition> conditions,
        IEnumerable<Medication> medications,
        IEnumerable<Vaccination> vaccinations,
        IEnumerable<Visit> visits,
        IReadOnlyCollection<Measurement> latestMeasurements
    )
    {
        var labNames = latestMeasurements
            .Where(m => !VitalKinds.Contains(m.Kind.Trim()))
            .Select(m => m.Kind)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var visitRows = Rows(visits);
        foreach (var visit in visitRows.OfType<JsonObject>())
            if (visit["summary"]?.GetValue<string>() is { Length: > MaxSummaryChars } summary)
                visit["summary"] = Shorten(summary);

        var reply = new JsonObject
        {
            ["profile"] = WithoutEmpty(JsonSerializer.SerializeToNode(profile, ToolJson.Options)!.AsObject()),
            // The sections stay even when empty, so "none recorded" is not mistaken for "left out".
            ["conditions"] = Rows(conditions),
            ["medications"] = Rows(medications),
            ["vaccinations"] = Rows(vaccinations),
            ["visits"] = visitRows,
            ["latestMeasurements"] = Rows(
                latestMeasurements.Where(m => VitalKinds.Contains(m.Kind.Trim()))
            ),
        };
        if (labNames.Count > 0)
            reply["labTestsOnRecord"] = JsonSerializer.SerializeToNode(labNames, ToolJson.Options);
        reply["moreAvailable"] = HowToGetMore;
        return reply;
    }

    private static JsonArray Rows<T>(IEnumerable<T> records) =>
        new(
            records
                .Select(record =>
                {
                    var row = JsonSerializer.SerializeToNode(record, ToolJson.Options)!.AsObject();
                    row.Remove("petId");
                    row.Remove("sourceDocumentId");
                    row.Remove("visitId");
                    return (JsonNode)WithoutEmpty(row);
                })
                .ToArray()
        );

    private static JsonObject WithoutEmpty(JsonObject row)
    {
        var empty = row.Where(field =>
                field.Value is null
                || (field.Value is JsonArray { Count: 0 })
                || (
                    field.Value.GetValueKind() == JsonValueKind.String
                    && string.IsNullOrWhiteSpace(field.Value.GetValue<string>())
                )
            )
            .Select(field => field.Key)
            .ToList();
        foreach (var key in empty)
            row.Remove(key);
        return row;
    }

    private static string Shorten(string text)
    {
        // Do not cut a surrogate pair in half.
        var end = char.IsHighSurrogate(text[MaxSummaryChars - 1])
            ? MaxSummaryChars - 1
            : MaxSummaryChars;
        return text[..end] + "…";
    }
}
