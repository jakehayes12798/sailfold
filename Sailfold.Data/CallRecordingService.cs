using Sailfold.Core.Text;
using Sailfold.Core;
using System.Security.Cryptography;
using Sailfold.Core.Auditing;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Serilog;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Data;

/// <summary>What a caller supplies to import one call recording from the host Pending folder.</summary>
/// <param name="Subject">The person or pet the call concerns, by name. Blank or <c>me</c> means the calling person.</param>
/// <param name="FileName">A file name directly inside the Pending folder.</param>
/// <param name="Counterparty">Who was on the other end of the call, such as a clinic name.</param>
/// <param name="CalledAt">When the call took place, if known.</param>
/// <param name="Direction">incoming, outgoing or unknown.</param>
/// <param name="CapturedHow">phone-app, other-recorder or unknown.</param>
/// <param name="Source">Where the file came from, for example a phone share.</param>
/// <param name="ConsentNote">What is known about whether the other party was told the call was recorded.</param>
/// <param name="Notes">Free-text notes about the call.</param>
/// <param name="ExpiresOn">A date after which the recording is due for deletion, or null to keep it until deleted.</param>
public sealed record RecordingImport(
    string? Subject,
    string FileName,
    string? Counterparty,
    DateTimeOffset? CalledAt,
    string? Direction,
    string? CapturedHow,
    string? Source,
    string? ConsentNote,
    string? Notes,
    DateOnly? ExpiresOn
);

/// <summary>The metadata of one stored call recording. It never carries the audio or its storage path.</summary>
/// <param name="Id">The recording identifier used to delete it.</param>
/// <param name="SubjectId">The person or pet the call concerns.</param>
/// <param name="Subject">The display name of that person or pet.</param>
/// <param name="FileName">The original file name.</param>
/// <param name="ContentType">The detected audio content type.</param>
/// <param name="SizeBytes">The size of the audio.</param>
/// <param name="DurationSeconds">The duration from the file header, or null when it states none.</param>
/// <param name="Counterparty">Who was on the other end of the call.</param>
/// <param name="CalledAt">When the call took place, if known.</param>
/// <param name="Direction">incoming, outgoing or unknown.</param>
/// <param name="CapturedHow">phone-app, other-recorder or unknown.</param>
/// <param name="Source">Where the file came from.</param>
/// <param name="ConsentNote">What is known about whether the other party was told the call was recorded.</param>
/// <param name="Notes">Free-text notes.</param>
/// <param name="ExpiresOn">The date the recording is due for deletion, if one was set.</param>
/// <param name="Expired">True when that date has passed, so the recording is waiting to be deleted.</param>
/// <param name="ImportedAt">When the recording was imported.</param>
public sealed record RecordingSummary(
    Guid Id,
    Guid SubjectId,
    string Subject,
    string FileName,
    string ContentType,
    long SizeBytes,
    int? DurationSeconds,
    string? Counterparty,
    DateTimeOffset? CalledAt,
    string Direction,
    string CapturedHow,
    string? Source,
    string ConsentNote,
    string? Notes,
    DateOnly? ExpiresOn,
    bool Expired,
    DateTimeOffset ImportedAt
);

/// <summary>The outcome of an import.</summary>
/// <param name="Recording">The stored recording.</param>
/// <param name="AlreadyImported">True when this exact file was already stored for the same subject, so nothing was added.</param>
/// <param name="ConsentReminder">A short reminder about recording consent, shown on every import. It never blocks one.</param>
public sealed record RecordingImportResult(
    RecordingSummary Recording,
    bool AlreadyImported,
    string ConsentReminder
);

/// <summary>Filters for listing call recordings.</summary>
/// <param name="Subject">Limit to one person or pet by name, or null for every subject the caller may see.</param>
/// <param name="Text">Text to find in the counterparty, notes or file name.</param>
/// <param name="From">Only recordings of calls on or after this time. Recordings with no call time use their import time.</param>
/// <param name="To">Only recordings of calls before this time.</param>
/// <param name="Limit">The most recordings to return, from 1 to <see cref="CallRecordingService.MaxListed">MaxListed</see>.</param>
/// <param name="SearchTranscripts">Whether to search text in transcripts instead of recording metadata.</param>
public sealed record RecordingQuery(
    string? Subject,
    string? Text,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Limit = 50,
    bool SearchTranscripts = false
);

/// <summary>
/// Imports, lists and deletes call recordings for every Lens. The audio is kept only in the encrypted document store; the database
/// row holds metadata. Access follows the linked subject: a person's recordings belong to that person and their active guardians,
/// a pet's to the household, and nothing is implied by a health share, because recordings are their own access domain.
/// </summary>
/// <param name="coreFactory">Creates the core database context.</param>
/// <param name="documentRoot">The document store root, which holds the <c>Pending</c> folder and the stored files.</param>
/// <param name="documentFiles">Reads and writes stored files and says whether encryption is configured.</param>
/// <param name="transcriber">The optional local speech-to-text engine.</param>
/// <param name="attachmentRoot">The attachment folder; <see cref="AttachmentStore.DefaultRoot">the default</see> when omitted.</param>
public sealed class CallRecordingService(
    IDbContextFactory<CoreDbContext> coreFactory,
    string documentRoot,
    DocumentFiles documentFiles,
    ILocalRecordingTranscriber? transcriber = null,
    string? attachmentRoot = null,
    TimeProvider? clock = null
)
{
    /// <summary>The access domain recordings are shared under. It is separate from <c>health</c> on purpose.</summary>
    public const string Domain = "recordings";

    /// <summary>Gets whether this host has the encrypted recording store configured and present.</summary>
    public bool MobileStorageAvailable =>
        documentFiles.EncryptionEnabled && Directory.Exists(documentRoot);

    /// <summary>The most recordings a list call returns.</summary>
    public const int MaxListed = 100;

    /// <summary>The reminder shown after every import. Its wording needs human or legal review before it is relied on.</summary>
    public const string ConsentReminder =
        "Draft reminder, wording pending human or legal review: confirm the other party knew the call was being recorded where the law where you live requires it. The consent note is stored but never blocks an import.";

    private const int MaxText = 200;
    private const int MaxNotes = 2000;
    private const int MaxConsent = 500;
    private const string ImportTool = "import_call_recording";
    private const string ListTool = "list_call_recordings";
    private const string UploadTool = "mobile_call_recording_upload";
    private const string PlaybackTool = "mobile_call_recording_playback";
    private const string WebPlaybackTool = "web_call_recording_playback";
    private const string DeleteTool = "delete_call_recording";
    private const string SearchTranscriptTool = "search_call_recording_transcripts";
    private const string ReadTranscriptTool = "get_call_recording_transcript";
    private const string TranscribeTool = "transcribe_call_recording";
    private static readonly SemaphoreSlim TranscriptionSlot = new(1, 1);

    /// <summary>Imports one recording from the Pending folder into the encrypted store and links it to a person or pet.</summary>
    /// <param name="request">The file and its metadata.</param>
    /// <returns>The stored recording, and whether this exact file was already stored.</returns>
    /// <exception cref="ToolException">Encryption is not configured, a value is invalid, the caller may not manage the subject, the file is missing, too large or not valid audio, or the same file belongs to another subject.</exception>
    public async Task<RecordingImportResult> ImportAsync(RecordingImport request)
    {
        RequireEncryption();
        _ = Validate(request);

        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, subject) = await ResolveSubjectAsync(
            core,
            request.Subject,
            ImportTool,
            manage: true
        );
        var file = await PendingFolder.ReadAsync(documentRoot, request.FileName, AudioProbe.AllowedTypes);
        try
        {
            var audio = AudioProbe.Inspect(file.Bytes, file.Extension);
            var saved = await StoreAsync(
                core,
                caller,
                subject,
                ImportTool,
                request with
                {
                    FileName = file.FileName,
                },
                file.Bytes,
                file.Sha256,
                audio
            );
            RemovePending(file);
            return saved;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(file.Bytes);
        }
    }

    /// <summary>Checks the uploaded audio and intended subject without writing a recording.</summary>
    /// <param name="request">The proposed destination and call metadata.</param>
    /// <param name="bytes">The uploaded file. Ownership remains with the caller until a preview is returned.</param>
    /// <returns>A verified in-memory preview that must be confirmed or disposed.</returns>
    public async Task<RecordingUpload> PreviewUploadAsync(RecordingImport request, byte[] bytes)
    {
        RequireEncryption();
        if (bytes.Length == 0 || bytes.LongLength > PendingFolder.MaxBytes)
            throw new ToolException(
                "The recording is empty or exceeds 50 MB. Share one complete audio file no larger than 50 MB."
            );
        if (!PendingFolder.IsFileName(request.FileName) || request.FileName.Length > 255)
            throw new ToolException(
                "The uploaded data does not have a valid audio filename of at most 255 characters. Rename the file and share it again."
            );
        var metadata = Validate(request);
        await using var core = await coreFactory.CreateDbContextAsync();
        var (_, subject) = await ResolveSubjectAsync(
            core,
            request.Subject,
            UploadTool,
            manage: true
        );
        var audio = AudioProbe.Inspect(bytes, Path.GetExtension(request.FileName));
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return new RecordingUpload(
            request with
            {
                Counterparty = metadata.Counterparty,
            },
            subject.Id,
            subject.DisplayName,
            bytes,
            hash,
            audio
        );
    }

    /// <summary>Confirms a previously reviewed upload against current subject permissions and stores it once.</summary>
    /// <param name="upload">The original, unchanged preview.</param>
    /// <returns>The authenticated recording metadata and duplicate status.</returns>
    public async Task<RecordingImportResult> ConfirmUploadAsync(RecordingUpload upload)
    {
        RequireEncryption();
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var subject = await core.DataSubjects.SingleOrDefaultAsync(s => s.Id == upload.SubjectId);
        if (subject is null || !await CanManageAsync(core, caller, subject))
        {
            await LogAsync(caller, PersonIdOf(subject), UploadTool, "denied", 0);
            throw new ToolException(
                "The reviewed destination is no longer available to this account. Ask the administrator to check recording access, then preview the recording again."
            );
        }
        return await StoreAsync(
            core,
            caller,
            subject,
            UploadTool,
            upload.Request,
            upload.Bytes,
            upload.Hash,
            upload.Audio
        );
    }

    /// <summary>Reads one recording for playback by a caller with recording-level access.</summary>
    /// <param name="recordingId">The authorized recording id from the recording list.</param>
    /// <param name="web">True when the web app plays it rather than the phone app; only the access log's tool name differs.</param>
    /// <returns>The audio and validated content type, or null for a missing or inaccessible recording.</returns>
    public async Task<RecordingPlayback?> ReadAudioAsync(Guid recordingId, bool web = false)
    {
        var tool = web ? WebPlaybackTool : PlaybackTool;
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var recording = await core
            .CallRecordings.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == recordingId);
        var subject = recording is null
            ? null
            : await core
                .DataSubjects.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == recording.SubjectId);
        if (
            recording is null
            || subject is null
            || !await MayUseAsync(core, caller, subject, manage: false)
        )
        {
            await LogAsync(caller, PersonIdOf(subject), tool, "denied", 0);
            return null;
        }
        RequireEncryption();
        byte[] bytes;
        try
        {
            var path = DocumentFiles.ResolveStoredPath(documentRoot, recording.StoragePath);
            bytes = await documentFiles.ReadAsync(path, recording.Sha256);
        }
        catch (IOException ex)
        {
            throw new ToolException(
                $"The encrypted audio could not be read. {DocumentFileException.SafeCause(ex)} Ask the operator to check the recording store and try playback again.",
                ex
            );
        }
        try
        {
            await LogAsync(caller, subject.Id, tool, "allowed", 1);
            return new RecordingPlayback(recording.ContentType, bytes);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
    }

    private void RequireEncryption()
    {
        if (!documentFiles.EncryptionEnabled)
            throw new ToolException(
                "Call recording access requires document encryption. Set Sailfold:Documents:EncryptionKeySecretId to the Secrets Manager id of the document key and restart the Gateway. See docs/document-encryption.md for setup."
            );
    }

    private async Task<RecordingImportResult> StoreAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        DataSubject subject,
        string tool,
        RecordingImport request,
        byte[] bytes,
        string hash,
        AudioProbe.Result audio
    )
    {
        var meta = Validate(request);
        var existing = await core.CallRecordings.FirstOrDefaultAsync(r => r.Sha256 == hash);
        if (existing is not null)
            return await DuplicateAsync(core, caller, tool, existing, subject, bytes, hash);

        var relative = $"recordings/{hash[..2]}/{hash}{audio.Extension}";
        var path = DocumentFiles.ResolveStoredPath(documentRoot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var createdFile = !File.Exists(path);
        await documentFiles.WriteAsync(path, bytes, hash);

        var recording = new CallRecording
        {
            SubjectId = subject.Id,
            FileName = request.FileName,
            ContentType = audio.ContentType,
            Sha256 = hash,
            SizeBytes = bytes.LongLength,
            DurationSeconds = audio.DurationSeconds,
            StoragePath = relative,
            Counterparty = meta.Counterparty,
            CalledAt = request.CalledAt,
            Direction = meta.Direction,
            CapturedHow = meta.CapturedHow,
            Source = meta.Source,
            ConsentNote = meta.ConsentNote,
            Notes = meta.Notes,
            ExpiresOn = request.ExpiresOn,
            ImportedBy = caller.Login,
        };
        core.CallRecordings.Add(recording);
        core.CallRecordingAudit.Add(
            AuditEntry(recording, caller, CallRecordingAuditEntry.Imported)
        );
        try
        {
            await core.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            // Another import of the same file won the race; keep its stored file and report a duplicate.
            core.ChangeTracker.Clear();
            var winner = await core.CallRecordings.FirstAsync(r => r.Sha256 == hash);
            return await DuplicateAsync(core, caller, tool, winner, subject, bytes, hash);
        }
        catch
        {
            // Nothing was recorded, so a file this call created must not be left behind without a row.
            if (createdFile)
                TryDelete(path);
            throw;
        }

        return new RecordingImportResult(
            Summarize(recording, subject.DisplayName),
            AlreadyImported: false,
            ConsentReminder
        );
    }

    /// <summary>Lists the recordings the caller may see, newest call first.</summary>
    /// <param name="query">Optional filters.</param>
    /// <returns>Matching recording metadata. Audio is never returned.</returns>
    /// <exception cref="ToolException">The named subject is not available to the caller.</exception>
    public async Task<IReadOnlyList<RecordingSummary>> ListAsync(RecordingQuery query)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var tool = query.SearchTranscripts ? SearchTranscriptTool : ListTool;
        if (
            query.SearchTranscripts
            && (string.IsNullOrWhiteSpace(query.Text) || query.Text.Trim().Length > MaxText)
        )
            throw new ToolException(
                "Transcript search requires 1 to 200 characters. Enter a shorter word or phrase from the call and retry."
            );
        List<DataSubject> subjects;
        if (!string.IsNullOrWhiteSpace(query.Subject))
            subjects =
            [
                (await ResolveSubjectAsync(core, query.Subject, tool, manage: false)).Subject,
            ];
        else
            subjects = await VisibleSubjectsAsync(core, caller);

        var ids = subjects.Select(s => s.Id).ToList();
        var rows = core.CallRecordings.AsNoTracking().Where(r => ids.Contains(r.SubjectId));
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern =
                SqlLike.Contains(query.Text.Trim());
            rows = query.SearchTranscripts
                ? rows.Where(r =>
                    core.RecordingTranscripts.Any(t =>
                        t.RecordingId == r.Id && EF.Functions.ILike(t.Text, pattern, "\\")
                    )
                )
                : rows.Where(r =>
                    (r.Counterparty != null && EF.Functions.ILike(r.Counterparty, pattern, "\\"))
                    || (r.Notes != null && EF.Functions.ILike(r.Notes, pattern, "\\"))
                    || EF.Functions.ILike(r.FileName, pattern, "\\")
                );
        }
        if (query.From is { } from)
            rows = rows.Where(r => (r.CalledAt ?? r.ImportedAt) >= from);
        if (query.To is { } to)
            rows = rows.Where(r => (r.CalledAt ?? r.ImportedAt) < to);

        var limit = Math.Clamp(query.Limit, 1, MaxListed);
        var found = await rows.OrderByDescending(r => r.CalledAt ?? r.ImportedAt)
            .Take(limit)
            .ToListAsync();
        var names = subjects.ToDictionary(s => s.Id, s => s.DisplayName);
        foreach (var group in found.GroupBy(r => r.SubjectId))
            if (
                query.SearchTranscripts
                || (
                    subjects.First(s => s.Id == group.Key).Kind == DataSubjectKind.Person
                    && group.Key != caller.PersonId
                )
            )
                await LogAsync(caller, group.Key, tool, "allowed", group.Count());
        return found.Select(r => Summarize(r, names[r.SubjectId])).ToList();
    }

    /// <summary>Returns an existing machine-generated transcript only to a caller who may read the recording.</summary>
    /// <param name="recordingId">The id from <see cref="ListAsync">ListAsync</see>.</param>
    /// <param name="cancellationToken">Cancels the database read.</param>
    /// <returns>The transcript or null when it has not been generated.</returns>
    public async Task<RecordingTranscript?> ReadTranscriptAsync(
        Guid recordingId,
        CancellationToken cancellationToken = default
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync(cancellationToken);
        var (caller, recording) = await ReadableRecordingAsync(
            core,
            recordingId,
            ReadTranscriptTool,
            cancellationToken
        );
        var transcript = await core
            .RecordingTranscripts.AsNoTracking()
            .SingleOrDefaultAsync(t => t.RecordingId == recordingId, cancellationToken);
        await LogAsync(
            caller,
            recording.SubjectId,
            ReadTranscriptTool,
            "allowed",
            transcript is null ? 0 : 1
        );
        return transcript;
    }

    /// <summary>Explicitly generates a local transcript, reusing any existing transcript for the recording.</summary>
    /// <param name="recordingId">The id from <see cref="ListAsync">ListAsync</see>.</param>
    /// <param name="cancellationToken">Cancels inference and database writes.</param>
    /// <returns>Metadata for the saved transcript, with its text available separately.</returns>
    public async Task<RecordingTranscript> TranscribeAsync(
        Guid recordingId,
        CancellationToken cancellationToken = default
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync(cancellationToken);
        var (caller, recording) = await ReadableRecordingAsync(
            core,
            recordingId,
            TranscribeTool,
            cancellationToken
        );
        await LogAsync(caller, recording.SubjectId, TranscribeTool, "allowed", 0);
        var saved = await core
            .RecordingTranscripts.AsNoTracking()
            .SingleOrDefaultAsync(t => t.RecordingId == recordingId, cancellationToken);
        if (saved is not null)
            return saved;
        if (transcriber is null)
            throw new ToolException(
                "Local transcription is unavailable because the local worker is not configured. Follow the Call recording transcription section in docs/operations.md; the source recording is still stored."
            );
        if (!documentFiles.EncryptionEnabled)
            throw new ToolException(
                "Local transcription could not read the recording because document encryption is not configured. Set Sailfold:Documents:EncryptionKeySecretId and restart the local Health Lens."
            );
        if (recording.DurationSeconds > 900)
            throw new ToolException(
                "The recording exceeds the 15-minute local transcription limit. Import a shorter clip to transcribe; the source recording is still stored."
            );
        if (!await TranscriptionSlot.WaitAsync(0, cancellationToken))
            throw new ToolException(
                "The local speech-to-text worker is already transcribing a recording. Try again after the current job finishes."
            );
        try
        {
            saved = await core
                .RecordingTranscripts.AsNoTracking()
                .SingleOrDefaultAsync(t => t.RecordingId == recordingId, cancellationToken);
            if (saved is not null)
                return saved;
            var source = DocumentFiles.ResolveStoredPath(documentRoot, recording.StoragePath);
            byte[] audio;
            try
            {
                audio = await documentFiles.ReadAsync(source, recording.Sha256);
            }
            catch (IOException ex)
            {
                throw new ToolException(
                    $"The encrypted recording file could not be read. {DocumentFileException.SafeCause(ex)} Ask the operator to verify the recordings folder and retry.",
                    ex
                );
            }
            LocalTranscript result;
            try
            {
                result = await transcriber.TranscribeAsync(
                    audio,
                    recording.ContentType,
                    cancellationToken
                );
            }
            finally
            {
                CryptographicOperations.ZeroMemory(audio);
            }
            var text = result.Text.Trim();
            if (text.Length is 0 or > 24_000)
                throw new ToolException(
                    "The local engine returned no speech or more than 24,000 characters. Verify the model with a short known recording or retry with a shorter clip. No transcript was saved."
                );
            // Changes to grants or the source recording during a slow inference must take effect before publishing.
            await using var writer = await coreFactory.CreateDbContextAsync(cancellationToken);
            _ = await ReadableRecordingAsync(
                writer,
                recordingId,
                TranscribeTool,
                cancellationToken
            );
            var transcript = new RecordingTranscript
            {
                RecordingId = recordingId,
                Text = text,
                EngineVersion = result.EngineVersion,
                Model = result.Model,
                Language = result.Language,
                GeneratedAt = DateTimeOffset.UtcNow,
            };
            writer.RecordingTranscripts.Add(transcript);
            try
            {
                await writer.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex)
                when (ex.InnerException
                        is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                )
            {
                // A separate host process may already have saved an equivalent result.
                _ = await ReadableRecordingAsync(
                    writer,
                    recordingId,
                    TranscribeTool,
                    cancellationToken
                );
                return await writer
                    .RecordingTranscripts.AsNoTracking()
                    .SingleAsync(t => t.RecordingId == recordingId, cancellationToken);
            }
            catch (DbUpdateException ex)
                when (ex.InnerException
                        is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }
                )
            {
                throw new ToolException(
                    "The source recording was deleted during transcription. Use list_call_recordings to choose a current recording."
                );
            }
            return transcript;
        }
        finally
        {
            TranscriptionSlot.Release();
        }
    }

    private async Task<(HouseholdCaller Caller, CallRecording Recording)> ReadableRecordingAsync(
        CoreDbContext core,
        Guid recordingId,
        string tool,
        CancellationToken cancellationToken
    )
    {
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var recording = await core
            .CallRecordings.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == recordingId, cancellationToken);
        var subject = recording is null
            ? null
            : await core
                .DataSubjects.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == recording.SubjectId, cancellationToken);
        if (
            recording is not null
            && subject is not null
            && await MayUseAsync(core, caller, subject, manage: false)
        )
            return (caller, recording);
        await LogAsync(caller, PersonIdOf(subject), tool, "denied", 0);
        throw new ToolException(
            "No call recording with that id is available to you for transcription. Use list_call_recordings and copy an accessible recording id."
        );
    }

    /// <summary>Deletes a recording: removes its audio file and metadata and records an audit entry that holds no content.</summary>
    /// <param name="recordingId">The identifier from <see cref="ListAsync">ListAsync</see>.</param>
    /// <returns>The metadata of the recording that was deleted.</returns>
    /// <exception cref="ToolException">No such recording exists that the caller may delete.</exception>
    public async Task<RecordingSummary> DeleteAsync(Guid recordingId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var recording = await core.CallRecordings.FirstOrDefaultAsync(r => r.Id == recordingId);
        var subject = recording is null
            ? null
            : await core.DataSubjects.FirstOrDefaultAsync(s => s.Id == recording.SubjectId);
        if (recording is null || subject is null || !await CanManageAsync(core, caller, subject))
        {
            await LogAsync(caller, PersonIdOf(subject), DeleteTool, "denied", 0);
            throw new ToolException(
                "No call recording with that id exists that you may delete. Call list_call_recordings to see the recordings you can delete and copy an id from the result."
            );
        }

        var summary = Summarize(recording, subject.DisplayName);
        // Remove the file first. A failure here changes nothing, and if the database step then fails the call can simply be repeated.
        // A missing store (an unmounted drive, a wrong setting) is not a removed file: the audio would be left behind with no record.
        if (!Directory.Exists(documentRoot))
            throw new ToolException(
                $"The recording was not deleted because the document store folder does not exist. Check {DocumentFiles.RootKey} and that its drive is attached, then try again."
            );
        try
        {
            DocumentFiles.Remove(DocumentFiles.ResolveStoredPath(documentRoot, recording.StoragePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The full detail is for the operator, in the log.
            Log.Warning(ex, "A call recording's audio file could not be removed.");
            // A document-store refusal already names its cause and next step, without a host path.
            var cause = ex is DocumentFileException
                ? ex.Message
                : $"Its audio file could not be removed ({ex.GetType().Name}). Close anything using the file under the document store's recordings folder and try again.";
            throw new ToolException(
                $"The recording was not deleted. {cause} The server log has the detail.",
                ex
            );
        }
        await using var transaction = await core.Database.BeginTransactionAsync();
        var attached = await AttachmentStore.RemoveRecordRowsAsync(
            core,
            caller,
            CallRecordingAttachmentTargets.Kind,
            recording.Id
        );
        core.CallRecordings.Remove(recording);
        core.CallRecordingAudit.Add(AuditEntry(recording, caller, CallRecordingAuditEntry.Deleted));
        await core.SaveChangesAsync();
        await transaction.CommitAsync();
        foreach (var file in attached)
            await RemoveAttachedFileAsync(core, file);
        return summary;
    }

    private async Task RemoveAttachedFileAsync(CoreDbContext core, Attachment file)
    {
        try
        {
            await AttachmentStore.RemoveUnusedFileAsync(
                core,
                attachmentRoot ?? AttachmentStore.DefaultRoot,
                file.StoragePath,
                file.Sha256
            );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new ToolException(
                $"The recording and its attachments were deleted, but an attached file could not be removed ({ex.GetType().Name}). Ask the household administrator to delete {file.StoragePath} from the folder set by {AttachmentStore.RootKey}.",
                ex
            );
        }
    }

    /// <summary>Finds whose recording this is, when the caller may play it, and whether they may also manage it.</summary>
    /// <param name="recordingId">The recording's id.</param>
    /// <returns>The subject and the manage right, or null when there is no such recording the caller may play.</returns>
    internal async Task<(Guid SubjectId, bool CanManage)?> AttachmentAccessAsync(Guid recordingId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var subject = await core
            .CallRecordings.AsNoTracking()
            .Where(r => r.Id == recordingId)
            .Join(core.DataSubjects, r => r.SubjectId, s => s.Id, (r, s) => s)
            .SingleOrDefaultAsync();
        if (subject is null || !await MayUseAsync(core, caller, subject, manage: false))
            return null;
        return (subject.Id, await CanManageAsync(core, caller, subject));
    }

    private async Task<RecordingImportResult> DuplicateAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        string tool,
        CallRecording existing,
        DataSubject subject,
        byte[] bytes,
        string hash
    )
    {
        if (existing.SubjectId != subject.Id)
        {
            var holder = await core
                .DataSubjects.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == existing.SubjectId);
            await LogAsync(caller, PersonIdOf(holder), tool, "denied", 0);
            throw new ToolException(
                "This exact file is already stored as a call recording for a different person or pet, so nothing was imported. If it was imported by mistake, delete that recording first with delete_call_recording and import it again."
            );
        }
        await documentFiles.VerifyOrRestoreAsync(documentRoot, existing.StoragePath, bytes, hash);
        return new RecordingImportResult(
            Summarize(existing, subject.DisplayName),
            AlreadyImported: true,
            ConsentReminder
        );
    }

    private static void RemovePending(PendingFolder.Pending file)
    {
        try
        {
            File.Delete(file.SourcePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "An imported recording's original could not be removed from the Pending folder.");
            throw new ToolException(
                $"The recording was imported, but the original in the Pending folder could not be removed ({ex.GetType().Name}). Delete '{file.FileName}' from the Pending folder by hand; importing it again changes nothing. The server log has the detail.",
                ex
            );
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The caller is already failing; the orphaned file is found by the document store verification.
        }
    }

    private (
        string Direction,
        string CapturedHow,
        string ConsentNote,
        string? Counterparty,
        string? Source,
        string? Notes
    ) Validate(RecordingImport r)
    {
        if (r.ExpiresOn is { } expires && expires <= clock.Today())
            throw new ToolException(
                $"The expiry date {expires:yyyy-MM-dd} is not in the future. Choose a later date, or leave it out to keep the recording until you delete it."
            );
        return (
            Pick(
                r.Direction,
                CallRecording.Directions,
                CallRecording.UnknownDirection,
                "direction"
            ),
            Pick(
                r.CapturedHow,
                CallRecording.CaptureMethods,
                CallRecording.UnknownCapture,
                "capturedHow"
            ),
            Text(r.ConsentNote, MaxConsent, "consentNote") ?? CallRecording.ConsentUnknown,
            Text(r.Counterparty, MaxText, "counterparty"),
            Text(r.Source, MaxText, "source"),
            Text(r.Notes, MaxNotes, "notes")
        );
    }

    private static string Pick(
        string? value,
        IReadOnlyList<string> allowed,
        string fallback,
        string name
    )
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        var match = allowed.FirstOrDefault(a =>
            a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)
        );
        return match
            ?? throw new ToolException(
                $"'{value}' is not a valid {name}. Use one of: {string.Join(", ", allowed)}, or leave it out."
            );
    }

    private static string? Text(string? value, int max, string name)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        if (trimmed.Length > max)
            throw new ToolException(
                $"{name} is {trimmed.Length} characters; the limit is {max}. Shorten it and try again."
            );
        return trimmed;
    }

    /// <summary>Finds the person or pet a call names and checks the caller may use them for this action.</summary>
    private async Task<(HouseholdCaller Caller, DataSubject Subject)> ResolveSubjectAsync(
        CoreDbContext core,
        string? subjectText,
        string tool,
        bool manage
    )
    {
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var wanted = subjectText?.Trim();
        if (string.IsNullOrEmpty(wanted) || wanted.Equals("me", StringComparison.OrdinalIgnoreCase))
        {
            if (caller.PersonId is not { } me)
                throw new ToolException(
                    "This login is not linked to a person, so 'me' has no call recordings. Name a person or pet, or link the login to a household person first."
                );
            var self = await core.DataSubjects.FirstAsync(s => s.Id == me);
            return (caller, self);
        }

        var candidates = (
            await core
                .DataSubjects.AsNoTracking()
                .Where(s => s.Kind == DataSubjectKind.Person || s.Kind == DataSubjectKind.Pet)
                .ToListAsync()
        ).ToList();
        var match = candidates.FirstOrDefault(s =>
            s.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase)
        )
            ?? candidates.SingleOrDefault(s =>
                s.DisplayName.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)
            );
        if (match is not null && await MayUseAsync(core, caller, match, manage))
            return (caller, match);

        await LogAsync(
            caller,
            PersonIdOf(match),
            tool,
            "denied",
            0
        );
        throw new ToolException(
            $"No person or pet named '{wanted}' is available to you for call recordings. Use list_health_people or list_pets to see names, and note that only a person and their guardians can use that person's recordings."
        );
    }

    private static async Task<bool> MayUseAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        DataSubject subject,
        bool manage
    )
    {
        if (subject.Kind == DataSubjectKind.Pet)
            return true;
        if (caller.PersonId is not { } me)
            return false;
        if (await HouseholdAccess.CanManageAsync(core, me, subject.Id))
            return true;
        return !manage && await HasRecordingsGrantAsync(core, me, subject.Id);
    }

    private static async Task<bool> CanManageAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        DataSubject subject
    ) => await MayUseAsync(core, caller, subject, manage: true);

    /// <summary>An active grant in the <c>recordings</c> domain, which a health grant never satisfies.</summary>
    private static async Task<bool> HasRecordingsGrantAsync(
        CoreDbContext core,
        Guid caller,
        Guid subject
    )
    {
        var now = DateTimeOffset.UtcNow;
        var grants = await core
            .AccessGrants.AsNoTracking()
            .Where(g => g.SubjectId == subject && g.GranteeId == caller && g.Domain == Domain)
            .ToListAsync();
        return grants.Any(g => g.IsActive(now));
    }

    private static async Task<List<DataSubject>> VisibleSubjectsAsync(
        CoreDbContext core,
        HouseholdCaller caller
    )
    {
        var subjects = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person || s.Kind == DataSubjectKind.Pet)
            .ToListAsync();
        var visible = new List<DataSubject>();
        foreach (var subject in subjects)
            if (await MayUseAsync(core, caller, subject, manage: false))
                visible.Add(subject);
        return visible;
    }

    // A refusal names whose data it was when that is a person, so they can see the attempt.
    private static Guid? PersonIdOf(DataSubject? subject) => subject is { Kind: DataSubjectKind.Person } ? subject.Id : null;

    // Whose recording an id is, whether or not the caller may see it. Only for naming them in the access log.
    internal async Task<Guid?> SubjectIdForAccessLogAsync(Guid recordingId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        return await core
            .CallRecordings.AsNoTracking()
            .Where(r => r.Id == recordingId)
            .Select(r => (Guid?)r.SubjectId)
            .SingleOrDefaultAsync();
    }

    private async Task LogAsync(
        HouseholdCaller caller,
        Guid? subjectId,
        string tool,
        string outcome,
        int count
    )
    {
        await using var logDb = await coreFactory.CreateDbContextAsync();
        await HouseholdAccess.WriteAccessLogAsync(
            logDb,
            caller,
            subjectId,
            Domain,
            tool,
            outcome,
            count
        );
    }

    private static CallRecordingAuditEntry AuditEntry(
        CallRecording recording,
        HouseholdCaller caller,
        string action
    )
    {
        var identity = AuditContext.Current;
        return new CallRecordingAuditEntry
        {
            RecordingId = recording.Id,
            SubjectId = recording.SubjectId,
            Action = action,
            Sha256 = recording.Sha256,
            SizeBytes = recording.SizeBytes,
            CallerPersonId = caller.PersonId,
            Actor = caller.Login,
            Origin = identity.Origin,
            RequestId = identity.RequestId,
        };
    }

    private RecordingSummary Summarize(CallRecording r, string subjectName) =>
        new(
            r.Id,
            r.SubjectId,
            subjectName,
            r.FileName,
            r.ContentType,
            r.SizeBytes,
            r.DurationSeconds,
            r.Counterparty,
            r.CalledAt,
            r.Direction,
            r.CapturedHow,
            r.Source,
            r.ConsentNote,
            r.Notes,
            r.ExpiresOn,
            r.ExpiresOn is { } expires && expires < clock.Today(),
            r.ImportedAt
        );
}
