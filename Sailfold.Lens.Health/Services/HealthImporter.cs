using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sailfold.Core.Auditing;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Hl7.Fhir.Serialization;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Health.Services;

/// <summary>What one health import stored.</summary>
/// <param name="DocumentId">The imported document.</param>
/// <param name="DocumentAlreadyImported">Whether the same file had been imported before.</param>
/// <param name="IngestRunId">The import run.</param>
/// <param name="Added">Records added.</param>
/// <param name="Updated">Records updated.</param>
/// <param name="Skipped">Records skipped because nothing changed.</param>
/// <param name="Unsupported">Entries that could not be converted.</param>
/// <param name="Warnings">Problems met during the import.</param>
public sealed record ImportResult(
    Guid DocumentId,
    bool DocumentAlreadyImported,
    Guid IngestRunId,
    int Added,
    int Updated,
    int Skipped,
    int Unsupported,
    IReadOnlyList<string> Warnings
);

/// <summary>
/// Imports a file from the Pending folder (ADR-0013). A FHIR R4 Bundle is parsed into versioned resources;
/// every other file type is stored as a source document with a DocumentReference and no extracted facts.
/// The caller must already have authorized the import for the subject.
/// </summary>
public class HealthImporter(
    IDbContextFactory<HealthDbContext> dbFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    string root,
    DocumentFiles? documentFiles = null
)
{
    private readonly DocumentFiles _files = documentFiles ?? new();

    internal static int Supersede(HealthResource current, DateTimeOffset at)
    {
        current.IsCurrent = false;
        current.SupersededAt = at;
        return current.Version + 1;
    }

    /// <summary>The version of the FHIR and C-CDA mapping, stored with each imported record.</summary>
    public const string MapperVersion = "fhir-r4-firely-1+ccda-3";

    private static readonly Dictionary<string, string> AllowedTypes = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        [".json"] = "application/json",
        [".xml"] = "application/xml",
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".txt"] = "text/plain",
    };

    private static readonly HashSet<string> SupportedTypes =
    [
        "Observation",
        "DiagnosticReport",
        "Condition",
        "AllergyIntolerance",
        "MedicationRequest",
        "MedicationStatement",
        "MedicationAdministration",
        "Encounter",
        "Procedure",
        "ServiceRequest",
        "Immunization",
        "DocumentReference",
        "Appointment",
        "Coverage",
        "ExplanationOfBenefit",
        "List",
        "Provenance",
    ];

    /// <summary>
    /// Applies the current <see cref="SensitivityRules">sensitivity rules</see> and provider defaults to records
    /// already stored, then raises the document entry of each file that holds a sensitive record. Only ever raises,
    /// never lowers; each change is written to the append-only health change log.
    /// </summary>
    /// <param name="preview">When true, counts the proposed changes without saving records or audit entries.</param>
    /// <returns>How many records were moved or would move to the sensitive tier.</returns>
    public async Task<int> ReflagSensitiveAsync(bool preview = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var sensitiveProviders = (
            await db
                .Providers.Where(p => p.DefaultSensitivity == Sensitivity.Sensitive)
                .Select(p => p.Id)
                .ToListAsync()
        ).ToHashSet();
        var rows = await db
            .Resources.Where(r => r.Sensitivity == Sensitivity.Standard)
            .ToListAsync();
        foreach (var r in rows)
        {
            using var parsed = JsonDocument.Parse(r.Resource);
            if (
                !(r.ProviderId is { } provider && sensitiveProviders.Contains(provider))
                && FhirFields.ClassifySensitivity(r.ResourceType, parsed.RootElement)
                    != Sensitivity.Sensitive
            )
                continue;
            Raise(db, r);
        }

        var sensitiveRows = await db
            .Resources.Where(r =>
                r.Sensitivity == Sensitivity.Sensitive && r.ResourceType != "Provenance"
            )
            .ToListAsync();
        var newlySensitive = rows.Where(r => r.Sensitivity == Sensitivity.Sensitive && r.ResourceType != "Provenance").ToArray();
        foreach (var r in sensitiveRows.Concat(newlySensitive))
            await RaiseAllVersionsAsync(db, r);

        var documents = await db
            .Resources.Where(r =>
                r.Sensitivity == Sensitivity.Sensitive && r.SourceDocumentId != null
            )
            .Select(r => r.SourceDocumentId!.Value)
            .Distinct()
            .ToListAsync();
        var fileIds = documents
            .Concat(db.ChangeTracker.Entries<HealthResource>()
                .Where(e => e.State == EntityState.Modified && e.Entity.SourceDocumentId != null)
                .Select(e => e.Entity.SourceDocumentId!.Value))
            .Distinct()
            .Select(d => d.ToString())
            .ToList();
        foreach (
            var r in await db
                .Resources.Where(r =>
                    r.ResourceType == "DocumentReference"
                    && r.Sensitivity == Sensitivity.Standard
                    && fileIds.Contains(r.FhirId)
                )
                .ToListAsync()
        )
            Raise(db, r);
        var changed = db.ChangeTracker.Entries<HealthResource>().Count(e => e.State == EntityState.Modified);
        if (!preview)
            await db.SaveChangesAsync();
        return changed;
    }

    /// <summary>
    /// Moves a tracked record to the sensitive tier and adds the change log entry; the caller saves. A record that is
    /// already sensitive is left alone.
    /// </summary>
    /// <param name="db">The context tracking the record.</param>
    /// <param name="resource">The record to raise.</param>
    internal static void Raise(HealthDbContext db, HealthResource resource)
    {
        if (resource.Sensitivity == Sensitivity.Sensitive)
            return;
        var actor = AuditContext.Current;
        db.ChangeLog.Add(
            new HealthChangeLogEntry
            {
                Action = "reflag",
                Kind = "resource",
                RecordId = resource.Id,
                SubjectId = resource.SubjectId,
                Before = JsonSerializer.Serialize(new { sensitivity = resource.Sensitivity }),
                After = JsonSerializer.Serialize(new { sensitivity = Sensitivity.Sensitive }),
                Actor = actor.Actor,
                Origin = actor.Origin,
                RequestId = actor.RequestId,
            }
        );
        resource.Sensitivity = Sensitivity.Sensitive;
    }

    /// <summary>
    /// Raises a record and every other stored version of it, so a search cannot return an older version under a
    /// standard share; the caller saves.
    /// </summary>
    /// <param name="db">The context tracking the record.</param>
    /// <param name="resource">Any version of the record.</param>
    internal static async Task RaiseAllVersionsAsync(HealthDbContext db, HealthResource resource)
    {
        Raise(db, resource);
        var (subject, type, fhirId, provider) = (
            resource.SubjectId,
            resource.ResourceType,
            resource.FhirId,
            resource.ProviderId
        );
        // A household correction has no provider, so it matches the provider record it replaced.
        var versions = await db
            .Resources.Where(r =>
                r.SubjectId == subject
                && r.ResourceType == type
                && r.FhirId == fhirId
                && r.Sensitivity == Sensitivity.Standard
                && (provider == null || r.ProviderId == null || r.ProviderId == provider)
            )
            .ToListAsync();
        foreach (var version in versions)
            Raise(db, version);
    }

    // Kept on a file's own document entry when the whole file is sensitive, so a later import of the file knows it.
    private static void LabelWholeFile(HealthResource document)
    {
        var node = JsonNode.Parse(document.Resource)!.AsObject();
        if (node.ContainsKey("securityLabel"))
            return;
        node["securityLabel"] = JsonNode.Parse(
            """[{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}]}]"""
        );
        document.Resource = node.ToJsonString();
    }

    /// <summary>
    /// Runs every stored XML document through the importer again (after a mapper change). Facts already stored are
    /// skipped by content hash; only what the newer mapper adds is stored. Each file is copied into Pending first,
    /// because the importer only ever reads from there.
    /// </summary>
    public async Task<(int Documents, int Added, int Updated)> ReimportStoredXmlAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var docs = await db
            .SourceDocuments.AsNoTracking()
            .Where(d =>
                d.Domain == "health" && d.ContentType == "application/xml" && d.SubjectId != null
            )
            .ToListAsync();
        int n = 0,
            added = 0,
            updated = 0;
        foreach (var d in docs)
        {
            var run = await db
                .IngestRuns.AsNoTracking()
                .Where(r => r.SourceDocumentId == d.Id && r.ProviderId != null)
                .OrderByDescending(r => r.StartedAt)
                .FirstOrDefaultAsync();
            var provider = run?.ProviderId is { } pid
                ? await db.Providers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid)
                : null;
            if (provider is null)
                continue;
            var stored = DocumentFiles.ResolveStoredPath(root, d.StoragePath);
            if (!File.Exists(stored))
                continue;
            var result = await StageAndImportAsync(
                d.SubjectId!.Value,
                provider,
                "reimport-" + d.Id.ToString("N")[..12] + ".xml",
                await _files.ReadAsync(stored, d.Sha256)
            );
            n++;
            added += result.Added;
            updated += result.Updated;
        }
        return (n, added, updated);
    }

    /// <summary>
    /// Imports content the node produced itself (not a file a person dropped in) through the same pipeline as
    /// <see cref="ImportAsync">ImportAsync</see>, by staging it in Pending first. A failed import leaves no staged copy behind.
    /// </summary>
    /// <param name="subjectId">The person the content is about; the caller must already be authorized.</param>
    /// <param name="provider">The organization that produced the records.</param>
    /// <param name="fileName">A new file name, without a path.</param>
    /// <param name="content">The file content.</param>
    /// <param name="notes">Notes kept on the source document.</param>
    /// <param name="sourceKind">portal, document, or user.</param>
    /// <returns>What the import stored.</returns>
    /// <param name="requestedSensitivity">The lowest sensitivity tier to store the records with.</param>
    public async Task<ImportResult> StageAndImportAsync(
        Guid subjectId,
        Provider provider,
        string fileName,
        byte[] content,
        string? notes = null,
        string sourceKind = "document",
        string requestedSensitivity = Sensitivity.Standard
    )
    {
        var pending = Path.Combine(root, "Pending");
        Directory.CreateDirectory(pending);
        var staged = Path.Combine(pending, fileName);
        try
        {
            await WriteStagedAsync(staged, content);
            return await ImportAsync(
                subjectId,
                provider,
                requestedSensitivity,
                fileName,
                notes,
                sourceKind
            );
        }
        finally
        {
            File.Delete(staged);
        }
    }

    // Replaced by tests to make a write stop part-way.
    internal Func<string, byte[], Task> WriteStagedAsync { get; set; } =
        (path, content) => File.WriteAllBytesAsync(path, content);

    private async Task MarkRunFailedAsync(
        Guid runId,
        int added,
        int updated,
        int skipped,
        int unsupported,
        List<string> warnings,
        Exception ex
    )
    {
        try
        {
            // Only the exception type is recorded: its message can carry record content.
            var warningsJson = JsonSerializer.Serialize(
                warnings.Append("Import stopped: " + ex.GetType().Name)
            );
            await using var db = await dbFactory.CreateDbContextAsync();
            await db
                .IngestRuns.Where(r => r.Id == runId)
                .ExecuteUpdateAsync(u =>
                    u.SetProperty(r => r.Outcome, "failed")
                        .SetProperty(r => r.FinishedAt, DateTimeOffset.UtcNow)
                        .SetProperty(r => r.Added, added)
                        .SetProperty(r => r.Updated, updated)
                        .SetProperty(r => r.Skipped, skipped)
                        .SetProperty(r => r.Unsupported, unsupported)
                        .SetProperty(r => r.Warnings, warningsJson)
                );
        }
        catch (Exception)
        {
            // Recording the failure must never hide the original error.
        }
    }

    /// <summary>Imports a file from the pending folder as one person's records from one provider.</summary>
    /// <param name="subjectId">The person the records are about.</param>
    /// <param name="provider">The provider they came from.</param>
    /// <param name="requestedSensitivity">The lowest sensitivity tier to store them with.</param>
    /// <param name="fileName">The name of the file in the pending folder.</param>
    /// <param name="notes">Free-text notes stored with the document.</param>
    /// <param name="sourceKind">portal, document, or user.</param>
    /// <returns>What the import stored.</returns>
    public async Task<ImportResult> ImportAsync(
        Guid subjectId,
        Provider provider,
        string requestedSensitivity,
        string fileName,
        string? notes,
        string sourceKind = "document"
    )
    {
        if (sourceKind is not ("portal" or "document" or "user"))
            throw new ArgumentException(
                "sourceKind must be portal, document, or user.",
                nameof(sourceKind)
            );
        var file = await PendingFolder.ReadAsync(root, fileName, AllowedTypes);
        var baseSensitivity = Sensitivity.Max(provider.DefaultSensitivity, requestedSensitivity);
        var actor = AuditContext.Current;
        var warnings = new List<string>();

        await using var db = await dbFactory.CreateDbContextAsync();
        await using var claimDb = await coreFactory.CreateDbContextAsync();

        // --== Source document (deduplicated; never shared across people) ==-- //
        var doc = await db.SourceDocuments.FirstOrDefaultAsync(d =>
            d.Sha256 == file.Sha256
        );
        var alreadyImported = doc is not null;
        if (doc is not null && doc.SubjectId != subjectId)
            throw new ToolException(
                "This exact file was already imported for a different person. It was not imported again. Next step: import it for the person it was first imported for, or use a different export."
            );
        if (doc is not null && _files.EncryptionEnabled)
            await _files.VerifyOrRestoreAsync(root, doc.StoragePath, file.Bytes, file.Sha256);
        if (doc is null)
        {
            var relative = Path.Combine("health", file.Sha256[..2], file.Sha256 + file.Extension);
            var destination = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await _files.WriteAsync(destination, file.Bytes, file.Sha256);
            doc = new SourceDocument
            {
                SubjectId = subjectId,
                Domain = AccessService.Domain,
                FileName = file.FileName,
                ContentType = file.ContentType,
                Sha256 = file.Sha256,
                SizeBytes = file.Bytes.LongLength,
                StoragePath = relative.Replace('\\', '/'),
                Notes = notes,
            };
            db.SourceDocuments.Add(doc);
        }

        var run = new IngestRun
        {
            SubjectId = subjectId,
            ProviderId = provider.Id,
            SourceDocumentId = doc.Id,
            MapperVersion = MapperVersion,
            Actor = actor.Actor,
        };
        db.IngestRuns.Add(run);
        await db.SaveChangesAsync(); // document and run exist before resources reference them

        int added = 0,
            updated = 0,
            skipped = 0,
            unsupported = 0;
        var seen = new HashSet<string>();
        // Set by any entry in the sensitive tier; the file's own document entry then takes the same tier.
        var holdsSensitive = false;
        var docRefHash = Convert
            .ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(doc.Sha256 + ":docref")));
        // A file once imported as sensitive as a whole stays so, including entries a newer mapper adds.
        if (
            alreadyImported
            && await db
                .Resources.AsNoTracking()
                .Where(r => r.SubjectId == subjectId && r.ContentHash == docRefHash)
                .Select(r => r.Resource)
                .FirstOrDefaultAsync()
                is { } storedDocument
            && JsonNode.Parse(storedDocument)!.AsObject().ContainsKey("securityLabel")
        )
            baseSensitivity = Sensitivity.Sensitive;

        async Task Upsert(
            JsonElement resource,
            string type,
            bool sensitiveHint = false,
            bool attachSelectedSubject = false
        )
        {
            var raw = resource.GetRawText();
            var modeled = FhirR4.Parse(raw);
            if (modeled.TypeName != type)
            {
                unsupported++;
                return;
            }
            if (attachSelectedSubject)
            {
                FhirR4.AssignSubjectIfMissing(modeled, subjectId.ToString("N"));
                raw = FhirJsonSerializer.Default.SerializeToString(modeled);
                using var canonical = JsonDocument.Parse(raw);
                resource = canonical.RootElement.Clone();
            }
            var validation = FhirR4.Validate(modeled);
            if (!validation.Success)
                warnings.Add(
                    $"FHIR R4 validation reported {validation.Errors} errors and {validation.Warnings} warnings for a {type} resource. The imported record was retained."
                );
            var hash = Convert
                .ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
            var classified = FhirFields.ClassifySensitivity(
                type,
                resource,
                sensitiveHint ? Sensitivity.Sensitive : Sensitivity.Standard
            );
            holdsSensitive |= classified == Sensitivity.Sensitive;
            if (
                !seen.Add(hash)
                || await db.Resources.AnyAsync(r =>
                    r.SubjectId == subjectId && r.ContentHash == hash
                )
            )
            {
                var copies = await db
                    .Resources.Where(r => r.SubjectId == subjectId && r.ContentHash == hash)
                    .ToListAsync();
                if (
                    baseSensitivity == Sensitivity.Sensitive
                    || classified == Sensitivity.Sensitive
                )
                {
                    foreach (var copy in copies)
                        await RaiseAllVersionsAsync(db, copy);
                    await db.SaveChangesAsync();
                }
                // A stored copy may have been marked sensitive by hand or by its provider.
                holdsSensitive |= copies.Any(r => r.Sensitivity == Sensitivity.Sensitive);
                skipped++;
                return;
            }

            var fhirId =
                resource.TryGetProperty("id", out var idEl)
                && idEl.ValueKind == JsonValueKind.String
                && idEl.GetString() is { Length: > 0 } s
                    ? s
                    : "h-" + hash[..16];
            var (system, code, display) = FhirFields.Coding(resource, type);
            var sensitivity = classified;
            var current = await db.Resources.FirstOrDefaultAsync(r =>
                r.SubjectId == subjectId
                && r.ProviderId == provider.Id
                && r.FhirId == fhirId
                && r.IsCurrent
                && r.ResourceType == type
            );
            var version = 1;
            var isUpdate = false;
            var effectiveAt = FhirFields.Effective(resource, type);
            if (current is not null)
            {
                version = Supersede(current, DateTimeOffset.UtcNow);
                sensitivity = Sensitivity.Max(sensitivity, current.Sensitivity);
                isUpdate = true;
            }

            var healthResource = new HealthResource
            {
                SubjectId = subjectId,
                ResourceType = type,
                FhirId = fhirId,
                Version = version,
                Resource = raw,
                EffectiveAt = effectiveAt,
                CodeSystem = system,
                Code = code,
                Display = display,
                Sensitivity = Sensitivity.Max(baseSensitivity, sensitivity),
                ProviderId = provider.Id,
                SourceKind = "provider",
                SourceType = sourceKind,
                AssertedAt = doc.ImportedAt,
                SourceDocumentId = doc.Id,
                IngestRunId = run.Id,
                SourceRecordId = fhirId,
                ContentHash = hash,
                MappingVersion = MapperVersion,
            };
            var effectiveFactKey =
                type == "Observation" && effectiveAt is { } observationTime
                    ? observationTime.UtcDateTime.ToString(
                        "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'",
                        CultureInfo.InvariantCulture
                    )
                    : effectiveAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            var factKey = string.Join(
                '|',
                type,
                system ?? "",
                code ?? display ?? "",
                effectiveFactKey
            );
            var claimSource = ProviderIdentities.ClaimSource(sourceKind, provider.Id, fhirId);
            if (type is not ("Provenance" or "List" or "DocumentReference"))
            {
                if (current?.FactClaimId is { } previousClaimId)
                {
                    var previousClaim = await claimDb.FactClaims.FirstOrDefaultAsync(c =>
                        c.Id == previousClaimId
                    );
                    if (previousClaim is { IsEffective: true } && previousClaim.FactKey != factKey)
                        await FactClaims.StopClaimAsync(
                            claimDb,
                            previousClaim.Id,
                            $"provider-update:{provider.Id}:{fhirId}:{run.Id}"
                        );
                }
                var assertion = await FactClaims.AssertAsync(
                    claimDb,
                    subjectId,
                    "health",
                    factKey,
                    FactClaims.NormalizeHealthValue(raw),
                    sourceKind,
                    claimSource,
                    assertedAt: doc.ImportedAt,
                    sourceDocumentId: doc.Id
                );
                var replayedResource = await db.Resources.FirstOrDefaultAsync(r =>
                    r.FactClaimId == assertion.Claim.Id
                );
                if (replayedResource is null)
                {
                    healthResource.FactClaimId = assertion.Claim.Id;
                }
                else
                {
                    replayedResource.Resource = healthResource.Resource;
                    replayedResource.EffectiveAt = healthResource.EffectiveAt;
                    replayedResource.CodeSystem = healthResource.CodeSystem;
                    replayedResource.Code = healthResource.Code;
                    replayedResource.Display = healthResource.Display;
                    replayedResource.Sensitivity = Sensitivity.Max(
                        replayedResource.Sensitivity,
                        healthResource.Sensitivity
                    );
                    replayedResource.AssertedAt = healthResource.AssertedAt;
                    replayedResource.SourceType = healthResource.SourceType;
                    replayedResource.SourceDocumentId = healthResource.SourceDocumentId;
                    replayedResource.IngestRunId = healthResource.IngestRunId;
                    replayedResource.SourceRecordId = healthResource.SourceRecordId;
                    replayedResource.ContentHash = healthResource.ContentHash;
                    replayedResource.MappingVersion = healthResource.MappingVersion;
                    replayedResource.ClaimStatus = "current";
                    replayedResource.IsCurrent = true;
                    replayedResource.SupersededAt = null;
                    replayedResource.Version =
                        current == replayedResource
                            ? version
                            : Math.Max(replayedResource.Version + 1, version);
                    healthResource = replayedResource;
                }
            }
            holdsSensitive |= healthResource.Sensitivity == Sensitivity.Sensitive;
            if (db.Entry(healthResource).State == EntityState.Detached)
                db.Resources.Add(healthResource);
            if (healthResource.Sensitivity == Sensitivity.Sensitive && type != "Provenance")
                await RaiseAllVersionsAsync(db, healthResource);
            await db.SaveChangesAsync();
            // Count only after the save succeeds, so a failed run reports what was actually kept.
            if (isUpdate)
                updated++;
            else
                added++;

            // A separate FHIR Provenance resource points at the exact source document and
            // resource version. The source payload above remains byte-for-byte unchanged.
            if (type is not ("Provenance" or "DocumentReference"))
            {
                var provenance = FhirR4.ProvenanceFor(
                    type,
                    fhirId,
                    doc.Id.ToString(),
                    hash,
                    doc.ImportedAt
                );
                using var parsed = JsonDocument.Parse(provenance);
                await Upsert(parsed.RootElement, "Provenance");
            }
        }

        try
        {
            if (file.Extension == ".json")
            {
                try
                {
                    using var json = JsonDocument.Parse(file.Bytes);
                    var rootEl = json.RootElement;
                    if (
                        rootEl.ValueKind == JsonValueKind.Object
                        && rootEl.TryGetProperty("resourceType", out var rt)
                        && rt.GetString() == "Bundle"
                    )
                    {
                        var patients = 0;
                        if (
                            rootEl.TryGetProperty("entry", out var entries)
                            && entries.ValueKind == JsonValueKind.Array
                        )
                        {
                            foreach (var entry in entries.EnumerateArray())
                            {
                                if (
                                    !entry.TryGetProperty("resource", out var res)
                                    || res.ValueKind != JsonValueKind.Object
                                    || !res.TryGetProperty("resourceType", out var t)
                                    || t.GetString() is not { Length: > 0 } type
                                )
                                {
                                    unsupported++;
                                    continue;
                                }
                                if (type == "Patient")
                                {
                                    patients++;
                                    unsupported++;
                                    continue;
                                }
                                if (!SupportedTypes.Contains(type))
                                {
                                    unsupported++;
                                    continue;
                                }
                                // Upsert deserializes and validates with Firely before storage.
                                await Upsert(res, type);
                            }
                        }
                        if (patients > 1)
                            warnings.Add(
                                $"The bundle contains {patients} Patient resources; everything was filed under the chosen person. Check that the file is for them."
                            );
                        if (unsupported > 0)
                            warnings.Add(
                                $"{unsupported} entries were not stored (Patient, practitioner, organization or other types outside the supported set)."
                            );
                    }
                    else
                        warnings.Add(
                            "The JSON file is not a FHIR Bundle, so it was kept as a document only."
                        );
                }
                catch (JsonException)
                {
                    warnings.Add("The file is not valid JSON, so it was kept as a document only.");
                }
            }
            else if (file.Extension == ".xml")
            {
                try
                {
                    if (CcdaConverter.IsClinicalDocument(file.Bytes))
                    {
                        var converted = CcdaConverter.Convert(file.Bytes);
                        // A restricted or sensitive document covers everything read from it.
                        if (converted.SensitiveDocument)
                            baseSensitivity = Sensitivity.Sensitive;
                        foreach (var r in converted.Resources)
                        {
                            using var parsed = JsonDocument.Parse(r.Json);
                            await Upsert(
                                parsed.RootElement.Clone(),
                                r.Type,
                                r.Sensitive,
                                attachSelectedSubject: true
                            );
                        }
                        unsupported += converted.SkippedEntries;
                        if (converted.SkippedEntries > 0)
                            warnings.Add(
                                $"{converted.SkippedEntries} entries (notes, care team, insurance, plan of treatment or unrecognised codes) were left in the source document."
                            );
                    }
                    else
                        warnings.Add(
                            "The XML file is not a C-CDA document, so it was kept as a document only."
                        );
                }
                catch (System.Xml.XmlException)
                {
                    warnings.Add("The file is not valid XML, so it was kept as a document only.");
                }
            }

            // A DocumentReference makes the original discoverable for every file type,
            // including a native FHIR Bundle. Its stable hash avoids duplicate rows.
            {
                var title = JsonSerializer.Serialize(file.FileName);
                var docRef =
                    $"{{\"resourceType\":\"DocumentReference\",\"id\":\"{doc.Id}\",\"status\":\"current\",\"description\":{title},\"date\":\"{DateTimeOffset.UtcNow:O}\",\"content\":[{{\"attachment\":{{\"contentType\":\"{file.ContentType}\",\"title\":{title}}}}}]}}";
                using var parsed = JsonDocument.Parse(docRef);
                await UpsertDocRef(parsed.RootElement.Clone());
            }

            async Task UpsertDocRef(JsonElement el)
            {
                var validation = FhirR4.Validate(FhirR4.Parse(el.GetRawText()));
                if (!validation.Success)
                    warnings.Add(
                        $"FHIR R4 validation reported {validation.Errors} errors and {validation.Warnings} warnings for a DocumentReference resource. The imported record was retained."
                    );
                var wholeFile = baseSensitivity == Sensitivity.Sensitive;
                if (wholeFile)
                {
                    // Everything already read from this file takes the file's tier.
                    var earlier = await db
                        .Resources.Where(r =>
                            r.SubjectId == subjectId
                            && r.SourceDocumentId == doc.Id
                            && r.Sensitivity == Sensitivity.Standard
                        )
                        .ToListAsync();
                    foreach (var record in earlier)
                        await RaiseAllVersionsAsync(db, record);
                    await db.SaveChangesAsync();
                }
                var stored = await db.Resources.FirstOrDefaultAsync(r =>
                    r.SubjectId == subjectId && r.ContentHash == docRefHash
                );
                if (stored is not null)
                {
                    if (holdsSensitive || wholeFile)
                    {
                        Raise(db, stored);
                        if (wholeFile)
                            LabelWholeFile(stored);
                        await db.SaveChangesAsync();
                    }
                    skipped++;
                    return;
                }
                var entry =
                    new HealthResource
                    {
                        SubjectId = subjectId,
                        ResourceType = "DocumentReference",
                        FhirId = doc.Id.ToString(),
                        Resource = el.GetRawText(),
                        EffectiveAt = DateTimeOffset.UtcNow,
                        Display = file.FileName,
                        Sensitivity =
                            holdsSensitive || wholeFile ? Sensitivity.Sensitive : baseSensitivity,
                        ProviderId = provider.Id,
                        SourceKind = "provider",
                        SourceType = sourceKind,
                        AssertedAt = doc.ImportedAt,
                        SourceDocumentId = doc.Id,
                        IngestRunId = run.Id,
                        SourceRecordId = doc.Id.ToString(),
                        ContentHash = docRefHash,
                        MappingVersion = MapperVersion,
                    };
                if (wholeFile)
                    LabelWholeFile(entry);
                db.Resources.Add(entry);
                await db.SaveChangesAsync();
                added++;
            }
        }
        catch (Exception ex)
        {
            // The run must not stay "running" forever. Records saved before the failure stay (a failed sync never erases the last good snapshot).
            await MarkRunFailedAsync(run.Id, added, updated, skipped, unsupported, warnings, ex);
            throw;
        }

        run.FinishedAt = DateTimeOffset.UtcNow;
        run.Outcome = "completed";
        run.Added = added;
        run.Updated = updated;
        run.Skipped = skipped;
        run.Unsupported = unsupported;
        run.Warnings = JsonSerializer.Serialize(warnings);
        db.ChangeLog.Add(
            new HealthChangeLogEntry
            {
                Action = "import",
                Kind = "ingest_run",
                RecordId = run.Id,
                SubjectId = subjectId,
                After = JsonSerializer.Serialize(
                    new
                    {
                        run.Id,
                        document = doc.Id,
                        file = file.FileName,
                        sha256 = file.Sha256,
                        added,
                        updated,
                        skipped,
                        unsupported,
                    }
                ),
                Actor = actor.Actor,
                Origin = actor.Origin,
                RequestId = actor.RequestId,
            }
        );
        await db.SaveChangesAsync();
        if (_files.EncryptionEnabled)
            File.Delete(file.SourcePath);
        else
            PendingFolder.MoveToProcessed(file);
        return new ImportResult(
            doc.Id,
            alreadyImported,
            run.Id,
            added,
            updated,
            skipped,
            unsupported,
            warnings
        );
    }
}

/// <summary>Field extraction from FHIR R4 JSON for the indexed columns. The full resource is always kept unchanged.</summary>
public static class FhirFields
{
    /// <summary>
    /// Says whether a resource was withdrawn: its status is entered-in-error, or its verification status is entered-in-error or
    /// refuted. Such a record states that something did not happen or is not true.
    /// </summary>
    /// <param name="resource">The root of the FHIR resource.</param>
    /// <returns>True when the resource must not be read as a fact.</returns>
    public static bool IsRetracted(JsonElement resource) =>
        Status(resource) == "entered-in-error"
        || Codes(resource, "verificationStatus").Any(code => code is "entered-in-error" or "refuted");

    /// <summary>Reads the codes of a CodeableConcept element, such as <c>clinicalStatus</c> or <c>verificationStatus</c>.</summary>
    /// <param name="resource">The root of the FHIR resource.</param>
    /// <param name="property">Name of the CodeableConcept element.</param>
    /// <returns>The codes in source order, empty when the element is absent or has no coded value.</returns>
    public static IEnumerable<string> Codes(JsonElement resource, string property)
    {
        if (
            !resource.TryGetProperty(property, out var concept)
            || concept.ValueKind != JsonValueKind.Object
            || !concept.TryGetProperty("coding", out var coding)
            || coding.ValueKind != JsonValueKind.Array
        )
            yield break;
        foreach (var entry in coding.EnumerateArray())
            if (
                entry.ValueKind == JsonValueKind.Object
                && entry.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
            )
                yield return code.GetString()!;
    }

    /// <summary>
    /// Says whether a resource records something that did not happen, by the FHIR R4 status value set of its type: a cancelled
    /// or missed appointment, a cancelled encounter or report, an immunization, procedure or medication administration that was
    /// not done, a cancelled observation, a medication not taken, a prescription that was cancelled, never issued (draft) or that forbids the medication, or a document marked
    /// entered in error. Planned, proposed, on-hold and stopped records are kept; their status says what they are.
    /// </summary>
    /// <param name="resourceType">FHIR resource type.</param>
    /// <param name="resource">The root of the FHIR resource.</param>
    /// <returns>True when the resource must not be read as something that happened.</returns>
    public static bool DidNotHappen(string resourceType, JsonElement resource)
    {
        var status = Status(resource);
        return resourceType switch
        {
            "Appointment" => status is "cancelled" or "noshow",
            "Encounter" or "DiagnosticReport" or "Observation" => status is "cancelled",
            "Immunization" or "Procedure" => status is "not-done",
            "MedicationStatement" => status is "not-taken",
            "MedicationAdministration" => status is "not-done",
            "MedicationRequest" => status is "cancelled" or "draft"
                || resource.TryGetProperty("doNotPerform", out var forbidden)
                    && forbidden.ValueKind == JsonValueKind.True,
            "DocumentReference" => resource.TryGetProperty("docStatus", out var document)
                && document.ValueKind == JsonValueKind.String
                && document.GetString() == "entered-in-error",
            _ => false,
        };
    }

    /// <summary>Reads the resource's own FHIR <c>status</c> code.</summary>
    /// <param name="resource">The root of the FHIR resource.</param>
    /// <returns>The status code, or null when the resource has none.</returns>
    public static string? Status(JsonElement resource) =>
        resource.TryGetProperty("status", out var status)
        && status.ValueKind == JsonValueKind.String
            ? status.GetString()
            : null;

    /// <summary>Returns the strongest sensitivity required by a hint and the resource's content.</summary>
    /// <param name="type">FHIR resource type.</param>
    /// <param name="resource">The root of the FHIR resource.</param>
    /// <param name="minimum">Existing, requested or provider-imposed sensitivity tier.</param>
    /// <returns>The stronger of the supplied tier and <see cref="SensitivityRules">automatic classification</see>.</returns>
    public static string ClassifySensitivity(
        string type,
        JsonElement resource,
        string minimum = Sensitivity.Standard
    ) =>
        Sensitivity.Max(
            minimum,
            SensitivityRules.IsSensitive(type, resource)
                ? Sensitivity.Sensitive
                : Sensitivity.Standard
        );

    /// <summary>The main code of a FHIR resource.</summary>
    /// <param name="r">The resource's JSON.</param>
    /// <param name="type">The resource type.</param>
    /// <returns>The code system, code and readable name, each null when absent.</returns>
    public static (string? System, string? Code, string? Display) Coding(JsonElement r, string type)
    {
        var path = type switch
        {
            "MedicationRequest" or "MedicationStatement" or "MedicationAdministration" =>
                "medicationCodeableConcept",
            "Immunization" => "vaccineCode",
            "Encounter" or "Coverage" or "ExplanationOfBenefit" => "type",
            "Appointment" => "serviceType",
            _ => "code",
        };
        if (!r.TryGetProperty(path, out var concept))
        {
            // A medication order from a live feed often names the medication by reference instead of an inline code; keep its display name.
            if (
                path == "medicationCodeableConcept"
                && r.TryGetProperty("medicationReference", out var reference)
                && reference.ValueKind == JsonValueKind.Object
                && reference.TryGetProperty("display", out var display)
                && display.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(display.GetString())
            )
                return (null, null, display.GetString());
            return (null, null, null);
        }
        if (concept.ValueKind == JsonValueKind.Array)
            concept = concept.GetArrayLength() > 0 ? concept[0] : default;
        if (concept.ValueKind != JsonValueKind.Object)
            return (null, null, null);
        string? text =
            concept.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString()
                : null;
        if (
            concept.TryGetProperty("coding", out var codings)
            && codings.ValueKind == JsonValueKind.Array
            && codings.GetArrayLength() > 0
        )
        {
            var c = codings[0];
            string? Get(string n) =>
                c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()
                    : null;
            return (Get("system"), Get("code"), text ?? Get("display"));
        }
        return (null, null, text);
    }

    /// <summary>The clinical date of a FHIR resource.</summary>
    /// <param name="r">The resource's JSON.</param>
    /// <param name="type">The resource type.</param>
    /// <returns>The date, or null when the resource has none that can be read.</returns>
    public static DateTimeOffset? Effective(JsonElement r, string type)
    {
        string[] names = type switch
        {
            "Observation" => ["effectiveDateTime", "effectivePeriod", "issued"],
            "Condition" => ["onsetDateTime", "recordedDate"],
            "AllergyIntolerance" => ["onsetDateTime", "recordedDate"],
            "MedicationRequest" => ["authoredOn"],
            "MedicationStatement" => ["effectiveDateTime", "effectivePeriod", "dateAsserted"],
            "MedicationAdministration" => ["effectiveDateTime", "effectivePeriod"],
            "Immunization" => ["occurrenceDateTime", "recorded"],
            "Encounter" => ["period"],
            "Procedure" => ["performedDateTime", "performedPeriod"],
            "ServiceRequest" => ["authoredOn"],
            "DiagnosticReport" => ["effectiveDateTime", "effectivePeriod", "issued"],
            "DocumentReference" or "List" => ["date"],
            "Appointment" => ["start", "created"],
            "Coverage" => ["period"],
            "ExplanationOfBenefit" => ["billablePeriod", "created"],
            _ => [],
        };
        foreach (var n in names)
        {
            if (!r.TryGetProperty(n, out var v))
                continue;
            if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("start", out var start))
                v = start;
            if (v.ValueKind == JsonValueKind.String && ParseFhirDate(v.GetString()) is { } d)
                return d;
        }
        return null;
    }

    /// <summary>Parses a FHIR date or date-time, including a year or year and month alone.</summary>
    /// <param name="s">The text to parse.</param>
    /// <returns>The date, or null when it cannot be parsed.</returns>
    public static DateTimeOffset? ParseFhirDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;
        if (s.Length == 4)
            s += "-01-01";
        else if (s.Length == 7)
            s += "-01";
        return DateTimeOffset.TryParse(
            s,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var d
        )
            ? d.ToUniversalTime()
            : null;
    }

    internal static readonly string[] MedicationTypes =
    [
        "MedicationStatement",
        "MedicationRequest",
        "MedicationAdministration",
    ];

    // Generic and brand names of drugs used mainly for mental health, ADHD, sleep and addiction. A starting point to
    // review, not a clinical classification: the match is on the medication's display text, so a drug missing here
    // stays standard. Hydroxyzine is included because it is commonly prescribed for anxiety.
    private static readonly string[] SensitiveMedications =
    [
        "citalopram",
        "escitalopram",
        "lexapro",
        "celexa",
        "sertraline",
        "zoloft",
        "fluoxetine",
        "prozac",
        "paroxetine",
        "paxil",
        "fluvoxamine",
        "venlafaxine",
        "effexor",
        "desvenlafaxine",
        "pristiq",
        "duloxetine",
        "cymbalta",
        "bupropion",
        "wellbutrin",
        "mirtazapine",
        "remeron",
        "trazodone",
        "vilazodone",
        "vortioxetine",
        "amitriptyline",
        "nortriptyline",
        "buspirone",
        "hydroxyzine",
        "atarax",
        "vistaril",
        "amphetamine",
        "adderall",
        "dextroamphetamine",
        "lisdexamfetamine",
        "vyvanse",
        "methylphenidate",
        "ritalin",
        "concerta",
        "atomoxetine",
        "strattera",
        "guanfacine",
        "lithium",
        "lamotrigine",
        "lamictal",
        "quetiapine",
        "seroquel",
        "aripiprazole",
        "abilify",
        "olanzapine",
        "zyprexa",
        "risperidone",
        "risperdal",
        "ziprasidone",
        "lurasidone",
        "latuda",
        "clozapine",
        "haloperidol",
        "alprazolam",
        "xanax",
        "lorazepam",
        "ativan",
        "clonazepam",
        "klonopin",
        "diazepam",
        "valium",
        "zolpidem",
        "ambien",
        "eszopiclone",
        "lunesta",
        "naltrexone",
        "buprenorphine",
        "suboxone",
        "disulfiram",
        "acamprosate",
        "methadone",
        "methadose",
        // HIV treatment and prevention (WHO ATC J05A). Ritonavir alone is left out: it is also part of a COVID treatment.
        "abacavir",
        "atazanavir",
        "bictegravir",
        "cabotegravir",
        "darunavir",
        "dolutegravir",
        "doravirine",
        "efavirenz",
        "elvitegravir",
        "emtricitabine",
        "enfuvirtide",
        "etravirine",
        "fosamprenavir",
        "fostemsavir",
        "ibalizumab",
        "lamivudine",
        "lenacapavir",
        "lopinavir",
        "maraviroc",
        "nevirapine",
        "raltegravir",
        "rilpivirine",
        "tenofovir",
        "tipranavir",
        "zidovudine",
        "apretude",
        "atripla",
        "biktarvy",
        "cabenuva",
        "complera",
        "descovy",
        "dovato",
        "genvoya",
        "isentress",
        "juluca",
        "odefsey",
        "prezista",
        "stribild",
        "sunlenca",
        "symtuza",
        "tivicay",
        "triumeq",
        "truvada",
        // Contraceptives (WHO ATC G03A).
        "ethinyl estradiol",
        "levonorgestrel",
        "norethindrone",
        "norgestimate",
        "norelgestromin",
        "desogestrel",
        "etonogestrel",
        "drospirenone",
        "medroxyprogesterone",
        "ulipristal",
        "depo-provera",
        "nexplanon",
        "mirena",
        "nuvaring",
    ];

    /// <summary>Whether a medication resource's name suggests it should be treated as sensitive.</summary>
    /// <param name="type">The resource type.</param>
    /// <param name="display">The medication's name.</param>
    /// <returns>Whether it matches a sensitive medication.</returns>
    public static bool LooksSensitiveMedication(string type, string? display) =>
        MedicationTypes.Contains(type)
        && display is { Length: > 0 }
        && SensitiveMedications.Any(m => display.Contains(m, StringComparison.OrdinalIgnoreCase));
}
