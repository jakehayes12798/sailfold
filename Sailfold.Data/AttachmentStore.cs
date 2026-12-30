using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using Sailfold.Core.Auditing;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>A record photos can be attached to, as the Lens that owns it describes it.</summary>
/// <param name="Domain">The owning Lens.</param>
/// <param name="RecordKind">The kind of record.</param>
/// <param name="RecordId">The record's id.</param>
/// <param name="SubjectId">The person or pet the record is about.</param>
public sealed record AttachmentTarget(string Domain, string RecordKind, Guid RecordId, Guid SubjectId);

/// <summary>
/// How a Lens lets photos be attached to its records. Implement and register it, and the shared store, upload route and tools work
/// for that Lens. The Lens decides access, so an attachment follows its record.
/// </summary>
public interface IAttachmentTargets
{
    /// <summary>The kinds of record this Lens accepts, unique across Lenses.</summary>
    IReadOnlyCollection<string> Kinds { get; }

    /// <summary>Finds a record the current caller may see.</summary>
    /// <param name="kind">One of <see cref="Kinds">Kinds</see>.</param>
    /// <param name="recordId">The record's id.</param>
    /// <returns>The record, or null when it does not exist or the caller may not see it. The two are not told apart.</returns>
    Task<AttachmentTarget?> FindAsync(string kind, Guid recordId);

    /// <summary>
    /// Says whose a record is even when the caller may not see it, so a refused change can be logged against that person.
    /// Never use it to decide access or put its result in an answer.
    /// </summary>
    /// <param name="kind">One of <see cref="Kinds">Kinds</see>.</param>
    /// <param name="recordId">The record's id.</param>
    /// <returns>The record, or null when it does not exist. Null by default, for records that belong to no one person.</returns>
    Task<AttachmentTarget?> DescribeForAccessLogAsync(string kind, Guid recordId) =>
        Task.FromResult<AttachmentTarget?>(null);

    /// <summary>Decides whether the current caller may add, caption or remove photos on a record they can see.</summary>
    /// <param name="target">A record <see cref="FindAsync">FindAsync</see> returned.</param>
    /// <returns>True by default: whoever sees the record may change its photos.</returns>
    Task<bool> CanChangeAsync(AttachmentTarget target) => Task.FromResult(true);

    /// <summary>Says whether a record of this kind holds only one photo, so that a new one replaces it.</summary>
    /// <param name="kind">One of <see cref="Kinds">Kinds</see>.</param>
    /// <returns>False by default.</returns>
    bool HoldsOne(string kind) => false;

    /// <summary>
    /// Maps any id a record goes by to the one its attachments are stored under, for records that get a new id when they are
    /// revised. This grants nothing: <see cref="FindAsync">FindAsync</see> still decides who sees them.
    /// </summary>
    /// <param name="recordId">A record id.</param>
    /// <returns>The stored id, or null when this Lens has no such revised record.</returns>
    Task<Guid?> StoredIdAsync(Guid recordId) => Task.FromResult<Guid?>(null);
}

/// <summary>What is said about an attachment, without its bytes or its storage path.</summary>
/// <param name="Id">The attachment's id.</param>
/// <param name="SubjectId">The person or pet.</param>
/// <param name="Kind">What it is attached to.</param>
/// <param name="RecordId">The id of that record.</param>
/// <param name="FileName">The uploaded file name.</param>
/// <param name="ContentType">The media type.</param>
/// <param name="SizeBytes">The file size.</param>
/// <param name="Caption">The caption, if any.</param>
/// <param name="AddedAt">When it was attached.</param>
public sealed record AttachmentDetails(
    Guid Id,
    Guid SubjectId,
    string Kind,
    Guid RecordId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string? Caption,
    DateTimeOffset AddedAt
);

/// <summary>The result of attaching a photo or video.</summary>
/// <param name="Attachment">The stored attachment.</param>
/// <param name="AlreadyAttached">True when the same photo was already on that record and nothing was added.</param>
public sealed record AttachmentAdded(AttachmentDetails Attachment, bool AlreadyAttached);

/// <summary>An attachment with its bytes.</summary>
/// <param name="Attachment">Its details.</param>
/// <param name="Bytes">The file exactly as uploaded, including any location it records.</param>
public sealed record AttachmentContent(AttachmentDetails Attachment, byte[] Bytes);

/// <summary>An attachment opened for serving.</summary>
/// <param name="Attachment">Its details.</param>
/// <param name="Content">The file exactly as uploaded, as a seekable stream. The caller disposes it.</param>
public sealed record AttachmentStream(AttachmentDetails Attachment, Stream Content);

/// <summary>A video received and encrypted but not yet attached. Disposing it removes the copy unless it was attached.</summary>
public sealed class StagedVideo : IDisposable
{
    internal StagedVideo(string path, string fileName, string contentType, string extension, SegmentedFile file)
    {
        Path = path;
        FileName = fileName;
        ContentType = contentType;
        Extension = extension;
        File = file;
    }

    internal string Path { get; }
    internal string FileName { get; }
    internal string ContentType { get; }
    internal string Extension { get; }
    internal SegmentedFile File { get; }

    /// <inheritdoc />
    public void Dispose() => System.IO.File.Delete(Path);
}

/// <summary>
/// The one place attached photos and videos are stored, listed, read and removed (ADR-0012). Copies are content-addressed and
/// always encrypted, in <c>photos/</c> and <c>videos/</c> under the configured attachment folder.
/// </summary>
/// <param name="coreFactory">The core database.</param>
/// <param name="targets">The Lenses that accept attachments.</param>
/// <param name="root">The attachment folder.</param>
/// <param name="files">The document codec; writes are refused unless it encrypts.</param>
/// <param name="maxVideoBytes">The largest video accepted; <see cref="MaxVideoBytes">MaxVideoBytes</see> except in tests.</param>
public sealed class AttachmentStore(
    IDbContextFactory<CoreDbContext> coreFactory,
    IEnumerable<IAttachmentTargets> targets,
    string root,
    DocumentFiles files,
    long maxVideoBytes = AttachmentStore.MaxVideoBytes
)
{
    /// <summary>The largest photo accepted.</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    /// <summary>The largest video accepted.</summary>
    public const long MaxVideoBytes = 500L * 1024 * 1024;

    /// <summary>The longest caption accepted.</summary>
    public const int MaxCaption = 500;

    /// <summary>The setting naming the attachment folder.</summary>
    public const string RootKey = "Sailfold:Attachments:Root";

    /// <summary>The attachment folder used when <see cref="RootKey">RootKey</see> is not set.</summary>
    public static string DefaultRoot =>
        OperatingSystem.IsWindows()
            ? "D:/Sailfold/attachments"
            : "/srv/sailfold/attachments";

    /// <summary>The attachment folder the configuration names.</summary>
    /// <param name="configuration">The app's configuration.</param>
    /// <returns>The <see cref="RootKey">RootKey</see> folder, or <see cref="DefaultRoot">the default</see> when it is absent or empty.</returns>
    public static string RootFrom(IConfiguration configuration) =>
        configuration[RootKey] is { Length: > 0 } root ? root : DefaultRoot;

    private const string PhotoFolder = "photos";
    private const string VideoFolder = "videos";
    // Videos are received here, outside the folders the backup copies.
    private const string StagingFolder = "uploads";
    // A player asks for a video in many pieces; one view is logged for them.
    private static readonly TimeSpan OneViewing = TimeSpan.FromMinutes(10);
    private const string AccessDomain = "attachments";

    /// <summary>The attachment domain of health records, the same as the Health Lens access domain.</summary>
    public const string HealthDomain = "health";

    /// <summary>The domain of pet records: their documents, facts, reminders and attachments.</summary>
    public const string PetsDomain = "pets";

    /// <summary>
    /// Attaches a photo to a record. Attaching the same photo to the same record again adds nothing. On a record that holds one
    /// photo, such as a profile, a different photo replaces the old one only once the new one has been stored.
    /// </summary>
    /// <param name="kind">The kind of record, such as <c>pet</c> or <c>visit</c>.</param>
    /// <param name="recordId">The record's id.</param>
    /// <param name="fileName">The uploaded file name, without a folder.</param>
    /// <param name="bytes">The file.</param>
    /// <param name="caption">An optional caption.</param>
    /// <returns>The attachment and whether it was already there.</returns>
    /// <exception cref="ToolException">The photo, caption, record or store was refused; the message names why.</exception>
    public async Task<AttachmentAdded> AddAsync(
        string? kind,
        Guid recordId,
        string fileName,
        byte[] bytes,
        string? caption
    )
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (!PendingFolder.IsFileName(fileName) || fileName.Length > 255)
            throw new ToolException(
                "The photo has no valid file name of at most 255 characters. Rename it and upload it again."
            );
        if (bytes.Length == 0)
            throw new ToolException($"'{fileName}' is empty. Choose the photo again and retry.");
        if (bytes.LongLength > MaxBytes)
            throw new ToolException(
                $"'{fileName}' is {bytes.LongLength} bytes; a photo may be at most 50 MB ({MaxBytes} bytes). Choose a smaller copy and upload it again."
            );
        var (contentType, extension) =
            Detect(bytes)
            ?? throw new ToolException(
                $"'{fileName}' is not a photo Sailfold can store. Its content is not JPEG, PNG, WebP or HEIC (videos and documents are not accepted). Choose a photo and upload it again."
            );
        caption = CleanCaption(caption);
        var (target, single) = await RequireChangeableTargetAsync(kind, recordId, "add_attachment");
        RequireStore();

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return await SaveAsync(
            target,
            single,
            fileName,
            contentType,
            hash,
            bytes.LongLength,
            $"{PhotoFolder}/{hash[..2]}/{hash}{extension}",
            caption,
            path => files.VerifyOrRestoreAsync(root, path, bytes, hash)
        );
    }

    /// <summary>
    /// Receives a video, encrypting it as it arrives so it is never held whole in memory or written unencrypted. Nothing is
    /// attached until <see cref="AddVideoAsync">AddVideoAsync</see>; disposing the result discards it.
    /// </summary>
    /// <param name="fileName">The uploaded file name, without a folder.</param>
    /// <param name="content">The file.</param>
    /// <param name="token">Cancels the upload.</param>
    /// <returns>The received video.</returns>
    /// <exception cref="ToolException">The video or store was refused; the message names why.</exception>
    public async Task<StagedVideo> StageVideoAsync(string fileName, Stream content, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!PendingFolder.IsFileName(fileName) || fileName.Length > 255)
            throw new ToolException(
                "The video has no valid file name of at most 255 characters. Rename it and upload it again."
            );
        RequireStore();
        var head = new byte[64];
        var read = await content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, token);
        if (read == 0)
            throw new ToolException($"'{fileName}' is empty. Choose the video again and retry.");
        var (contentType, extension) =
            DetectVideo(head.AsSpan(0, read))
            ?? throw new ToolException(
                $"'{fileName}' is not a video Sailfold can store. Its content is not MP4, MOV, 3GP or WebM. Choose a video and upload it again."
            );
        string? path = null;
        SegmentedFile? file = null;
        await StoreFileAsync(async () =>
        {
            var folder = DocumentFiles.ResolveStoredPath(root, StagingFolder);
            Directory.CreateDirectory(folder);
            DiscardAbandoned(folder);
            path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            file = await files.WriteSegmentedAsync(head.AsMemory(0, read), content, path, maxVideoBytes, token);
        });
        return file is null
            ? throw new ToolException(
                $"'{fileName}' is larger than the 500 MB ({MaxVideoBytes} bytes) limit for a video. Trim it or choose a smaller copy and upload it again."
            )
            : new StagedVideo(path!, fileName, contentType, extension, file);
    }

    /// <summary>Attaches a received video to a record. Attaching the same video to the same record again adds nothing.</summary>
    /// <param name="kind">The kind of record, such as <c>pet</c> or <c>visit</c>.</param>
    /// <param name="recordId">The record's id.</param>
    /// <param name="video">The video from <see cref="StageVideoAsync">StageVideoAsync</see>.</param>
    /// <param name="caption">An optional caption.</param>
    /// <returns>The attachment and whether it was already there.</returns>
    /// <exception cref="ToolException">The caption, record or store was refused; the message names why.</exception>
    public async Task<AttachmentAdded> AddVideoAsync(string? kind, Guid recordId, StagedVideo video, string? caption)
    {
        ArgumentNullException.ThrowIfNull(video);
        caption = CleanCaption(caption);
        var (target, single) = await RequireChangeableTargetAsync(kind, recordId, "add_attachment");
        if (single)
            throw new ToolException(
                $"A {target.RecordKind} takes a photo, not a video. Choose a photo for it, or attach the video to the pet or one of its records."
            );
        var hash = video.File.Sha256;
        return await SaveAsync(
            target,
            single,
            video.FileName,
            video.ContentType,
            hash,
            video.File.Length,
            $"{VideoFolder}/{hash[..2]}/{hash}{video.Extension}",
            caption,
            path => KeepVideoAsync(video, path)
        );
    }

    // Keeps a good copy that is already there; a missing or damaged one is replaced by the upload just received.
    private async Task KeepVideoAsync(StagedVideo video, string relative)
    {
        var path = DocumentFiles.ResolveStoredPath(root, relative);
        if (File.Exists(path))
        {
            try
            {
                await files.VerifySegmentedAsync(path, video.File.Sha256, video.File.Length);
                return;
            }
            catch (DocumentFileException) { }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Move(video.Path, path, overwrite: true);
    }

    // An upload cut off by a crash or a power cut leaves its partial copy behind.
    private static void DiscardAbandoned(string folder)
    {
        foreach (var file in new DirectoryInfo(folder).GetFiles("*.tmp"))
            if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                file.Delete();
    }

    private async Task<AttachmentAdded> SaveAsync(
        AttachmentTarget target,
        bool single,
        string fileName,
        string contentType,
        string hash,
        long size,
        string relative,
        string? caption,
        Func<string, Task> keepFile
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        await using var transaction = await core.Database.BeginTransactionAsync();
        // Taken before the file's lock, so two replacements of the same photo slot cannot both survive.
        if (single)
            await LockAsync(core, $"{target.RecordKind}:{target.RecordId}");
        await LockAsync(core, hash);
        var existing = await core
            .Attachments.AsNoTracking()
            .FirstOrDefaultAsync(a =>
                a.RecordKind == target.RecordKind
                && a.RecordId == target.RecordId
                && a.Sha256 == hash
            );
        if (existing is not null)
        {
            await StoreFileAsync(() => keepFile(existing.StoragePath));
            return new AttachmentAdded(Details(existing), true);
        }
        await StoreFileAsync(() => keepFile(relative));
        var row = new Attachment
        {
            SubjectId = target.SubjectId,
            Domain = target.Domain,
            RecordKind = target.RecordKind,
            RecordId = target.RecordId,
            FileName = fileName,
            ContentType = contentType,
            Sha256 = hash,
            SizeBytes = size,
            StoragePath = relative,
            Caption = caption,
            AddedBy = caller.Login,
        };
        List<Attachment> replaced = single
            ? await core
                .Attachments.Where(a =>
                    a.RecordKind == target.RecordKind && a.RecordId == target.RecordId
                )
                .ToListAsync()
            : [];
        foreach (var old in replaced)
        {
            core.Attachments.Remove(old);
            Audit(core, old, caller, "removed");
        }
        core.Attachments.Add(row);
        Audit(core, row, caller, "added");
        await core.SaveChangesAsync();
        // A deletion locks the attachment table, so the insert above waited for it. Look again, or the upload would outlive
        // the record it was for.
        if (await FindTargetAsync(target.RecordKind, target.RecordId) is null)
        {
            await transaction.RollbackAsync();
            await DeleteUnusedFileAsync(core, row);
            // A record that still exists is one the caller lost access to while the file was arriving.
            if (await LensOf(target.RecordKind)!.DescribeForAccessLogAsync(target.RecordKind, target.RecordId) is { } refused)
            {
                await LogRefusalAsync(core, caller, refused.SubjectId, refused.Domain, "add_attachment");
                throw new ToolException(
                    $"The {Named(target.RecordKind)} is no longer available to you, so '{fileName}' was not saved. Ask the person it is about, or their guardian, to check your access, then open the list again."
                );
            }
            throw new ToolException(
                $"The {Named(target.RecordKind)} was deleted while '{fileName}' was uploading, so nothing was saved. Open the list again and choose a current record."
            );
        }
        await transaction.CommitAsync();
        foreach (var old in replaced)
            await DeleteUnusedFileAsync(core, old);
        return new AttachmentAdded(Details(row), false);
    }

    /// <summary>Lists attachments the caller may see, oldest first.</summary>
    /// <param name="subjectId">All attachments about this person or pet, on the subject and on its records.</param>
    /// <param name="recordId">Only those on this record.</param>
    /// <returns>Their details; empty when there are none or the caller may see none.</returns>
    /// <exception cref="ToolException">Neither id was given.</exception>
    public async Task<IReadOnlyList<AttachmentDetails>> ListAsync(Guid? subjectId, Guid? recordId)
    {
        if (subjectId is null && recordId is null)
            throw new ToolException(
                "Listing attachments needs a subjectId (a pet id from list_pets) or a recordId (from get_pet_record). Pass one of them."
            );
        await using var core = await coreFactory.CreateDbContextAsync();
        var query = core.Attachments.AsNoTracking();
        if (subjectId is { } subject)
            query = query.Where(a => a.SubjectId == subject);
        if (recordId is { } record)
        {
            var stored = record;
            foreach (var lens in targets)
                if (await lens.StoredIdAsync(record) is { } id)
                    stored = id;
            query = query.Where(a => a.RecordId == stored);
        }
        var rows = await query.OrderBy(a => a.AddedAt).ThenBy(a => a.Id).ToListAsync();
        var visible = new List<AttachmentDetails>();
        foreach (var group in rows.GroupBy(a => (a.RecordKind, a.RecordId)))
            if (await FindTargetAsync(group.Key.RecordKind, group.Key.RecordId) is not null)
                visible.AddRange(group.Select(Details));
        await LogListedAsync(core, rows.Where(a => visible.Any(v => v.Id == a.Id)));
        return [.. visible.OrderBy(a => a.AddedAt).ThenBy(a => a.Id)];
    }

    /// <summary>Finds a person of the household by name, to list their profile photo.</summary>
    /// <param name="name">A display name, or <c>me</c> for the signed-in person.</param>
    /// <returns>The person's id. Seeing their photo is still decided by <see cref="ListAsync">ListAsync</see>.</returns>
    /// <exception cref="ToolException">No one, or more than one, has the name, or the login is not linked to a person.</exception>
    public async Task<Guid> FindPersonAsync(string name)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var wanted = name.Trim();
        if (wanted.Equals("me", StringComparison.OrdinalIgnoreCase))
            return (await HouseholdAccess.ResolveCallerAsync(core)).PersonId
                ?? throw new ToolException(
                    "This sign-in is not linked to a person, so 'me' means no one. Ask the household administrator to link it, or give a person's name."
                );
        var people = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .ToListAsync();
        return HouseholdAccess.MatchByName(people, p => p.DisplayName, wanted)?.Id
            ?? throw new ToolException(
                $"No single person in this household matches '{wanted}'. Use the person's full name, or 'me'."
            );
    }

    /// <summary>
    /// Finds one attachment's details without reading its file. A request for one that is missing or not visible is recorded as
    /// denied in the access log.
    /// </summary>
    /// <param name="id">The attachment's id.</param>
    /// <returns>The details, or null when it does not exist or the caller may not see it.</returns>
    public async Task<AttachmentDetails?> FindAsync(Guid id)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return await ViewableAsync(core, caller, id) is { } row ? Details(row) : null;
    }

    /// <summary>Reads one photo's bytes and records that it was viewed.</summary>
    /// <param name="id">The attachment's id.</param>
    /// <returns>The content, or null when it does not exist or the caller may not see it.</returns>
    /// <exception cref="ToolException">The stored copy cannot be read, or it is a video, which is only streamed.</exception>
    public async Task<AttachmentContent?> ReadAsync(Guid id)
    {
        if (await FindAsync(id) is not { } found)
            return null;
        if (IsVideo(found.ContentType))
            throw new ToolException(
                $"Attachment {id} is a video, which is not read whole. Open its link to play it."
            );
        if (await OpenAsync(id) is not { } opened)
            return null;
        await using var content = opened.Content;
        return new AttachmentContent(opened.Attachment, ((MemoryStream)content).ToArray());
    }

    /// <summary>Opens one attachment for serving and records that it was viewed.</summary>
    /// <param name="id">The attachment's id.</param>
    /// <returns>The content as a seekable stream, or null when it does not exist or the caller may not see it.</returns>
    /// <exception cref="ToolException">The stored copy cannot be read.</exception>
    public async Task<AttachmentStream?> OpenAsync(Guid id)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        if (await ViewableAsync(core, caller, id) is not { } row)
            return null;
        var video = IsVideo(row.ContentType);
        Stream content;
        try
        {
            var path = DocumentFiles.ResolveStoredPath(root, row.StoragePath);
            content = video
                ? files.OpenSegmented(path, row.Sha256, row.SizeBytes)
                : new MemoryStream(await files.ReadAsync(path, row.Sha256), writable: false);
        }
        catch (Exception ex)
            when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            var cause = ex is DocumentFileException
                ? ex.Message
                : $"{ex.GetType().Name} while reading the file.";
            throw new ToolException(
                $"The stored copy of attachment {row.Id} could not be read. {cause} Check that {RootKey} points at the attachment folder, restore the file from backup (docs/restore-and-migrate.md) or upload the {(video ? "video" : "photo")} again.",
                ex
            );
        }
        var since = DateTimeOffset.UtcNow - OneViewing;
        if (
            !video
            || !await core.AttachmentAudit.AnyAsync(a =>
                a.AttachmentId == row.Id && a.Action == "viewed" && a.Actor == caller.Login && a.At > since
            )
        )
        {
            Audit(core, row, caller, "viewed");
            await core.SaveChangesAsync();
            // ADR-0006: a read of another person's data is also in the access log that person can ask about.
            if (
                row.SubjectId != caller.PersonId
                && await core.DataSubjects.AnyAsync(s =>
                    s.Id == row.SubjectId && s.Kind == DataSubjectKind.Person
                )
            )
                await HouseholdAccess.WriteAccessLogAsync(
                    core,
                    caller,
                    row.SubjectId,
                    LogDomain(row.Domain),
                    "view_attachment",
                    "allowed",
                    1
                );
        }
        return new AttachmentStream(Details(row), content);
    }

    /// <summary>Whether a stored media type is a video.</summary>
    /// <param name="contentType">The media type.</param>
    /// <returns>True for a video.</returns>
    public static bool IsVideo(string contentType) =>
        contentType.StartsWith("video/", StringComparison.Ordinal);

    /// <summary>Checks that a stored copy, photo or video, is complete and readable with the configured key.</summary>
    /// <param name="files">The document codec.</param>
    /// <param name="root">The attachment folder.</param>
    /// <param name="row">The attachment.</param>
    /// <returns>A task that completes when the file is verified.</returns>
    public static async Task VerifyAsync(DocumentFiles files, string root, Attachment row)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(row);
        var path = DocumentFiles.ResolveStoredPath(root, row.StoragePath);
        if (IsVideo(row.ContentType))
            await files.VerifySegmentedAsync(path, row.Sha256, row.SizeBytes);
        else
            await files.ReadAsync(path, row.Sha256);
    }

    /// <summary>Sets or clears a caption.</summary>
    /// <param name="id">The attachment's id.</param>
    /// <param name="caption">The new caption; blank clears it.</param>
    /// <returns>The updated details.</returns>
    /// <exception cref="ToolException">The attachment is not available, or the caption is too long.</exception>
    public async Task<AttachmentDetails> CaptionAsync(Guid id, string? caption)
    {
        caption = CleanCaption(caption);
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var row = await ChangeableAsync(core, caller, id, "set_attachment_caption");
        if (row.Caption != caption)
        {
            core.Attach(row);
            row.Caption = caption;
            Audit(core, row, caller, "captioned");
            await core.SaveChangesAsync();
        }
        return Details(row);
    }

    /// <summary>
    /// Removes an attachment and Sailfold's copy of the file, unless another record still uses the same file. Nothing on the
    /// member's phone or computer is touched. The file is deleted only after the removal is committed, so a failed commit never
    /// leaves an attachment without its file.
    /// </summary>
    /// <param name="id">The attachment's id.</param>
    /// <returns>What was removed.</returns>
    /// <exception cref="ToolException">The attachment is not available, or it was removed but its file could not be deleted.</exception>
    public async Task<AttachmentDetails> RemoveAsync(Guid id)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var row = await ChangeableAsync(core, caller, id, "remove_attachment");
        await using var transaction = await core.Database.BeginTransactionAsync();
        await LockAsync(core, row.Sha256);
        core.Attachments.Remove(row);
        Audit(core, row, caller, "removed");
        try
        {
            await core.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Unavailable(id);
        }
        await transaction.CommitAsync();
        await DeleteUnusedFileAsync(core, row);
        return Details(row);
    }

    /// <summary>
    /// Deletes an attachment's stored file unless an attachment still uses the same content. It takes the file's lock, so an
    /// upload of the same file either committed its row first, and the file is kept, or runs afterwards and writes the file
    /// back. Every removal of attached media goes through here.
    /// </summary>
    /// <param name="core">A core context with no transaction of its own.</param>
    /// <param name="root">The attachment folder.</param>
    /// <param name="storagePath">The file, relative to <paramref name="root"/>.</param>
    /// <param name="sha256">The content hash.</param>
    /// <returns>A task that completes when the file is gone or is known to be in use.</returns>
    /// <exception cref="IOException">The file could not be deleted.</exception>
    public static async Task RemoveUnusedFileAsync(CoreDbContext core, string root, string storagePath, string sha256)
    {
        ArgumentNullException.ThrowIfNull(core);
        await using var transaction = await core.Database.BeginTransactionAsync();
        await LockAsync(core, sha256);
        if (!await core.Attachments.AnyAsync(a => a.Sha256 == sha256))
            DocumentFiles.Remove(DocumentFiles.ResolveStoredPath(root, storagePath));
    }

    // Removes every attachment of a record that is being deleted, in the caller's transaction. The table lock makes an upload
    // that is finishing wait, then find the record gone. The files are removed afterwards with RemoveUnusedFileAsync.
    internal static async Task<List<Attachment>> RemoveRecordRowsAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        string kind,
        Guid recordId
    )
    {
        await core.Database.ExecuteSqlRawAsync("LOCK TABLE core.attachment IN SHARE ROW EXCLUSIVE MODE");
        var rows = await core
            .Attachments.Where(a => a.RecordKind == kind && a.RecordId == recordId)
            .ToListAsync();
        foreach (var row in rows)
        {
            core.Attachments.Remove(row);
            Audit(core, row, caller, "removed");
        }
        return rows;
    }

    private async Task DeleteUnusedFileAsync(CoreDbContext core, Attachment removed)
    {
        try
        {
            await RemoveUnusedFileAsync(core, root, removed.StoragePath, removed.Sha256);
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            var cause = DocumentFileException.SafeCause(ex);
            throw new ToolException(
                $"Attachment {removed.Id} was removed, but its stored file could not be deleted. {cause} Ask the household administrator to delete {removed.StoragePath} from the folder set by {RootKey}.",
                ex
            );
        }
    }

    /// <summary>Recognizes a supported photo by its first bytes, whatever its name says.</summary>
    /// <param name="bytes">The start of the file.</param>
    /// <returns>The media type and storage extension, or null when it is not a supported photo.</returns>
    public static (string ContentType, string Extension)? Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return ("image/jpeg", ".jpg");
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return ("image/png", ".png");
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
            return ("image/webp", ".webp");
        if (bytes.Length >= 12 && bytes[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = bytes[8..12];
            if (
                brand.SequenceEqual("heic"u8)
                || brand.SequenceEqual("heix"u8)
                || brand.SequenceEqual("heim"u8)
                || brand.SequenceEqual("heis"u8)
                || brand.SequenceEqual("mif1"u8)
            )
                return ("image/heic", ".heic");
        }
        return null;
    }

    /// <summary>Recognizes a supported video by its first bytes, whatever its name says.</summary>
    /// <param name="bytes">The start of the file.</param>
    /// <returns>The media type and storage extension, or null when it is not a supported video.</returns>
    public static (string ContentType, string Extension)? DetectVideo(ReadOnlySpan<byte> bytes)
    {
        // WebM is an EBML file that names its document type near the start; plain Matroska is not accepted.
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
            return bytes.IndexOf("webm"u8) >= 0 ? ("video/webm", ".webm") : null;
        if (bytes.Length < 12 || !bytes[4..8].SequenceEqual("ftyp"u8))
            return null;
        return System.Text.Encoding.ASCII.GetString(bytes[8..12]) switch
        {
            "qt  " => ("video/quicktime", ".mov"),
            "isom" or "iso2" or "iso4" or "iso5" or "iso6" or "mp41" or "mp42" or "avc1" or "M4V " or "MSNV" or "dash" =>
                ("video/mp4", ".mp4"),
            "3gp4" or "3gp5" or "3gp6" or "3g2a" => ("video/3gpp", ".3gp"),
            _ => null,
        };
    }

    private static string? CleanCaption(string? caption)
    {
        caption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        if (caption?.Length > MaxCaption)
            throw new ToolException(
                $"The caption is {caption.Length} characters; it may be at most {MaxCaption}. Shorten it and try again."
            );
        return caption;
    }

    private void RequireStore()
    {
        if (!files.EncryptionEnabled)
            throw new ToolException(
                "Attached photos are stored encrypted and no document encryption key is configured. Set Sailfold:Documents:EncryptionKeySecretId and restart the gateway, then upload again."
            );
        if (!Directory.Exists(root))
            throw new ToolException(
                $"The attachment folder does not exist. Create it, or set {RootKey} to a folder that does (re-run scripts/install-gateway-service.ps1 for the installed gateway), then upload again."
            );
    }

    private static async Task StoreFileAsync(Func<Task> write)
    {
        try
        {
            await write();
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            var cause = DocumentFileException.SafeCause(ex);
            throw new ToolException(
                $"The attachment folder could not be changed, so nothing was saved. {cause} Check the folder set by {RootKey}, its permissions and free space, then retry.",
                ex
            );
        }
    }

    // One writer or remover per file, so a removal cannot delete bytes an upload is about to reuse; and one per single-photo slot.
    private static Task LockAsync(CoreDbContext core, string key) =>
        core.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))");

    private IAttachmentTargets? LensOf(string? kind) =>
        targets.FirstOrDefault(t => t.Kinds.Contains(kind, StringComparer.Ordinal));

    // The attachment, when the caller may both see it and change it.
    private async Task<Attachment> ChangeableAsync(CoreDbContext core, HouseholdCaller caller, Guid id, string tool)
    {
        var row = await core.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        var target = row is null ? null : await FindTargetAsync(row.RecordKind, row.RecordId);
        if (target is not null && await LensOf(row!.RecordKind)!.CanChangeAsync(target))
            return row;
        await LogRefusalAsync(core, caller, row?.SubjectId, row?.Domain, tool);
        throw target is null ? Unavailable(id) : ChangeRefused(row!.RecordKind);
    }

    // A refused read or change names whose data it was when that is a person (ADR-0006).
    private static async Task LogRefusalAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        Guid? subjectId,
        string? domain,
        string tool
    )
    {
        var person = await core.DataSubjects.AnyAsync(s => s.Id == subjectId && s.Kind == DataSubjectKind.Person);
        await HouseholdAccess.WriteAccessLogAsync(
            core,
            caller,
            person ? subjectId : null,
            domain is null ? AccessDomain : LogDomain(domain),
            tool,
            "denied",
            0
        );
    }

    private static ToolException ChangeRefused(string kind) =>
        new(
            kind == ProfilePhotoTargets.Kind
                ? "You can see this person's profile photo but cannot change it. Only that person or their guardian can; ask one of them to do it."
                : $"You can see this {Named(kind)} but cannot change its photos and videos. A share allows viewing only: ask the person it is about, or their guardian, to do it."
        );

    private static string Named(string kind) => kind.Replace('_', ' ');

    // Reads of a Lens that has its own access domain are logged under it, so the person's access log names that domain.
    private static string LogDomain(string domain) =>
        domain is HealthDomain or CallRecordingService.Domain ? domain : AccessDomain;

    // Listing another person's health or recording attachments is a read of their data (ADR-0006).
    private static async Task LogListedAsync(CoreDbContext core, IEnumerable<Attachment> listed)
    {
        var sensitive = listed.Where(a => LogDomain(a.Domain) != AccessDomain).ToList();
        if (sensitive.Count == 0)
            return;
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        foreach (var group in sensitive.Where(a => a.SubjectId != caller.PersonId).GroupBy(a => (a.SubjectId, a.Domain)))
            if (await core.DataSubjects.AnyAsync(s => s.Id == group.Key.SubjectId && s.Kind == DataSubjectKind.Person))
                await HouseholdAccess.WriteAccessLogAsync(
                    core,
                    caller,
                    group.Key.SubjectId,
                    group.Key.Domain,
                    "list_attachments",
                    "allowed",
                    group.Count()
                );
    }

    private async Task<AttachmentTarget?> FindTargetAsync(string? kind, Guid recordId)
    {
        var lens = LensOf(kind);
        return lens is null ? null : await lens.FindAsync(kind!, recordId);
    }

    // The record a new file goes on, when the caller may change it, and whether it holds only one.
    private async Task<(AttachmentTarget Target, bool Single)> RequireChangeableTargetAsync(
        string? kind,
        Guid recordId,
        string tool
    )
    {
        var normalized = kind?.Trim().ToLowerInvariant();
        if (LensOf(normalized) is not { } lens)
        {
            var kinds = targets.SelectMany(t => t.Kinds);
            throw new ToolException(
                $"Photos and videos cannot be attached to '{kind}'. Use one of: {string.Join(", ", kinds)}."
            );
        }
        var target = await lens.FindAsync(normalized!, recordId);
        if (target is not null && await lens.CanChangeAsync(target))
            return (target, lens.HoldsOne(target.RecordKind));

        var refused = target ?? await lens.DescribeForAccessLogAsync(normalized!, recordId);
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        await LogRefusalAsync(core, caller, refused?.SubjectId, refused?.Domain, tool);
        throw target is not null
            ? ChangeRefused(target.RecordKind)
            : new ToolException(
                $"No {normalized} with id {recordId} is available to you. Open the record again and use its current id."
            );
    }

    private async Task<Attachment?> VisibleAsync(CoreDbContext core, Guid id)
    {
        var row = await core.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        return row is null || await FindTargetAsync(row.RecordKind, row.RecordId) is null
            ? null
            : row;
    }

    private async Task<Attachment?> ViewableAsync(CoreDbContext core, HouseholdCaller caller, Guid id)
    {
        if (await VisibleAsync(core, id) is { } row)
            return row;
        var refused = await core.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        await LogRefusalAsync(core, caller, refused?.SubjectId, refused?.Domain, "view_attachment");
        return null;
    }

    private static ToolException Unavailable(Guid id) =>
        new(
            $"Attachment {id} does not exist or is not available to you. Use list_attachments to see the current ones."
        );

    private static void Audit(
        CoreDbContext core,
        Attachment row,
        HouseholdCaller caller,
        string action
    )
    {
        var context = AuditContext.Current;
        core.AttachmentAudit.Add(
            new AttachmentAuditEntry
            {
                AttachmentId = row.Id,
                SubjectId = row.SubjectId,
                Action = action,
                Sha256 = row.Sha256,
                CallerPersonId = caller.PersonId,
                Actor = caller.Login,
                Origin = context.Origin,
                RequestId = context.RequestId,
            }
        );
    }

    private static AttachmentDetails Details(Attachment a) =>
        new(
            a.Id,
            a.SubjectId,
            a.RecordKind,
            a.RecordId,
            a.FileName,
            a.ContentType,
            a.SizeBytes,
            a.Caption,
            a.AddedAt
        );
}
