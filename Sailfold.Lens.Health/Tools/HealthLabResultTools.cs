using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sailfold.Core.Tools;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Health.Tools;

/// <summary>Reviewed import of laboratory results a person read from their own report.</summary>
public partial class HealthTools
{
    /// <summary>Previews, then on confirmation saves, laboratory results from a person's own report.</summary>
    /// <param name="resultsJson">A JSON array of <see cref="LabResultRow">LabResultRow</see>.</param>
    /// <param name="provider">The id or name of an existing provider, for example the testing service.</param>
    /// <param name="person">A person name or <c>me</c>.</param>
    /// <param name="documentId">The record id of the original report from <c>list_health_documents</c>.</param>
    /// <param name="confirm">False previews without writing; true saves what the preview showed.</param>
    /// <param name="sensitive">True keeps every row, and the linked report, in the sensitive tier.</param>
    /// <returns>What each row does, and the counts stored when confirmed.</returns>
    [
        McpServerTool(Name = "import_lab_results"),
        Description(
            "Imports lab results a person downloaded from their own account (for example a Function Health PDF) after they review them. resultsJson is an array of rows: test, value, unit, referenceRange, flag, collectedOn and reportedOn (yyyy-MM-dd), panel, performingLab, sourceRecordId, loinc (only if printed), comment, enteredInError. Copy laboratory results exactly as printed; never include a service's commentary, scores or recommendations, and never fill a missing field. First call with confirm=false, show every row to the person, and call with confirm=true only after they approve. Resubmitting a corrected row replaces the earlier value and keeps history; enteredInError=true withdraws it. documentId links the original report already imported with import_health_file. Set sensitive=true when the person wants these results kept out of standard shares; some sensitive tests are recognised automatically, but not all."
        )
    ]
    public Task<string> ImportLabResults(
        string resultsJson,
        string provider,
        string? person = null,
        string? documentId = null,
        bool confirm = false,
        bool sensitive = false
    ) =>
        ToolErrors.RunAsync("import_lab_results", async () =>
        {
            var rows = LabResultRows.Parse(resultsJson);
            var (subject, caller) = await access.ResolveAsync(person, "import_lab_results");
            if (!await CanManageAsync(caller, subject))
            {
                await access.LogAsync(caller, subject.Id, "import_lab_results", "denied", 0);
                throw new UnauthorizedAccessException(
                    "Only the person or their active guardian can import their lab results."
                );
            }
            await using var db = await dbFactory.CreateDbContextAsync();
            var source = await ProviderLookup.RequireAsync(db, provider);
            var document = await OriginalReportAsync(db, subject.Id, documentId);
            var existing = await db
                .Resources.AsNoTracking()
                .Where(r =>
                    r.SubjectId == subject.Id && r.ResourceType == "Observation" && r.IsCurrent
                )
                .ToListAsync();
            // A withdrawn record says nothing happened, so it never counts as already recording a row.
            var others = existing
                .Where(r => !IsRetracted(r.Resource))
                .Select(r => (Record: r, Result: Printed(r.Resource)))
                .ToList();
            var entries = new JsonArray();
            var review = new List<object>();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var id = LabResultRows.Id(row);
                var current = existing.FirstOrDefault(r =>
                    r.ProviderId == source.Id && r.FhirId == id
                );
                var stored = current is null
                    ? null
                    : JsonNode.Parse(current.Resource)!.AsObject();
                stored?.Remove("meta");
                // Keep the link to the original report when a later correction does not name it again.
                var link =
                    document
                    ?? stored?["derivedFrom"]?[0]?["reference"]?.GetValue<string>().Split('/')[^1];
                var resource = LabResultRows.ToObservation(row, subject.Id, link);
                var printed = Printed(resource.ToJsonString());
                var sameElsewhere = others
                    .Where(o =>
                        o.Record.Id != current?.Id
                        && o.Result.Test == printed.Test
                        && o.Result.Date == printed.Date
                    )
                    .ToList();
                string outcome;
                if (current is null && row.EnteredInError)
                    throw new ToolException(
                        $"Row {i + 1} withdraws a result that was never imported from this provider. Check the test name, collection date and sourceRecordId against search_health_records."
                    );
                else if (current is null)
                    outcome = sameElsewhere.Any(o => o.Result == printed)
                        ? "alreadyRecorded"
                        : "new";
                else if (JsonNode.DeepEquals(stored, resource))
                    outcome = "unchanged";
                else
                    outcome = row.EnteredInError ? "withdrawal" : "correction";
                if (outcome is "new" or "correction" or "withdrawal")
                {
                    // The importer skips content it already holds for the person, so name the provider: a row re-imported
                    // under the right one is not mistaken for the version withdrawn under the wrong one.
                    var meta = new JsonObject { ["source"] = "urn:uuid:" + source.Id };
                    // Makes a return to an earlier value a new version rather than a known duplicate.
                    if (outcome != "new")
                        meta["versionId"] = (current!.Version + 1).ToString(
                            System.Globalization.CultureInfo.InvariantCulture
                        );
                    resource["meta"] = meta;
                    entries.Add(new JsonObject { ["resource"] = resource });
                }
                review.Add(
                    new
                    {
                        row = i + 1,
                        outcome,
                        result = row,
                        previous = outcome is "correction" or "withdrawal"
                            ? stored?["valueQuantity"]?.ToJsonString()
                                ?? stored?["valueString"]?.GetValue<string>()
                            : null,
                        differsFromAnotherSource = outcome == "new" && sameElsewhere.Count > 0,
                        missing = Missing(row),
                    }
                );
            }
            await access.LogReadAsync(caller, subject.Id, "import_lab_results", existing.Count);
            ImportResult? saved = null;
            if (confirm && entries.Count > 0)
            {
                var bundle = new JsonObject
                {
                    ["resourceType"] = "Bundle",
                    ["type"] = "collection",
                    ["entry"] = entries,
                };
                saved = await importer.StageAndImportAsync(
                    subject.Id,
                    source,
                    $"reviewed-lab-results-{Guid.NewGuid():N}.json",
                    Encoding.UTF8.GetBytes(bundle.ToJsonString()),
                    "Lab results transcribed from the person's report and confirmed before saving.",
                    "user",
                    sensitive ? Sensitivity.Sensitive : Sensitivity.Standard
                );
            }
            if (confirm)
                await RaiseLabRecordsAsync(db, subject.Id, source.Id, rows, document, sensitive);
            return Ser(
                new
                {
                    person = subject.Name,
                    provider = source.Name,
                    saved = saved is not null,
                    nextStep = saved is null && entries.Count > 0
                        ? "Show these rows to the person. Call again with confirm=true once they approve."
                        : null,
                    rows = review,
                    warnings = saved?.Warnings,
                }
            );
        });

    // Rows already stored are not imported again, so a requested mark is applied to them here. The linked report is
    // raised too when any of its rows is sensitive.
    private static async Task RaiseLabRecordsAsync(
        HealthDbContext db,
        Guid subjectId,
        Guid providerId,
        IReadOnlyList<LabResultRow> rows,
        string? document,
        bool sensitive
    )
    {
        var ids = rows.Select(LabResultRows.Id).ToList();
        var stored = await db
            .Resources.Where(r =>
                r.SubjectId == subjectId
                && r.ProviderId == providerId
                && r.ResourceType == "Observation"
                && r.IsCurrent
                && ids.Contains(r.FhirId)
            )
            .ToListAsync();
        if (sensitive)
            foreach (var record in stored)
                HealthImporter.Raise(db, record);
        if (
            document is not null
            && (sensitive || stored.Any(r => r.Sensitivity == Sensitivity.Sensitive))
        )
            foreach (
                var reference in await db
                    .Resources.Where(r =>
                        r.SubjectId == subjectId
                        && r.ResourceType == "DocumentReference"
                        && r.FhirId == document
                    )
                    .ToListAsync()
            )
                HealthImporter.Raise(db, reference);
        await db.SaveChangesAsync();
    }

    private static async Task<string?> OriginalReportAsync(
        HealthDbContext db,
        Guid subjectId,
        string? documentId
    )
    {
        if (string.IsNullOrWhiteSpace(documentId))
            return null;
        var record = Guid.TryParse(documentId, out var id)
            ? await db
                .Resources.AsNoTracking()
                .FirstOrDefaultAsync(r =>
                    r.Id == id
                    && r.SubjectId == subjectId
                    && r.ResourceType == "DocumentReference"
                )
            : null;
        return record?.FhirId
            ?? throw new ToolException(
                "documentId is not one of that person's documents. Use an id from list_health_documents, or leave it out."
            );
    }

    private static bool IsRetracted(string json)
    {
        using var document = JsonDocument.Parse(json);
        return FhirFields.IsRetracted(document.RootElement);
    }

    // The parts that make two records the same printed result, however they were entered.
    private static (string Test, string Date, string Value, string Unit) Printed(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var (_, _, display) = FhirFields.Coding(root, "Observation");
        var value = "";
        var unit = "";
        if (root.TryGetProperty("valueQuantity", out var quantity))
        {
            if (quantity.TryGetProperty("value", out var number) && number.TryGetDecimal(out var d))
                // G29 drops trailing zeros, so 5.4 and 5.40 compare equal.
                value = d.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
            if (quantity.TryGetProperty("comparator", out var comparator))
                value = comparator.GetString() + value;
            if (quantity.TryGetProperty("unit", out var u))
                unit = LabResultRows.Fold(u.GetString());
        }
        else if (root.TryGetProperty("valueString", out var text))
            value = LabResultRows.Fold(text.GetString());
        var date = FhirFields
            .Effective(root, "Observation")
            ?.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return (LabResultRows.Fold(display), date ?? "", value, unit);
    }

    private static List<string> Missing(LabResultRow row) =>
        new (string Name, string? Value)[]
        {
            ("unit", row.Unit),
            ("referenceRange", row.ReferenceRange),
            ("reportedOn", row.ReportedOn),
            ("performingLab", row.PerformingLab),
        }
            .Where(f => f.Value is null)
            .Select(f => f.Name)
            .ToList();
}
