using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Serilog;

namespace Sailfold.Lens.Health.Services;

/// <summary>How much a deletion removes, per category. It holds no record content.</summary>
/// <param name="Records">Health record versions.</param>
/// <param name="FactClaims">Sourced health claims.</param>
/// <param name="Conflicts">Claim conflicts.</param>
/// <param name="Documents">Imported documents.</param>
/// <param name="StoredFiles">Stored files, including leftover import copies.</param>
/// <param name="ImportRuns">Import history entries.</param>
/// <param name="Connections">Live-feed connections and their saved sign-ins.</param>
/// <param name="Reminders">Health reminders.</param>
/// <param name="Shares">Health shares of the person's records.</param>
/// <param name="Providers">Providers that only this person used.</param>
/// <param name="LogEntriesBlanked">Change-log entries and share notes whose content is removed.</param>
/// <param name="Attachments">Photos and videos attached to the person's health records.</param>
public sealed record HealthDataCounts(
    int Records,
    int FactClaims,
    int Conflicts,
    int Documents,
    int StoredFiles,
    int ImportRuns,
    int Connections,
    int Reminders,
    int Shares,
    int Providers,
    int LogEntriesBlanked,
    int Attachments = 0
)
{
    /// <summary>Gets whether anything is left to delete.</summary>
    public bool Any =>
        Records
            + FactClaims
            + Conflicts
            + Documents
            + StoredFiles
            + ImportRuns
            + Connections
            + Reminders
            + Shares
            + Providers
            + LogEntriesBlanked
            + Attachments
        > 0;
}

/// <summary>What a deletion would remove, before anything is changed.</summary>
/// <param name="SubjectId">The person.</param>
/// <param name="Person">The person's display name.</param>
/// <param name="Counts">What would be removed.</param>
/// <param name="CallRecordingsKept">Call recordings about the person, which this deletion leaves in place.</param>
/// <param name="FilesAwaitingRemoval">Files and saved sign-ins an earlier deletion has not removed yet.</param>
/// <param name="Code">Binds a confirmation to exactly what was previewed.</param>
public sealed record HealthDataPreview(
    Guid SubjectId,
    string Person,
    HealthDataCounts Counts,
    int CallRecordingsKept,
    int FilesAwaitingRemoval,
    string Code
);

/// <summary>The outcome of a confirmed deletion.</summary>
/// <param name="Complete">True when nothing of the person's data is left; false when the records are deleted but files or saved sign-ins remain.</param>
/// <param name="Counts">What this call removed from the database.</param>
/// <param name="FilesAwaitingRemoval">Files and saved sign-ins still to be removed.</param>
/// <param name="Message">A plain statement of which state the data is in and what to do next.</param>
public sealed record HealthDataDeletionResult(
    bool Complete,
    HealthDataCounts Counts,
    int FilesAwaitingRemoval,
    string Message
);

/// <summary>
/// Deletes everything the Health Lens stores about one person (ADR-0011). Only that person or their active guardian may do it.
/// The database changes happen in one transaction: they all commit or none do. Stored files and saved portal sign-ins cannot take
/// part in that transaction, so they are checked first, listed in the same transaction and removed after it commits; anything that
/// could not be removed stays listed and is retried by the next call. See <see cref="HealthDataDeletionCoverage">the table list</see>.
/// </summary>
/// <param name="healthFactory">The Health Lens database.</param>
/// <param name="coreFactory">The core database.</param>
/// <param name="attachmentRoot">The attachment folder.</param>
/// <param name="access">Health authorization and the access log.</param>
/// <param name="documentRoot">The document store root.</param>
/// <param name="tokens">Where saved portal sign-ins live.</param>
/// <param name="gate">Keeps a portal sync from running while data is deleted.</param>
public sealed class HealthDataDeletionService(
    IDbContextFactory<HealthDbContext> healthFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    string attachmentRoot,
    AccessService access,
    string documentRoot,
    IRefreshTokenStore tokens,
    HealthSyncGate gate
)
{
    /// <summary>The tool name used in the access log.</summary>
    public const string ToolName = "delete_health_data";

    /// <summary>What is kept after a deletion, and why, in plain words.</summary>
    public const string KeptStatement =
        "Kept: the access and change logs (who, when, what kind and how many, with record content removed), so there is a history of who did what. "
        + "Existing backups are not edited: database backups age out on the normal rotation (by default 14 local copies and 30 days off-site, plus one monthly off-site copy kept for 12 months), "
        + "but document files and attached photos and videos already copied off-site are not removed automatically and stay there, encrypted, until the household owner deletes them. "
        + "Also kept: the person's name and sign-in, call recordings (delete them with delete_call_recording), goals and habits, weather locations (remove them with remove_weather_location), records about other people, "
        + "anything already sent to an AI service or exported, and the patient portal's own records.";

    private const string Intact = "Nothing was deleted and the data is fully intact.";
    private const string FileKind = "file";
    private const string SecretKind = "secret";
    private const string AttachmentKind = "attachment";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Leftover(string Kind, string Value, string? Sha256 = null);

    private sealed record Plan(
        List<Guid> Resources,
        List<Guid> Claims,
        List<Guid> Conflicts,
        List<SourceDocument> Documents,
        List<Guid> Runs,
        List<HealthConnection> Connections,
        List<Guid> Reminders,
        List<AccessGrant> Grants,
        List<Guid> Providers,
        List<Guid> LogEntries,
        List<Guid> ShareNotes,
        List<Leftover> Files,
        List<Leftover> Secrets,
        List<Attachment> Attached
    )
    {
        public HealthDataCounts Counts =>
            new(
                Resources.Count,
                Claims.Count,
                Conflicts.Count,
                Documents.Count,
                Files.Count,
                Runs.Count,
                Connections.Count,
                Reminders.Count,
                Grants.Count,
                Providers.Count,
                LogEntries.Count + ShareNotes.Count,
                Attached.Count
            );

        public string Code(Guid subject)
        {
            var ids = Resources
                .Concat(Claims)
                .Concat(Conflicts)
                .Concat(Documents.Select(d => d.Id))
                .Concat(Runs)
                .Concat(Connections.Select(c => c.Id))
                .Concat(Reminders)
                .Concat(Grants.Select(g => g.Id))
                .Concat(Providers)
                .Concat(LogEntries)
                .Concat(ShareNotes)
                .Concat(Attached.Select(a => a.Id))
                .Order()
                .Select(id => id.ToString("N"))
                .Concat(Files.Select(f => f.Value).Order(StringComparer.Ordinal));
            var text = subject.ToString("N") + "|" + string.Join('|', ids);
            return PreviewCode.Of(text);
        }
    }

    /// <summary>Counts what a deletion would remove, changing nothing.</summary>
    /// <param name="subjectId">The person whose data would be deleted.</param>
    /// <returns>The counts and the confirmation code.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not that person or their active guardian.</exception>
    /// <exception cref="ToolException">There is no person with that id.</exception>
    public async Task<HealthDataPreview> PreviewAsync(Guid subjectId)
    {
        var (_, person) = await AuthorizeAsync(subjectId);
        await using var db = await healthFactory.CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead
        );
        await using var core = await JoinAsync(db, transaction);
        var plan = await PlanAsync(db, core, subjectId);
        return new HealthDataPreview(
            subjectId,
            person,
            plan.Counts,
            await core.CallRecordings.CountAsync(r => r.SubjectId == subjectId),
            (await PendingAsync(db, subjectId)).Count,
            plan.Code(subjectId)
        );
    }

    /// <summary>Deletes the previewed data, or finishes an earlier deletion's file removal. Safe to call again.</summary>
    /// <param name="subjectId">The person whose data is deleted.</param>
    /// <param name="code">The code from <see cref="PreviewAsync">PreviewAsync</see>.</param>
    /// <returns>Which state the data is now in.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not that person or their active guardian.</exception>
    /// <exception cref="ToolException">Nothing was deleted: the code is stale, a sync is running, a stored file cannot be removed or the database refused.</exception>
    public async Task<HealthDataDeletionResult> DeleteAsync(Guid subjectId, string? code)
    {
        var (caller, _) = await AuthorizeAsync(subjectId);
        using var syncing = await gate.TryEnterAsync(TimeSpan.FromSeconds(5))
            ?? throw new ToolException(
                $"{Intact} A health portal sync is running and would add records while they are being deleted. Wait a minute and retry."
            );
        var counts = await DeleteRowsAsync(caller, subjectId, code);
        int waiting;
        string? cause;
        try
        {
            (waiting, cause) = await RemoveLeftoversAsync(subjectId);
        }
        catch (Exception ex)
        {
            Log.Error(
                ex,
                "Removing files after deleting health data for {Subject} failed",
                subjectId
            );
            return new HealthDataDeletionResult(
                false,
                counts,
                -1,
                $"The records are deleted and cannot be restored from here, but removing stored files and saved sign-ins stopped ({ex.GetType().Name}). The deletion is NOT complete. Call {ToolName} again with confirm=true to finish; the server log has the detail."
            );
        }
        if (waiting > 0)
            return new HealthDataDeletionResult(
                false,
                counts,
                waiting,
                $"The records are deleted and cannot be restored from here, but {waiting} stored file(s) or saved sign-in(s) could not be removed: {cause} The deletion is NOT complete. Fix the cause and call {ToolName} again with confirm=true to finish. {KeptStatement}"
            );
        return new HealthDataDeletionResult(
            true,
            counts,
            0,
            (
                counts.Any
                    ? "The person's Health Lens data is fully deleted. "
                    : "No Health Lens data is stored for this person; nothing is left to delete. "
            ) + KeptStatement
        );
    }

    private async Task<(Caller Caller, string Person)> AuthorizeAsync(Guid subjectId)
    {
        var caller = await access.GetCallerAsync();
        await using var db = await healthFactory.CreateDbContextAsync();
        var person = await db
            .DataSubjects.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == subjectId && s.Kind == DataSubjectKind.Person);
        await db.Database.OpenConnectionAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await using var core = await JoinAsync(db, transaction);
        if (
            person is null
            || caller.PersonId is not { } me
            || !await HouseholdAccess.CanManageAsync(core, me, subjectId)
        )
        {
            await access.LogAsync(caller, person?.Id, ToolName, "denied", 0);
            throw new UnauthorizedAccessException(
                "Only a person, or their active guardian, can delete that person's health data. A share does not allow it. Nothing was changed."
            );
        }
        return (caller, person.DisplayName);
    }

    private static async Task<CoreDbContext> JoinAsync(
        HealthDbContext db,
        IDbContextTransaction transaction
    )
    {
        var core = new CoreDbContext(
            new DbContextOptionsBuilder<CoreDbContext>()
                .UseNpgsql(db.Database.GetDbConnection())
                .Options
        );
        await core.Database.UseTransactionAsync(transaction.GetDbTransaction());
        return core;
    }

    private async Task<HealthDataCounts> DeleteRowsAsync(
        Caller caller,
        Guid subjectId,
        string? code
    )
    {
        var deletion = Guid.NewGuid();
        var committing = false;
        try
        {
            await using var db = await healthFactory.CreateDbContextAsync();
            await db.Database.OpenConnectionAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await using var core = await JoinAsync(db, transaction);
            var household = await core.Households.Select(h => h.Id).FirstAsync();
            // The same lock Health Connect uploads take, then block other writers until this commits.
            var lockKey = $"guardian-eye:tracker:{household:N}";
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '10s'");
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))"
            );
            await db.Database.ExecuteSqlRawAsync(
                "LOCK TABLE health.resource, health.ingest_run, health.health_connection, health.provider, core.source_document, core.care_reminder, core.fact_claim, core.fact_conflict, core.access_grant, core.attachment IN SHARE ROW EXCLUSIVE MODE"
            );

            var plan = await PlanAsync(db, core, subjectId);
            var counts = plan.Counts;
            if (!counts.Any)
                return counts;
            if (!PreviewCode.Matches(code, plan.Code(subjectId)))
                throw new ToolException(
                    $"{Intact} The confirmation code is missing or no longer matches: the data changed since the preview, or there was no preview. Preview again, show the new counts and confirm with the new code."
                );
            foreach (var file in plan.Files)
                DocumentFiles.EnsureRemovable(
                    DocumentFiles.ResolveStoredPath(documentRoot, file.Value)
                );
            if (plan.Attached.Count > 0 && !Directory.Exists(attachmentRoot))
                throw new ToolException(
                    $"{Intact} Attached photos or videos would be removed, but the attachment folder does not exist. Set {AttachmentStore.RootKey} to the folder they are stored in, then retry."
                );
            foreach (var file in plan.Attached)
                DocumentFiles.EnsureRemovable(
                    DocumentFiles.ResolveStoredPath(attachmentRoot, file.StoragePath)
                );

            await core.FactConflicts.Where(c => plan.Conflicts.Contains(c.Id)).ExecuteDeleteAsync();
            await core
                .FactClaims.Where(c => plan.Claims.Contains(c.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.SupersedesId, (Guid?)null));
            await core.FactClaims.Where(c => plan.Claims.Contains(c.Id)).ExecuteDeleteAsync();
            await core.CareReminders.Where(r => plan.Reminders.Contains(r.Id)).ExecuteDeleteAsync();
            await db.Resources.Where(r => plan.Resources.Contains(r.Id)).ExecuteDeleteAsync();
            await db.IngestRuns.Where(r => plan.Runs.Contains(r.Id)).ExecuteDeleteAsync();
            var connections = plan.Connections.Select(c => c.Id).ToList();
            await db.HealthConnections.Where(c => connections.Contains(c.Id)).ExecuteDeleteAsync();
            var documents = plan.Documents.Select(d => d.Id).ToList();
            await db.SourceDocuments.Where(d => documents.Contains(d.Id)).ExecuteDeleteAsync();
            await db.Providers.Where(p => plan.Providers.Contains(p.Id)).ExecuteDeleteAsync();
            var me = caller.PersonId!.Value;
            foreach (var attached in plan.Attached)
            {
                core.Attachments.Remove(attached);
                core.AttachmentAudit.Add(
                    new AttachmentAuditEntry
                    {
                        HouseholdId = attached.HouseholdId,
                        AttachmentId = attached.Id,
                        SubjectId = subjectId,
                        Action = "removed",
                        Sha256 = attached.Sha256,
                        CallerPersonId = me,
                        Actor = caller.Login,
                        Origin = AuditContext.Current.Origin,
                        RequestId = AuditContext.Current.RequestId,
                    }
                );
            }
            foreach (var grant in plan.Grants)
            {
                grant.Note = null;
                AccessService.RecordGrantEvent(core, grant, "deleted", me);
                core.AccessGrants.Remove(grant);
            }
            await core.SaveChangesAsync();
            await db.Database.ExecuteSqlAsync(
                $"SELECT health.blank_deleted_person_log_content({subjectId})"
            );

            var summary = JsonSerializer.Serialize(counts, Json);
            var audit = AuditContext.Current;
            db.ChangeLog.Add(
                new HealthChangeLogEntry
                {
                    Action = "delete",
                    Kind = "health_data",
                    RecordId = deletion,
                    SubjectId = subjectId,
                    After = summary,
                    Actor = audit.Actor,
                    Origin = audit.Origin,
                    RequestId = audit.RequestId,
                }
            );
            db.DataDeletions.Add(
                new HealthDataDeletion
                {
                    Id = deletion,
                    HouseholdId = household,
                    SubjectId = subjectId,
                    RequestedBy = me,
                    Counts = summary,
                    Pending = JsonSerializer.Serialize(
                        plan.Files.Concat(plan.Secrets)
                            .Concat(
                                plan.Attached.Select(a => new Leftover(AttachmentKind, a.StoragePath, a.Sha256))
                                    .Distinct()
                            ),
                        Json
                    ),
                }
            );
            await db.SaveChangesAsync();
            await HouseholdAccess.WriteAccessLogAsync(
                core,
                new HouseholdCaller(caller.Login, caller.PersonId, caller.Name),
                subjectId,
                AccessService.Domain,
                ToolName,
                "allowed",
                counts.Records
            );
            committing = true;
            await transaction.CommitAsync();
            Log.Information(
                "Deleted health data for {Subject} (deletion {Deletion})",
                subjectId,
                deletion
            );
            return counts;
        }
        catch (ToolException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error(
                ex,
                "Deleting health data for {Subject} failed (deletion {Deletion})",
                subjectId,
                deletion
            );
            if (committing)
                return await ResolveUnknownCommitAsync(deletion, ex);
            var cause = ex is DocumentFileException ? ex.Message : $"{ex.GetType().Name}.";
            throw new ToolException(
                $"{Intact} The deletion was rolled back. Cause: {cause} Retry; if it keeps failing, give the household administrator the time of the call and ask them to read the server log. A permission error there means scripts/install-gateway-service.ps1 has to be run again.",
                ex
            );
        }
    }

    /// <summary>A commit that threw may still have happened, so the database is asked before the caller is told anything.</summary>
    private async Task<HealthDataCounts> ResolveUnknownCommitAsync(Guid deletion, Exception failure)
    {
        HealthDataDeletion? saved;
        try
        {
            await using var db = await healthFactory.CreateDbContextAsync();
            saved = await db
                .DataDeletions.AsNoTracking()
                .SingleOrDefaultAsync(d => d.Id == deletion);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not check whether deletion {Deletion} committed", deletion);
            throw new ToolException(
                $"The database connection failed while the deletion was being committed ({failure.GetType().Name}), so it is not yet known whether the data is fully intact or the records are fully deleted (it cannot be in between). Check that the database is running, then preview again to see which.",
                failure
            );
        }
        return saved is null
            ? throw new ToolException(
                $"{Intact} The database did not commit the deletion ({failure.GetType().Name}). Retry.",
                failure
            )
            : JsonSerializer.Deserialize<HealthDataCounts>(saved.Counts, Json)!;
    }

    private async Task<Plan> PlanAsync(HealthDbContext db, CoreDbContext core, Guid subject)
    {
        var resources = await db
            .Resources.Where(r => r.SubjectId == subject)
            .Select(r => r.Id)
            .ToListAsync();
        var documents = await db
            .SourceDocuments.AsNoTracking()
            .Where(d => d.SubjectId == subject && d.Domain == AccessService.Domain)
            .ToListAsync();
        var runs = await db
            .IngestRuns.AsNoTracking()
            .Where(r => r.SubjectId == subject)
            .Select(r => new { r.Id, r.ProviderId })
            .ToListAsync();
        var connections = await db
            .HealthConnections.AsNoTracking()
            .Where(c => c.SubjectId == subject)
            .ToListAsync();
        var used = await db
            .Resources.Where(r => r.SubjectId == subject && r.ProviderId != null)
            .Select(r => r.ProviderId!.Value)
            .Distinct()
            .ToListAsync();
        used = used.Concat(runs.Where(r => r.ProviderId != null).Select(r => r.ProviderId!.Value))
            .Concat(connections.Select(c => c.ProviderId))
            .Distinct()
            .ToList();
        var providers = await db
            .Providers.Where(p =>
                used.Contains(p.Id)
                && !db.Resources.Any(r => r.ProviderId == p.Id && r.SubjectId != subject)
                && !db.IngestRuns.Any(r => r.ProviderId == p.Id && r.SubjectId != subject)
                && !db.HealthConnections.Any(c => c.ProviderId == p.Id && c.SubjectId != subject)
            )
            .Select(p => p.Id)
            .ToListAsync();
        var files = documents
            .Select(d => new Leftover(FileKind, d.StoragePath))
            .Concat(await ImportCopiesAsync(documents))
            .ToList();
        return new Plan(
            resources,
            await core
                .FactClaims.Where(c => c.SubjectId == subject && c.Lens == AccessService.Domain)
                .Select(c => c.Id)
                .ToListAsync(),
            await core
                .FactConflicts.Where(c => c.SubjectId == subject && c.Lens == AccessService.Domain)
                .Select(c => c.Id)
                .ToListAsync(),
            documents,
            runs.Select(r => r.Id).ToList(),
            connections,
            await core
                .CareReminders.Where(r =>
                    r.SubjectId == subject && r.Domain == AccessService.Domain
                )
                .Select(r => r.Id)
                .ToListAsync(),
            await core
                .AccessGrants.Where(g => g.SubjectId == subject && g.Domain == AccessService.Domain)
                .ToListAsync(),
            providers,
            await db
                .ChangeLog.Where(c =>
                    c.SubjectId == subject
                    && c.Kind != "health_data"
                    && (c.Before != null || c.After != null)
                )
                .Select(c => c.Id)
                .ToListAsync(),
            await core
                .GrantEvents.Where(e =>
                    e.SubjectId == subject && e.Domain == AccessService.Domain && e.Note != null
                )
                .Select(e => e.Id)
                .ToListAsync(),
            files,
            connections
                .Select(c => new Leftover(SecretKind, c.RefreshTokenSecretId))
                .Distinct()
                .ToList(),
            await core
                .Attachments.Where(a => a.SubjectId == subject && a.Domain == AttachmentStore.HealthDomain)
                .ToListAsync()
        );
    }

    /// <summary>Finds unencrypted copies an import left in the Pending or Processed folders, by content hash.</summary>
    private async Task<List<Leftover>> ImportCopiesAsync(List<SourceDocument> documents)
    {
        var copies = new List<Leftover>();
        if (documents.Count == 0)
            return copies;
        var wanted = documents.Select(d => d.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sizes = documents.Select(d => d.SizeBytes).ToHashSet();
        foreach (var folder in new[] { "Pending", "Processed" })
        {
            var directory = new DirectoryInfo(Path.Combine(documentRoot, folder));
            if (!directory.Exists)
                continue;
            foreach (var file in directory.EnumerateFiles())
            {
                if (file.LinkTarget is not null || !sizes.Contains(file.Length))
                    continue;
                var hash = await HashAsync(file.FullName);
                if (wanted.Contains(hash))
                    copies.Add(new Leftover(FileKind, $"{folder}/{file.Name}", hash));
            }
        }
        return copies;
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }

    private static async Task<List<string>> PendingAsync(HealthDbContext db, Guid subject)
    {
        var rows = await db
            .DataDeletions.AsNoTracking()
            .Where(d => d.SubjectId == subject && d.CompletedAt == null)
            .Select(d => d.Pending)
            .ToListAsync();
        return rows.SelectMany(r =>
                JsonSerializer.Deserialize<List<Leftover>>(r, Json)!.Select(l => l.Value)
            )
            .ToList();
    }

    private async Task<(int Waiting, string? Cause)> RemoveLeftoversAsync(Guid subject)
    {
        await using var db = await healthFactory.CreateDbContextAsync();
        var rows = await db
            .DataDeletions.Where(d => d.SubjectId == subject && d.CompletedAt == null)
            .ToListAsync();
        var waiting = 0;
        string? cause = null;
        foreach (var row in rows)
        {
            var remaining = new List<Leftover>();
            // Saved sign-ins first: they are the ones that could still read the portal.
            foreach (
                var item in JsonSerializer
                    .Deserialize<List<Leftover>>(row.Pending, Json)!
                    .OrderByDescending(l => l.Kind, StringComparer.Ordinal)
            )
            {
                try
                {
                    await RemoveAsync(db, item);
                }
                catch (Exception ex)
                {
                    Log.Error(
                        ex,
                        "Deletion {Deletion} could not remove a {Kind}",
                        row.Id,
                        item.Kind
                    );
                    remaining.Add(item);
                    cause =
                        ex is DocumentFileException ? ex.Message
                        : item.Kind == AttachmentKind
                            ? $"an attached photo or video could not be removed ({ex.GetType().Name}); check the folder set by {AttachmentStore.RootKey} and its permissions."
                            : $"the saved sign-in could not be deleted from Secrets Manager ({ex.GetType().Name}); check that the server's Secrets Manager access token is set and may delete secrets.";
                }
            }
            row.Pending = JsonSerializer.Serialize(remaining, Json);
            if (remaining.Count == 0)
                row.CompletedAt = DateTimeOffset.UtcNow;
            waiting += remaining.Count;
            await db.SaveChangesAsync();
        }
        return (waiting, cause);
    }

    /// <summary>Destroys a saved sign-in. One that is already gone counts as destroyed.</summary>
    private async Task DestroySecretAsync(string secretId)
    {
        try
        {
            // Overwrite first: the token stops being usable even if this account may not delete secrets.
            await tokens.WriteAsync(secretId, "deleted", CancellationToken.None);
            await tokens.DeleteAsync(secretId, CancellationToken.None);
        }
        catch (InvalidOperationException ex)
            when (ex.Message.Contains("404", StringComparison.Ordinal))
        {
            Log.Information("A saved sign-in was already gone from Secrets Manager");
        }
    }

    /// <summary>Removes one file or saved sign-in, unless something stored since the deletion now uses it.</summary>
    private async Task RemoveAsync(HealthDbContext db, Leftover item)
    {
        if (item.Kind == SecretKind)
        {
            if (!await db.HealthConnections.AnyAsync(c => c.RefreshTokenSecretId == item.Value))
                await DestroySecretAsync(item.Value);
            return;
        }
        if (item.Kind == AttachmentKind)
        {
            // Without the folder the file cannot be told apart from one already removed.
            if (!Directory.Exists(attachmentRoot))
                throw new DirectoryNotFoundException("The attachment folder does not exist.");
            await using var core = await coreFactory.CreateDbContextAsync();
            await AttachmentStore.RemoveUnusedFileAsync(core, attachmentRoot, item.Value, item.Sha256!);
            return;
        }
        var path = DocumentFiles.ResolveStoredPath(documentRoot, item.Value);
        if (item.Sha256 is not null)
        {
            // An import copy: a different file may since have taken the same name.
            if (File.Exists(path) && await HashAsync(path) != item.Sha256)
                return;
        }
        else if (await db.SourceDocuments.AnyAsync(d => d.StoragePath == item.Value))
            return;
        DocumentFiles.Remove(path);
    }
}
