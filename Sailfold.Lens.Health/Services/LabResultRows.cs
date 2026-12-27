using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Sailfold.Core.Tools;

namespace Sailfold.Lens.Health.Services;

/// <summary>
/// One laboratory result as a person read it from their own report. Every text field is kept as printed; nothing is
/// converted, coded or inferred.
/// </summary>
public sealed record LabResultRow
{
    /// <summary>The test or biomarker name as printed.</summary>
    public string? Test { get; init; }

    /// <summary>The result as printed, for example <c>5.40</c>, <c>&lt;0.2</c> or <c>Negative</c>.</summary>
    public string? Value { get; init; }

    /// <summary>The unit as printed.</summary>
    public string? Unit { get; init; }

    /// <summary>The reference range as printed.</summary>
    public string? ReferenceRange { get; init; }

    /// <summary>The high, low or abnormal flag as printed.</summary>
    public string? Flag { get; init; }

    /// <summary>The specimen collection date, yyyy-MM-dd.</summary>
    public string? CollectedOn { get; init; }

    /// <summary>The result date, yyyy-MM-dd.</summary>
    public string? ReportedOn { get; init; }

    /// <summary>The panel or group the report lists the test under.</summary>
    public string? Panel { get; init; }

    /// <summary>The laboratory that performed the test.</summary>
    public string? PerformingLab { get; init; }

    /// <summary>A specimen or accession number; also tells apart two results for one test on one day.</summary>
    public string? SourceRecordId { get; init; }

    /// <summary>A LOINC code, only when the report prints one.</summary>
    public string? Loinc { get; init; }

    /// <summary>Text the laboratory printed with the result.</summary>
    public string? Comment { get; init; }

    /// <summary>True to withdraw a result imported earlier that was wrong.</summary>
    public bool EnteredInError { get; init; }
}

/// <summary>Turns reviewed rows into FHIR R4 <c>Observation</c> resources.</summary>
public static class LabResultRows
{
    /// <summary>The most rows one call accepts.</summary>
    public const int MaxRows = 500;

    private const string Extensions = "https://guardianeye.local/fhir/StructureDefinition/";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Parses and validates a JSON array of rows. Nothing is accepted unless every row is valid.</summary>
    /// <param name="json">The rows.</param>
    /// <returns>The rows with surrounding whitespace removed.</returns>
    /// <exception cref="ToolException">The JSON, a field name or a row is not acceptable; the message names it.</exception>
    public static IReadOnlyList<LabResultRow> Parse(string json)
    {
        List<LabResultRow?>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<LabResultRow?>>(json, Options);
        }
        catch (JsonException ex)
        {
            // The serializer's message can quote the input, so only the position is passed on.
            throw new ToolException(
                $"resultsJson is not a JSON array of result rows (problem at {ex.Path ?? "$"}). Each row may only use test, value, unit, referenceRange, flag, collectedOn, reportedOn, panel, performingLab, sourceRecordId, loinc, comment and enteredInError, with text values. Correct it and retry."
            );
        }
        if (parsed is not { Count: > 0 and <= MaxRows })
            throw new ToolException(
                $"resultsJson must hold between 1 and {MaxRows} rows. Split a longer report into several calls."
            );
        var rows = new List<LabResultRow>();
        var keys = new HashSet<string>();
        for (var i = 0; i < parsed.Count; i++)
        {
            var number = i + 1;
            var row =
                parsed[i]
                ?? throw new ToolException(
                    $"Row {number} is null. Remove it or fill it in and retry."
                );
            row = row with
            {
                Test = Clean(row.Test, "test", number, 500),
                Value = Clean(row.Value, "value", number, 500),
                Unit = Clean(row.Unit, "unit", number, 100),
                ReferenceRange = Clean(row.ReferenceRange, "referenceRange", number, 500),
                Flag = Clean(row.Flag, "flag", number, 100),
                CollectedOn = Date(row.CollectedOn, "collectedOn", number),
                ReportedOn = Date(row.ReportedOn, "reportedOn", number),
                Panel = Clean(row.Panel, "panel", number, 200),
                PerformingLab = Clean(row.PerformingLab, "performingLab", number, 200),
                SourceRecordId = Clean(row.SourceRecordId, "sourceRecordId", number, 100),
                Loinc = Clean(row.Loinc, "loinc", number, 20),
                Comment = Clean(row.Comment, "comment", number, 4000),
            };
            if (row.Test is null || row.CollectedOn is null)
                throw new ToolException(
                    $"Row {number} needs test and collectedOn. Read them from the report; do not guess a date."
                );
            if (row.Value is null && !row.EnteredInError)
                throw new ToolException(
                    $"Row {number} has no value. Enter the result as printed, or leave the row out."
                );
            if (!keys.Add(Id(row)))
                throw new ToolException(
                    $"Row {number} repeats an earlier row's test and collection date. Keep one, or give each its own sourceRecordId if the report shows two specimens."
                );
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>
    /// The stable resource id of a result: test name (ignoring case and spacing), collection date and specimen number.
    /// A resubmitted row with the same identity corrects the record instead of adding another.
    /// </summary>
    /// <param name="row">A parsed row.</param>
    /// <returns>A FHIR id.</returns>
    public static string Id(LabResultRow row)
    {
        var key = string.Join('\n', Fold(row.Test), row.CollectedOn, Fold(row.SourceRecordId));
        return "lab-"
            + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32]
                .ToLowerInvariant();
    }

    /// <summary>Lower-cases text and collapses its whitespace, for comparing names and units.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The comparable form; empty for null.</returns>
    public static string Fold(string? value) =>
        string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();

    /// <summary>Builds the Observation for a row.</summary>
    /// <param name="row">A parsed row.</param>
    /// <param name="subjectId">The person the result belongs to.</param>
    /// <param name="documentReference">The FHIR id of the stored original report, if one was named.</param>
    /// <returns>The resource, without <c>meta</c>.</returns>
    public static JsonObject ToObservation(
        LabResultRow row,
        Guid subjectId,
        string? documentReference
    )
    {
        var code = new JsonObject { ["text"] = row.Test };
        if (row.Loinc is not null)
            code["coding"] = new JsonArray(
                new JsonObject { ["system"] = "http://loinc.org", ["code"] = row.Loinc }
            );
        var resource = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["id"] = Id(row),
            // A transcribed report does not say whether the laboratory considers the result final.
            ["status"] = row.EnteredInError ? "entered-in-error" : "unknown",
            ["category"] = new JsonArray(
                new JsonObject
                {
                    ["coding"] = new JsonArray(
                        new JsonObject
                        {
                            ["system"] =
                                "http://terminology.hl7.org/CodeSystem/observation-category",
                            ["code"] = "laboratory",
                        }
                    ),
                }
            ),
            ["code"] = code,
            ["subject"] = new JsonObject { ["reference"] = "Patient/" + subjectId.ToString("N") },
            ["effectiveDateTime"] = row.CollectedOn,
        };
        if (row.Value is not null)
            SetValue(resource, row.Value, row.Unit);
        if (row.ReferenceRange is not null)
            resource["referenceRange"] = new JsonArray(
                new JsonObject { ["text"] = row.ReferenceRange }
            );
        if (row.Flag is not null)
            resource["interpretation"] = new JsonArray(new JsonObject { ["text"] = row.Flag });
        if (row.PerformingLab is not null)
            resource["performer"] = new JsonArray(
                new JsonObject { ["display"] = row.PerformingLab }
            );
        if (row.SourceRecordId is not null)
            resource["identifier"] = new JsonArray(
                new JsonObject { ["value"] = row.SourceRecordId }
            );
        if (row.Comment is not null)
            resource["note"] = new JsonArray(new JsonObject { ["text"] = row.Comment });
        if (documentReference is not null)
            resource["derivedFrom"] = new JsonArray(
                new JsonObject { ["reference"] = "DocumentReference/" + documentReference }
            );
        var extensions = new JsonArray();
        if (row.Panel is not null)
            extensions.Add(
                new JsonObject { ["url"] = Extensions + "lab-panel", ["valueString"] = row.Panel }
            );
        if (row.ReportedOn is not null)
            extensions.Add(
                new JsonObject
                {
                    ["url"] = Extensions + "lab-reported-on",
                    ["valueDate"] = row.ReportedOn,
                }
            );
        if (extensions.Count > 0)
            resource["extension"] = extensions;
        return resource;
    }

    // A number keeps its printed precision; anything that is not plainly a number stays text.
    private static void SetValue(JsonObject resource, string value, string? unit)
    {
        var comparator =
            new[] { "<=", ">=", "<", ">" }.FirstOrDefault(c =>
                value.StartsWith(c, StringComparison.Ordinal)
            );
        var number = value[(comparator?.Length ?? 0)..].Trim();
        if (
            decimal.TryParse(
                number,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var parsed
            )
        )
        {
            var quantity = new JsonObject { ["value"] = parsed };
            if (comparator is not null)
                quantity["comparator"] = comparator;
            if (unit is not null)
                quantity["unit"] = unit;
            resource["valueQuantity"] = quantity;
        }
        else
            resource["valueString"] = unit is null ? value : value + " " + unit;
    }

    private static string? Clean(string? value, string field, int row, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        return trimmed.Length <= max
            ? trimmed
            : throw new ToolException(
                $"Row {row}: {field} is longer than {max} characters. Shorten it and retry."
            );
    }

    private static string? Date(string? value, string field, int row)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return DateOnly.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _
        )
            ? value.Trim()
            : throw new ToolException(
                $"Row {row}: {field} must be a complete date in yyyy-MM-dd format."
            );
    }
}
