using Sailfold.Core;
using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Health.Tools;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// Call recordings keep audio in the encrypted document store and metadata in the core schema. These tests cover the checks at the
/// import boundary, duplicate handling, who may see or change a recording, the separate recordings access domain, and delete.
/// </summary>
public sealed class CallRecordingTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateOnly Today = TimeProvider.System.Today();

    private (CallRecordingService Service, string Root) NewService(
        bool encrypted = true,
        ILocalRecordingTranscriber? transcriber = null
    )
    {
        var root = Path.Combine(fx.DocumentRoot, "rec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Pending"));
        var files = encrypted
            ? new DocumentFiles(RandomNumberGenerator.GetBytes(32))
            : new DocumentFiles();
        return (
            new CallRecordingService(
                fx.Get<IDbContextFactory<CoreDbContext>>(),
                root,
                files,
                transcriber
            ),
            root
        );
    }

    private static string Stage(string root, string name, byte[] bytes)
    {
        File.WriteAllBytes(Path.Combine(root, "Pending", name), bytes);
        return name;
    }

    private static RecordingImport Req(
        string? subject,
        string file,
        string? counterparty = null,
        DateTimeOffset? calledAt = null,
        DateOnly? expires = null,
        string? direction = null,
        string? consent = null
    ) => new(subject, file, counterparty, calledAt, direction, null, null, consent, null, expires);

    private Guid NewPet()
    {
        using var core = fx.Core();
        var pet = new DataSubject
        {
            Kind = DataSubjectKind.Pet,
            DisplayName = "Pet-" + Guid.NewGuid().ToString("N")[..8],
        };
        core.DataSubjects.Add(pet);
        core.SaveChanges();
        return pet.Id;
    }

    private string NameOf(Guid subject)
    {
        using var core = fx.Core();
        return core.DataSubjects.Single(s => s.Id == subject).DisplayName;
    }

    private void MakeGuardian(Guid guardian, Guid child)
    {
        using var core = fx.Core();
        core.Guardianships.Add(
            new Guardianship
            {
                GuardianId = guardian,
                ChildId = child,
                StartsOn = Today.AddDays(-1),
            }
        );
        core.SaveChanges();
    }

    private void Grant(Guid subject, Guid grantee, string domain, bool sensitive = false)
    {
        using var core = fx.Core();
        core.AccessGrants.Add(
            new AccessGrant
            {
                SubjectId = subject,
                GranteeId = grantee,
                Domain = domain,
                IncludesSensitive = sensitive,
            }
        );
        core.SaveChanges();
    }

    /// <summary>Transcripts inherit recording grants and cascade on deletion. Retrying does not repeat inference.</summary>
    [DbFact]
    public async Task Transcript_search_is_authorized_and_delete_removes_the_transcript()
    {
        var phrase = "synthetic beacon " + Guid.NewGuid().ToString("N") + " with 100% battery";
        var worker = new StubTranscriber(
            (_, _, _) =>
                Task.FromResult(
                    new LocalTranscript(phrase, "fixture local engine", "fixture model", "en")
                )
        );
        var (svc, root) = NewService(transcriber: worker);
        var owner = fx.NewPerson();
        var healthReader = fx.NewPerson();
        var recordingReader = fx.NewPerson();
        Grant(owner.Id, healthReader.Id, "health");
        Grant(owner.Id, recordingReader.Id, CallRecordingService.Domain);
        Guid id;
        using (DbFixture.As(owner.Login))
        {
            var audio = SyntheticAudio.M4a(83);
            id = (await svc.ImportAsync(Req("me", Stage(root, "fixture-audio.m4a", audio))))
                .Recording
                .Id;
            Assert.Null(await svc.ReadTranscriptAsync(id));
            var first = await svc.TranscribeAsync(id);
            Assert.True(first.MachineGenerated);
            Assert.Equal(phrase, first.Text);
            Assert.Equal(
                first.GeneratedAt.ToUnixTimeMilliseconds(),
                (await svc.TranscribeAsync(id)).GeneratedAt.ToUnixTimeMilliseconds()
            );
            Assert.Equal(1, worker.Calls);
            var normal = await svc.ListAsync(new RecordingQuery(null, phrase, null, null));
            Assert.DoesNotContain(normal, item => item.Id == id);
            var found = await svc.ListAsync(
                new RecordingQuery("me", "100%", null, null, SearchTranscripts: true)
            );
            Assert.Equal(id, Assert.Single(found).Id);
            Assert.DoesNotContain(phrase, JsonSerializer.Serialize(found));
            Assert.Empty(
                await svc.ListAsync(
                    new RecordingQuery("me", "10%", null, null, SearchTranscripts: true)
                )
            );
        }

        using (DbFixture.As(healthReader.Login))
        {
            var denied = await Assert.ThrowsAsync<ToolException>(() => svc.ReadTranscriptAsync(id));
            Assert.Contains("list_call_recordings", denied.Message);
            Assert.DoesNotContain(phrase, denied.Message);
            await Assert.ThrowsAsync<ToolException>(() => svc.TranscribeAsync(id));
            Assert.Empty(
                await svc.ListAsync(
                    new RecordingQuery(null, phrase, null, null, SearchTranscripts: true)
                )
            );
        }

        using (DbFixture.As(recordingReader.Login))
        {
            Assert.Equal(phrase, (await svc.ReadTranscriptAsync(id))!.Text);
            Assert.Equal(
                id,
                Assert
                    .Single(
                        await svc.ListAsync(
                            new RecordingQuery(
                                owner.Name,
                                phrase,
                                null,
                                null,
                                SearchTranscripts: true
                            )
                        )
                    )
                    .Id
            );
        }

        using (DbFixture.As(owner.Login))
        {
            await using var core = fx.Core();
            var logs = await core
                .AccessLog.Where(e =>
                    e.SubjectId == owner.Id && e.Tool == "get_call_recording_transcript"
                )
                .ToListAsync();
            Assert.Contains(logs, e =>
                e.Domain == CallRecordingService.Domain && e.Outcome == "allowed"
            );
            await svc.DeleteAsync(id);
            Assert.False(await core.RecordingTranscripts.AnyAsync(t => t.RecordingId == id));
            await Assert.ThrowsAsync<ToolException>(() => svc.ReadTranscriptAsync(id));
        }
    }

    /// <summary>A damaged recording names the document store's cause on playback and transcription, with a next step.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task A_damaged_recording_says_why_it_could_not_be_read()
    {
        var worker = new StubTranscriber(
            (_, _, _) => throw new InvalidOperationException("The damaged audio must not reach the worker.")
        );
        var (svc, root) = NewService(transcriber: worker);
        var owner = fx.NewPerson();
        using var caller = DbFixture.As(owner.Login);
        var id = (
            await svc.ImportAsync(Req("me", Stage(root, "fixture-damaged.wav", SyntheticAudio.Wav(2))))
        )
            .Recording
            .Id;
        await using var core = fx.Core();
        var row = await core.CallRecordings.AsNoTracking().SingleAsync(r => r.Id == id);
        await File.WriteAllBytesAsync(
            DocumentFiles.ResolveStoredPath(root, row.StoragePath),
            [1, 2, 3]
        );

        foreach (var read in new Func<Task>[] { () => svc.ReadAudioAsync(id), () => svc.TranscribeAsync(id) })
        {
            var failed = await Assert.ThrowsAsync<ToolException>(read);
            var cause = Assert.IsType<DocumentFileException>(failed.InnerException);
            Assert.Contains(cause.Message, failed.Message);
            Assert.Contains("Ask the operator", failed.Message);
        }
    }

    /// <summary>A failed inference does not alter source audio, and invalid search input has an actionable error.</summary>
    [DbFact]
    public async Task Transcript_worker_failure_leaves_source_and_no_transcript()
    {
        var worker = new StubTranscriber(
            (_, _, _) =>
                throw new ToolException(
                    "Fixture worker stopped. Check the local configuration and retry."
                )
        );
        var (svc, root) = NewService(transcriber: worker);
        var owner = fx.NewPerson();
        using var caller = DbFixture.As(owner.Login);
        var id = (
            await svc.ImportAsync(Req("me", Stage(root, "fixture-call.wav", SyntheticAudio.Wav(1))))
        )
            .Recording
            .Id;
        await using var core = fx.Core();
        var row = await core.CallRecordings.AsNoTracking().SingleAsync(r => r.Id == id);
        var path = DocumentFiles.ResolveStoredPath(root, row.StoragePath);
        var before = await File.ReadAllBytesAsync(path);
        var stopped = await Assert.ThrowsAsync<ToolException>(() => svc.TranscribeAsync(id));
        Assert.Contains(
            "check the local configuration",
            stopped.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Null(await svc.ReadTranscriptAsync(id));
        var empty = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ListAsync(new RecordingQuery(null, " ", null, null, SearchTranscripts: true))
        );
        Assert.Contains("1 to 200 characters", empty.Message);
    }

    private sealed class StubTranscriber(
        Func<byte[], string, CancellationToken, Task<LocalTranscript>> transcribe
    ) : ILocalRecordingTranscriber
    {
        public int Calls { get; private set; }

        public Task<LocalTranscript> TranscribeAsync(
            byte[] audio,
            string contentType,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return transcribe(audio, contentType, cancellationToken);
        }
    }

    /// <summary>A recording is stored encrypted, linked to the person, listed with its metadata and audited, and the staged file is removed.</summary>
    [DbFact]
    public async Task A_recording_is_stored_encrypted_linked_to_the_person_and_listed_with_its_metadata()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        var audio = SyntheticAudio.M4a(90);
        var file = Stage(root, "clinic.m4a", audio);
        var called = new DateTimeOffset(2026, 12, 1, 15, 30, 0, TimeSpan.Zero);

        using var _ = DbFixture.As(me.Login);
        var result = await svc.ImportAsync(
            Req("me", file, "Maple Vet Clinic", called, Today.AddDays(30), "outgoing")
        );

        Assert.False(result.AlreadyImported);
        Assert.Equal(90, result.Recording.DurationSeconds);
        Assert.Equal("audio/mp4", result.Recording.ContentType);
        Assert.Equal(me.Id, result.Recording.SubjectId);
        Assert.Equal("unknown", result.Recording.ConsentNote);
        Assert.Contains("never blocks", result.ConsentReminder);
        Assert.False(File.Exists(Path.Combine(root, "Pending", file)));

        using var core = fx.Core();
        var row = await core.CallRecordings.SingleAsync(r => r.Id == result.Recording.Id);
        var stored = await File.ReadAllBytesAsync(Path.Combine(root, row.StoragePath));
        Assert.NotEqual(audio, stored);
        Assert.Equal(-1, stored.AsSpan().IndexOf(audio.AsSpan(audio.Length - 200, 64)));
        var audit = await core.CallRecordingAudit.SingleAsync(a => a.RecordingId == row.Id);
        Assert.Equal(CallRecordingAuditEntry.Imported, audit.Action);
        Assert.Equal(row.Sha256, audit.Sha256);

        var listed = Assert.Single(
            await svc.ListAsync(new RecordingQuery("me", "maple", null, null))
        );
        Assert.Equal("Maple Vet Clinic", listed.Counterparty);
        Assert.Equal(called, listed.CalledAt);
        Assert.Equal("outgoing", listed.Direction);
        Assert.Equal(Today.AddDays(30), listed.ExpiresOn);
        Assert.False(listed.Expired);
    }

    /// <summary>Importing the same bytes again adds no row, no audit entry and no file, and still clears the staged copy.</summary>
    [DbFact]
    public async Task Importing_the_same_file_twice_adds_nothing()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        var audio = SyntheticAudio.Wav(2);

        using var _ = DbFixture.As(me.Login);
        var first = await svc.ImportAsync(Req("me", Stage(root, "a.wav", audio)));
        var second = await svc.ImportAsync(Req("me", Stage(root, "copy-of-a.wav", audio)));

        Assert.True(second.AlreadyImported);
        Assert.Equal(first.Recording.Id, second.Recording.Id);
        Assert.False(File.Exists(Path.Combine(root, "Pending", "copy-of-a.wav")));
        using var core = fx.Core();
        Assert.Equal(1, await core.CallRecordings.CountAsync(r => r.SubjectId == me.Id));
        Assert.Equal(1, await core.CallRecordingAudit.CountAsync(a => a.SubjectId == me.Id));
        Assert.Single(
            Directory.GetFiles(Path.Combine(root, "recordings"), "*", SearchOption.AllDirectories)
        );
    }

    /// <summary>If the stored file went missing, importing the same recording again restores it from the new copy.</summary>
    [DbFact]
    public async Task Importing_a_recording_again_restores_a_missing_stored_file()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        var audio = SyntheticAudio.Wav(2);

        using var _ = DbFixture.As(me.Login);
        var first = await svc.ImportAsync(Req("me", Stage(root, "a.wav", audio)));
        using (var core = fx.Core())
        {
            var path = Path.Combine(
                root,
                (await core.CallRecordings.SingleAsync(r => r.Id == first.Recording.Id)).StoragePath
            );
            File.Delete(path);
        }
        var again = await svc.ImportAsync(Req("me", Stage(root, "a.wav", audio)));

        Assert.True(again.AlreadyImported);
        Assert.Single(
            Directory.GetFiles(Path.Combine(root, "recordings"), "*", SearchOption.AllDirectories)
        );
    }

    /// <summary>The same file cannot be stored for a second subject, and the refusal does not reveal who already has it.</summary>
    [DbFact]
    public async Task The_same_file_for_another_subject_is_refused_without_naming_the_first_subject()
    {
        var (svc, root) = NewService();
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        var audio = SyntheticAudio.Wav(2);
        using (DbFixture.As(first.Login))
            await svc.ImportAsync(Req("me", Stage(root, "a.wav", audio)));

        using var _ = DbFixture.As(second.Login);
        var error = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", Stage(root, "b.wav", audio)))
        );

        Assert.DoesNotContain(first.Name, error.Message);
        Assert.Contains("delete_call_recording", error.Message);
        Assert.True(File.Exists(Path.Combine(root, "Pending", "b.wav")));
    }

    /// <summary>Without document encryption the import is refused, names the setting and leaves the staged file alone.</summary>
    [DbFact]
    public async Task Import_is_refused_without_document_encryption_and_names_the_setting()
    {
        var (svc, root) = NewService(encrypted: false);
        var me = fx.NewPerson();
        var file = Stage(root, "a.wav", SyntheticAudio.Wav(1));

        using var _ = DbFixture.As(me.Login);
        var error = await Assert.ThrowsAsync<ToolException>(() => svc.ImportAsync(Req("me", file)));

        Assert.Contains("Sailfold:Documents:EncryptionKeySecretId", error.Message);
        Assert.Contains("docs/document-encryption.md", error.Message);
        Assert.True(File.Exists(Path.Combine(root, "Pending", file)));
        using var core = fx.Core();
        Assert.Equal(0, await core.CallRecordings.CountAsync(r => r.SubjectId == me.Id));
    }

    /// <summary>Each rejected input names its cause and next step, and nothing is stored.</summary>
    [DbFact]
    public async Task Rejected_files_and_values_name_the_cause_and_store_nothing()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);

        var unsupported = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", Stage(root, "a.ogg", SyntheticAudio.Wav(1))))
        );
        Assert.Contains("Allowed: .mp3, .m4a, .wav", unsupported.Message);

        var mismatch = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", Stage(root, "b.m4a", SyntheticAudio.Wav(1))))
        );
        Assert.Contains("'.m4a'", mismatch.Message);
        Assert.Contains(".wav", mismatch.Message);

        var missing = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", "nope.m4a"))
        );
        Assert.Contains("nope.m4a", missing.Message);
        Assert.Contains("Pending folder", missing.Message);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.ImportAsync(Req("me", "..\\..\\secret.m4a"))
        );

        var big = Path.Combine(root, "Pending", "big.wav");
        using (var stream = File.Create(big))
            stream.SetLength(51L * 1024 * 1024);
        var oversized = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", "big.wav"))
        );
        Assert.Contains("larger than 50 MB", oversized.Message);

        var ok = Stage(root, "ok.wav", SyntheticAudio.Wav(1));
        var direction = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", ok, direction: "sideways"))
        );
        Assert.Contains("incoming, outgoing, unknown", direction.Message);
        var expired = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", ok, expires: Today))
        );
        Assert.Contains("not in the future", expired.Message);
        var consent = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req("me", ok, consent: new string('x', 501)))
        );
        Assert.Contains("limit is 500", consent.Message);

        using var core = fx.Core();
        Assert.Equal(0, await core.CallRecordings.CountAsync(r => r.SubjectId == me.Id));
    }

    /// <summary>A consent note of any wording, or none, never blocks an import.</summary>
    [DbFact]
    public async Task A_consent_note_is_kept_and_never_blocks_the_import()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();

        using var _ = DbFixture.As(me.Login);
        var told = await svc.ImportAsync(
            Req(
                "me",
                Stage(root, "a.wav", SyntheticAudio.Wav(1)),
                consent: "announced by phone app"
            )
        );
        var none = await svc.ImportAsync(Req("me", Stage(root, "b.wav", SyntheticAudio.Wav(1))));

        Assert.Equal("announced by phone app", told.Recording.ConsentNote);
        Assert.Equal("unknown", none.Recording.ConsentNote);
    }

    /// <summary>A stored file that cannot be removed leaves the recording in place, and the message gives the cause, not the host path.</summary>
    [DbFact]
    public async Task Delete_that_cannot_remove_the_audio_file_changes_nothing()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);
        var id = (await svc.ImportAsync(Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1))))).Recording.Id;
        await using var core = fx.Core();
        var path = Path.Combine(root, (await core.CallRecordings.SingleAsync(r => r.Id == id)).StoragePath);
        // A folder where the file was cannot be deleted as a file, on any operating system.
        File.Delete(path);
        Directory.CreateDirectory(path);

        var error = await Assert.ThrowsAsync<ToolException>(() => svc.DeleteAsync(id));

        Assert.Contains("was not deleted", error.Message);
        var cause = Assert.IsType<DocumentFileException>(error.InnerException);
        Assert.Contains("points at a folder", cause.Message);
        Assert.Contains(cause.Message, error.Message);
        Assert.Contains("server log", error.Message);
        Assert.DoesNotContain(root, error.Message);
        Assert.True(await core.CallRecordings.AnyAsync(r => r.Id == id));
    }

    /// <summary>With the document store folder missing, the audio cannot be shown to be gone, so the record is kept.</summary>
    [DbFact]
    public async Task Delete_with_a_missing_document_store_changes_nothing()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);
        var id = (await svc.ImportAsync(Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1))))).Recording.Id;
        await using var core = fx.Core();
        Directory.Move(root, root + "-moved");

        var error = await Assert.ThrowsAsync<ToolException>(() => svc.DeleteAsync(id));

        Assert.Contains("was not deleted", error.Message);
        Assert.Contains(DocumentFiles.RootKey, error.Message);
        Assert.DoesNotContain(root, error.Message);
        Assert.True(await core.CallRecordings.AnyAsync(r => r.Id == id));
        Directory.Move(root + "-moved", root);
    }

    /// <summary>Deleting a recording also removes a temporary copy an interrupted write left beside its file.</summary>
    [DbFact]
    public async Task Delete_removes_temporary_copies_beside_the_audio_file()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);
        var id = (await svc.ImportAsync(Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1))))).Recording.Id;
        await using var core = fx.Core();
        var path = Path.Combine(root, (await core.CallRecordings.SingleAsync(r => r.Id == id)).StoragePath);
        var copy = path + ".synthetic.tmp";
        File.WriteAllText(copy, "synthetic");

        await svc.DeleteAsync(id);

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(copy));
    }

    /// <summary>A staged original that cannot be removed is reported after the import, without its host path.</summary>
    [DbFact]
    public async Task Import_reports_a_pending_original_it_cannot_remove()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        var pending = Path.Combine(root, "Pending");
        var file = Stage(root, "a.wav", SyntheticAudio.Wav(1));
        // Windows refuses to delete a read-only file; elsewhere the folder's write permission decides.
        if (OperatingSystem.IsWindows())
            File.SetAttributes(Path.Combine(pending, file), FileAttributes.ReadOnly);
        else
            File.SetUnixFileMode(pending, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            using var _ = DbFixture.As(me.Login);
            var error = await Assert.ThrowsAsync<ToolException>(() => svc.ImportAsync(Req("me", file)));

            Assert.Contains("was imported", error.Message);
            Assert.Contains(nameof(UnauthorizedAccessException), error.Message);
            Assert.Contains("server log", error.Message);
            Assert.DoesNotContain(root, error.Message);
            await using var core = fx.Core();
            Assert.Equal(1, await core.CallRecordings.CountAsync(r => r.SubjectId == me.Id));
        }
        finally
        {
            if (OperatingSystem.IsWindows())
                File.SetAttributes(Path.Combine(pending, file), FileAttributes.Normal);
            else
                File.SetUnixFileMode(pending, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Another adult cannot import for, list or delete a person's recordings, and every refusal is logged against that person.</summary>
    [DbFact]
    public async Task Another_adult_cannot_import_list_or_delete_a_persons_recordings()
    {
        var (svc, root) = NewService();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        Guid recordingId;
        using (DbFixture.As(owner.Login))
            recordingId = (
                await svc.ImportAsync(Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1))))
            )
                .Recording
                .Id;

        using var _ = DbFixture.As(other.Login);
        var import = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ImportAsync(Req(owner.Name, Stage(root, "b.wav", SyntheticAudio.Wav(1))))
        );
        var list = await Assert.ThrowsAsync<ToolException>(() =>
            svc.ListAsync(new RecordingQuery(owner.Name, null, null, null))
        );
        var delete = await Assert.ThrowsAsync<ToolException>(() => svc.DeleteAsync(recordingId));
        Assert.Null(await svc.ReadAudioAsync(recordingId));
        Assert.Null(await svc.ReadAudioAsync(recordingId, web: true));
        await Assert.ThrowsAsync<ToolException>(() => svc.ReadTranscriptAsync(recordingId));
        var attachments = new AttachmentStore(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            [new CallRecordingAttachmentTargets(svc)],
            root,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        await Assert.ThrowsAsync<ToolException>(() =>
            attachments.AddAsync(CallRecordingAttachmentTargets.Kind, recordingId, "a.jpg", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0], null)
        );

        Assert.Contains("only a person and their guardians", import.Message);
        Assert.Equal(import.Message, list.Message);
        Assert.Contains("list_call_recordings", delete.Message);
        Assert.Empty(
            await svc.ListAsync(new RecordingQuery(null, null, null, null))
                .ContinueWith(t => t.Result.Where(r => r.SubjectId == owner.Id))
        );
        using var core = fx.Core();
        var denied = await core
            .AccessLog.Where(a =>
                a.SubjectId == owner.Id && a.Domain == "recordings" && a.Outcome == "denied"
            )
            .Select(a => a.Tool)
            .ToListAsync();
        Assert.Contains("import_call_recording", denied);
        Assert.Contains("list_call_recordings", denied);
        Assert.Contains("delete_call_recording", denied);
        Assert.Contains("mobile_call_recording_playback", denied);
        Assert.Contains("web_call_recording_playback", denied);
        Assert.Contains("get_call_recording_transcript", denied);
        Assert.Contains("add_attachment", denied);
        Assert.NotNull(await core.CallRecordings.FindAsync(recordingId));
    }

    /// <summary>An active guardian manages the child's recordings; a guardian of someone else does not.</summary>
    [DbFact]
    public async Task A_guardian_manages_the_childs_recordings_and_nobody_else_does()
    {
        var (svc, root) = NewService();
        var child = fx.NewPerson("Child");
        var guardian = fx.NewPerson("Guardian");
        var stranger = fx.NewPerson("Stranger");
        MakeGuardian(guardian.Id, child.Id);

        Guid id;
        using (DbFixture.As(guardian.Login))
        {
            var imported = await svc.ImportAsync(
                Req(child.Name, Stage(root, "a.wav", SyntheticAudio.Wav(1)), "School office")
            );
            id = imported.Recording.Id;
            Assert.Equal(child.Id, imported.Recording.SubjectId);
            Assert.Single(await svc.ListAsync(new RecordingQuery(child.Name, null, null, null)));
        }
        using (DbFixture.As(stranger.Login))
            await Assert.ThrowsAsync<ToolException>(() => svc.DeleteAsync(id));
        using (DbFixture.As(guardian.Login))
            Assert.Equal(id, (await svc.DeleteAsync(id)).Id);
    }

    /// <summary>A health grant, even one that includes sensitive records, never exposes recordings; only a recordings grant does, and only to read.</summary>
    [DbFact]
    public async Task Only_a_recordings_grant_exposes_recordings_and_a_health_grant_does_not()
    {
        var (svc, root) = NewService();
        var owner = fx.NewPerson("Owner");
        var viewer = fx.NewPerson("Viewer");
        Guid id;
        using (DbFixture.As(owner.Login))
            id = (
                await svc.ImportAsync(
                    Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1)), "Clinic")
                )
            )
                .Recording
                .Id;
        Grant(owner.Id, viewer.Id, "health", sensitive: true);

        var sharing = new RecordingShareTools(fx.Get<IDbContextFactory<CoreDbContext>>());
        using (DbFixture.As(viewer.Login))
            await Assert.ThrowsAsync<ToolException>(() =>
                svc.ListAsync(new RecordingQuery(owner.Name, null, null, null))
            );

        Guid shareId;
        using (DbFixture.As(owner.Login))
        {
            var results = await Task.WhenAll(
                sharing.ShareAsync(viewer.Name, confirmedAdult: true),
                sharing.ShareAsync(viewer.Name.ToUpperInvariant(), confirmedAdult: true)
            );
            using var firstShare = JsonDocument.Parse(results[0]);
            using var retry = JsonDocument.Parse(results[1]);
            shareId = firstShare.RootElement.GetProperty("shareId").GetGuid();
            Assert.Equal(shareId, retry.RootElement.GetProperty("shareId").GetGuid());
            using var outgoing = JsonDocument.Parse(await sharing.ListAsync());
            Assert.True(
                Assert
                    .Single(outgoing.RootElement.GetProperty("shares").EnumerateArray())
                    .GetProperty("owned")
                    .GetBoolean()
            );
            await Assert.ThrowsAsync<McpException>(() =>
                fx.Get<HealthTools>().RevokeHealthShare(shareId.ToString())
            );
        }

        using (DbFixture.As(viewer.Login))
        {
            using var incoming = JsonDocument.Parse(await sharing.ListAsync());
            Assert.False(
                Assert
                    .Single(incoming.RootElement.GetProperty("shares").EnumerateArray())
                    .GetProperty("owned")
                    .GetBoolean()
            );
            var seen = Assert.Single(
                await svc.ListAsync(new RecordingQuery(owner.Name, null, null, null))
            );
            Assert.Equal(id, seen.Id);
            await Assert.ThrowsAsync<ToolException>(() => svc.DeleteAsync(id));
            await Assert.ThrowsAsync<ToolException>(() =>
                svc.ImportAsync(Req(owner.Name, Stage(root, "b.wav", SyntheticAudio.Wav(1))))
            );
            var denied = await Assert.ThrowsAsync<McpException>(() =>
                sharing.RevokeAsync(shareId.ToString())
            );
            Assert.Contains("owned share ID", denied.Message);
        }

        var other = fx.NewPerson();
        using (DbFixture.As(other.Login))
        {
            using var unrelated = JsonDocument.Parse(await sharing.ListAsync());
            Assert.Empty(unrelated.RootElement.GetProperty("shares").EnumerateArray());
            await Assert.ThrowsAsync<ToolException>(() =>
                svc.ListAsync(new RecordingQuery(owner.Name, null, null, null))
            );
        }

        using (DbFixture.As(owner.Login))
            await Task.WhenAll(
                sharing.RevokeAsync(shareId.ToString()),
                sharing.RevokeAsync(shareId.ToString())
            );

        using (DbFixture.As(viewer.Login))
        {
            using var incoming = JsonDocument.Parse(await sharing.ListAsync());
            Assert.Empty(incoming.RootElement.GetProperty("shares").EnumerateArray());
            await Assert.ThrowsAsync<ToolException>(() =>
                svc.ListAsync(new RecordingQuery(owner.Name, null, null, null))
            );
        }

        using var core = fx.Core();
        var events = await core.GrantEvents.Where(e => e.GrantId == shareId).ToListAsync();
        Assert.Equal(new[] { "created", "revoked" }, events.Select(e => e.Action).Order());
        Assert.All(events, e =>
        {
            Assert.Equal(owner.Id, e.ActorPersonId);
            Assert.Equal(viewer.Id, e.GranteeId);
            Assert.Equal(CallRecordingService.Domain, e.Domain);
            Assert.Null(e.Note);
        });
        Assert.Contains(
            await core
                .AccessLog.Where(a => a.SubjectId == owner.Id && a.CallerPersonId == viewer.Id)
                .ToListAsync(),
            a => a.Outcome == "allowed" && a.Tool == "list_call_recordings" && a.Count == 1
        );
    }

    /// <summary>Share management validates its local identity, consent, distinct adult recipient, and share ID.</summary>
    [DbFact]
    public async Task Recording_share_tools_explain_why_invalid_grants_and_revocations_are_refused()
    {
        var sharing = new RecordingShareTools(fx.Get<IDbContextFactory<CoreDbContext>>());
        var owner = fx.NewPerson();
        var child = fx.NewPerson();
        MakeGuardian(owner.Id, child.Id);
        var pet = NewPet();
        using var core = fx.Core();
        var unlinked = new DataSubject
        {
            Kind = DataSubjectKind.Person,
            DisplayName = Guid.NewGuid().ToString(),
        };
        core.DataSubjects.Add(unlinked);
        await core.SaveChangesAsync();

        using (DbFixture.As("https://test.example/unlinked"))
        {
            var noLogin = await Assert.ThrowsAsync<McpException>(() => sharing.ListAsync());
            Assert.Contains("administrator to link it", noLogin.Message);
        }

        using (DbFixture.As(owner.Login))
        {
            foreach (
                var (name, confirmed, explanation) in new[]
                {
                    (child.Name, false, "explicit confirmation"),
                    (" ", true, "exact household display name"),
                    (owner.Name, true, "different adult"),
                    (child.Name, true, "active guardian"),
                    (NameOf(pet), true, "exactly one person"),
                    (unlinked.DisplayName, true, "no linked household login"),
                }
            )
            {
                var error = await Assert.ThrowsAsync<McpException>(() =>
                    sharing.ShareAsync(name, confirmed)
                );
                Assert.Contains(explanation, error.Message);
                Assert.Contains("retry", error.Message);
            }

            var badId = await Assert.ThrowsAsync<McpException>(() =>
                sharing.RevokeAsync("invalid")
            );
            Assert.Contains("must be a GUID", badId.Message);
            Assert.Contains("list_call_recording_shares", badId.Message);
        }
        Assert.False(await core.AccessGrants.AnyAsync(g => g.SubjectId == owner.Id));
        Assert.False(await core.GrantEvents.AnyAsync(g => g.SubjectId == owner.Id));
        Assert.All(
            new[]
            {
                "share_call_recordings",
                "list_call_recording_shares",
                "revoke_call_recording_share",
            },
            tool =>
            {
                Assert.False(GatewayPolicy.Allows("read", tool));
                Assert.False(GatewayPolicy.Allows("write", tool));
            }
        );
    }

    /// <summary>Pet recordings belong to the household: any linked member can import, list and delete them, and an unlinked login can still list them.</summary>
    [DbFact]
    public async Task Pet_recordings_are_available_to_household_members()
    {
        var (svc, root) = NewService();
        var pet = NewPet();
        var petName = NameOf(pet);
        var member = fx.NewPerson();

        Guid id;
        using (DbFixture.As(member.Login))
        {
            var imported = await svc.ImportAsync(
                Req(petName, Stage(root, "a.wav", SyntheticAudio.Wav(1)), "Vet")
            );
            id = imported.Recording.Id;
            Assert.Equal(petName, imported.Recording.Subject);
        }
        using (DbFixture.As("https://test.example/|nobody|" + Guid.NewGuid().ToString("N")))
            Assert.Single(await svc.ListAsync(new RecordingQuery(petName, null, null, null)));
        using (DbFixture.As(member.Login))
            await svc.DeleteAsync(id);
    }

    /// <summary>A login not linked to a person cannot use "me" and is told how to fix that.</summary>
    [DbFact]
    public async Task An_unlinked_login_cannot_use_me_and_is_told_what_to_do()
    {
        var (svc, root) = NewService();
        var file = Stage(root, "a.wav", SyntheticAudio.Wav(1));

        using var _ = DbFixture.As(
            "https://test.example/|unlinked|" + Guid.NewGuid().ToString("N")
        );
        var error = await Assert.ThrowsAsync<ToolException>(() => svc.ImportAsync(Req("me", file)));

        Assert.Contains("not linked to a person", error.Message);
        Assert.Contains("link the login", error.Message);
    }

    /// <summary>Delete removes the file and row and leaves an audit entry that holds only the hash and size, and a second delete is refused.</summary>
    [DbFact]
    public async Task Delete_removes_the_audio_and_metadata_and_audits_without_content()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);
        var imported = await svc.ImportAsync(
            Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1)), "Secret Clinic")
        );
        string path;
        string hash;
        using (var core = fx.Core())
        {
            var row = await core.CallRecordings.SingleAsync(r => r.Id == imported.Recording.Id);
            path = Path.Combine(root, row.StoragePath);
            hash = row.Sha256;
        }
        Assert.True(File.Exists(path));

        var deleted = await svc.DeleteAsync(imported.Recording.Id);

        Assert.Equal(imported.Recording.Id, deleted.Id);
        Assert.False(File.Exists(path));
        using (var core = fx.Core())
        {
            Assert.False(await core.CallRecordings.AnyAsync(r => r.Id == deleted.Id));
            var entries = await core
                .CallRecordingAudit.Where(a => a.RecordingId == deleted.Id)
                .OrderBy(a => a.At)
                .ToListAsync();
            Assert.Equal(
                [CallRecordingAuditEntry.Imported, CallRecordingAuditEntry.Deleted],
                entries.Select(e => e.Action)
            );
            Assert.All(entries, e => Assert.Equal(hash, e.Sha256));
        }
        await Assert.ThrowsAsync<ToolException>(() => svc.DeleteAsync(deleted.Id));
        Assert.Empty(await svc.ListAsync(new RecordingQuery("me", null, null, null)));
    }

    /// <summary>Audit entries cannot be changed or removed, even by a direct statement.</summary>
    [DbFact]
    public async Task Audit_entries_cannot_be_updated_or_deleted()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);
        var imported = await svc.ImportAsync(
            Req("me", Stage(root, "a.wav", SyntheticAudio.Wav(1)))
        );

        using var core = fx.Core();
        var update = await Assert.ThrowsAnyAsync<Exception>(() =>
            core.Database.ExecuteSqlAsync(
                $"UPDATE calls.audit SET actor = 'x' WHERE recording_id = {imported.Recording.Id}"
            )
        );
        var delete = await Assert.ThrowsAnyAsync<Exception>(() =>
            core.Database.ExecuteSqlAsync(
                $"DELETE FROM calls.audit WHERE recording_id = {imported.Recording.Id}"
            )
        );

        Assert.Contains("append-only", (update.InnerException ?? update).Message);
        Assert.Contains("append-only", (delete.InnerException ?? delete).Message);
        Assert.IsType<PostgresException>(update.InnerException ?? update);
    }

    /// <summary>List filters by text and call date, orders newest call first and flags a recording whose expiry date has passed.</summary>
    [DbFact]
    public async Task List_searches_metadata_orders_newest_first_and_flags_expired_recordings()
    {
        var (svc, root) = NewService();
        var me = fx.NewPerson();
        using var _ = DbFixture.As(me.Login);
        var older = await svc.ImportAsync(
            Req(
                "me",
                Stage(root, "a.wav", SyntheticAudio.Wav(1)),
                "Pharmacy",
                new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero),
                Today.AddDays(5)
            )
        );
        var newer = await svc.ImportAsync(
            Req(
                "me",
                Stage(root, "b.wav", SyntheticAudio.Wav(1)),
                "Insurer",
                new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero)
            )
        );
        using (var core = fx.Core())
            await core
                .CallRecordings.Where(r => r.Id == older.Recording.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresOn, Today.AddDays(-1)));

        var all = await svc.ListAsync(new RecordingQuery("me", null, null, null));
        Assert.Equal([newer.Recording.Id, older.Recording.Id], all.Select(r => r.Id));
        Assert.True(all[1].Expired);
        Assert.False(all[0].Expired);

        Assert.Equal(
            older.Recording.Id,
            Assert.Single(await svc.ListAsync(new RecordingQuery("me", "pharm", null, null))).Id
        );
        Assert.Equal(
            newer.Recording.Id,
            Assert
                .Single(
                    await svc.ListAsync(
                        new RecordingQuery(
                            "me",
                            null,
                            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                            null
                        )
                    )
                )
                .Id
        );
        Assert.Empty(await svc.ListAsync(new RecordingQuery("me", "100%_match", null, null)));
    }

    /// <summary>The tools turn a bad argument into an error that names the cause and the next step, and import is never remote.</summary>
    [DbFact]
    public async Task Tools_explain_bad_arguments_and_import_is_not_offered_remotely()
    {
        var (svc, _) = NewService();
        var tools = new CallRecordingTools(svc);
        var me = fx.NewPerson();

        using var _ = DbFixture.As(me.Login);
        var badId = await Assert.ThrowsAsync<McpException>(() => tools.DeleteAsync("not-a-guid"));
        var badDate = await Assert.ThrowsAsync<McpException>(() =>
            tools.ListAsync(from: "last tuesday")
        );
        var badExpiry = await Assert.ThrowsAsync<McpException>(() =>
            tools.ImportAsync("a.wav", expiresOn: "12/31/2027")
        );

        Assert.Contains("list_call_recordings", badId.Message);
        Assert.Contains("yyyy-MM-dd", badDate.Message);
        Assert.Contains("yyyy-MM-dd", badExpiry.Message);
        Assert.True(GatewayPolicy.Allows("read", "list_call_recordings"));
        Assert.False(GatewayPolicy.Allows("read", "delete_call_recording"));
        Assert.True(GatewayPolicy.Allows("write", "delete_call_recording"));
        Assert.False(GatewayPolicy.Allows("write", "import_call_recording"));
        foreach (
            var localTool in new[]
            {
                "transcribe_call_recording",
                "search_call_recording_transcripts",
                "get_call_recording_transcript",
            }
        )
        {
            Assert.False(GatewayPolicy.Allows("read", localTool));
            Assert.False(GatewayPolicy.Allows("write", localTool));
        }
        Assert.False(GatewayPolicy.Allows(null, "list_call_recordings"));
    }

    private async Task AssertAccessLogged(Guid subject, string tool)
    {
        await using var core = fx.Core();
        Assert.Contains(
            await core.AccessLog.Where(a => a.SubjectId == subject && a.Outcome == "denied").ToListAsync(),
            a => a.Tool == tool
        );
    }

    /// <summary>Upload confirmation follows the access log rules.</summary>
    [DbFact]
    public async Task Upload_confirmation_follows_the_access_log_rules()
    {
        var (svc, _) = NewService();
        var child = fx.NewPerson("Child");
        var guardian = fx.NewPerson("Guardian");
        MakeGuardian(guardian.Id, child.Id);
        using var _ = DbFixture.As(guardian.Login);
        using var upload = await svc.PreviewUploadAsync(Req(child.Name, "a.wav"), SyntheticAudio.Wav(1));
        await using (var core = fx.Core())
            await core.Guardianships.Where(g => g.ChildId == child.Id).ExecuteDeleteAsync();

        await Assert.ThrowsAsync<ToolException>(() => svc.ConfirmUploadAsync(upload));

        await AssertAccessLogged(child.Id, "mobile_call_recording_upload");
    }

    /// <summary>A duplicate import for another subject follows the access log rules.</summary>
    [DbFact]
    public async Task Duplicate_import_follows_the_access_log_rules()
    {
        var (svc, root) = NewService();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var audio = SyntheticAudio.Wav(1);
        using (DbFixture.As(owner.Login))
            await svc.ImportAsync(Req("me", Stage(root, "a.wav", audio)));

        using var _ = DbFixture.As(other.Login);
        await Assert.ThrowsAsync<ToolException>(() => svc.ImportAsync(Req("me", Stage(root, "b.wav", audio))));

        await AssertAccessLogged(owner.Id, "import_call_recording");
    }

    /// <summary>Share withdrawal follows the access log rules.</summary>
    [DbFact]
    public async Task Share_withdrawal_follows_the_access_log_rules()
    {
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        Grant(owner.Id, fx.NewPerson().Id, "recordings");
        Grant(owner.Id, fx.NewPerson().Id, "health");
        Dictionary<string, Guid> shares;
        await using (var core = fx.Core())
            shares = await core
                .AccessGrants.Where(g => g.SubjectId == owner.Id)
                .ToDictionaryAsync(g => g.Domain, g => g.Id);
        var recordings = new RecordingShareTools(fx.Get<IDbContextFactory<CoreDbContext>>());

        using var _ = DbFixture.As(other.Login);
        await Assert.ThrowsAsync<McpException>(() => recordings.RevokeAsync(shares["recordings"].ToString()));
        await Assert.ThrowsAsync<McpException>(() =>
            fx.Get<HealthTools>().RevokeHealthShare(shares["health"].ToString())
        );

        await AssertAccessLogged(owner.Id, "revoke_call_recording_share");
        await AssertAccessLogged(owner.Id, "revoke_health_share");
    }

    /// <summary>An upload reports access that ended while the file was arriving, and follows the access log rules.</summary>
    [DbFact]
    public async Task Attachment_upload_reports_access_that_ended()
    {
        var (_, root) = NewService();
        var owner = fx.NewPerson();
        var store = new AttachmentStore(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            [new AccessEndsTargets(owner.Id)],
            root,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        using var _ = DbFixture.As(owner.Login);

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            store.AddAsync(CallRecordingAttachmentTargets.Kind, Guid.NewGuid(), "a.jpg", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0], null)
        );

        Assert.Contains("no longer available", error.Message);
        await AssertAccessLogged(owner.Id, "add_attachment");
    }

    // A record the caller can see when the upload starts and no longer can when it finishes.
    private sealed class AccessEndsTargets(Guid subject) : IAttachmentTargets
    {
        private int finds;

        public IReadOnlyCollection<string> Kinds { get; } = [CallRecordingAttachmentTargets.Kind];

        public Task<AttachmentTarget?> FindAsync(string kind, Guid recordId) =>
            Task.FromResult(finds++ == 0 ? Target(recordId) : null);

        public Task<AttachmentTarget?> DescribeForAccessLogAsync(string kind, Guid recordId) =>
            Task.FromResult<AttachmentTarget?>(Target(recordId));

        private AttachmentTarget Target(Guid recordId) =>
            new(CallRecordingService.Domain, CallRecordingAttachmentTargets.Kind, recordId, subject);
    }
}
