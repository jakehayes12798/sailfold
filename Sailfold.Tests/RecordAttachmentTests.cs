using Sailfold.Core;
using System.Security.Cryptography;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Sailfold.Tests;

/// <summary>Attached media on health records and call recordings, with synthetic people, records and images.</summary>
public sealed class RecordAttachmentTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Kind = HealthAttachmentTargets.Kind;

    /// <summary>
    /// Household membership gives nothing; a share shows what it covers and never allows a change; sensitive records need a
    /// share that includes them; revoking ends it; reads and refusals are in the person's health access log.
    /// </summary>
    [DbFact]
    public async Task Health_record_photos_follow_the_record_and_its_sensitivity()
    {
        var (store, _) = NewStore();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var standard = await NewRecord(owner.Id, Sensitivity.Standard);
        var sensitive = await NewRecord(owner.Id, Sensitivity.Sensitive);
        Guid plain, secret;
        using (DbFixture.As(owner.Login))
        {
            plain = (await store.AddAsync(Kind, standard.Id, "plain.jpg", Jpeg(8, 9), null)).Attachment.Id;
            secret = (await store.AddAsync(Kind, sensitive.Id, "secret.jpg", Jpeg(9, 8), null)).Attachment.Id;
            Assert.Equal(2, (await store.ListAsync(owner.Id, null)).Count);
        }

        async Task Sees(params Guid[] expected)
        {
            using var caller = DbFixture.As(other.Login);
            Assert.Equal(
                expected.Order(),
                (await store.ListAsync(owner.Id, null)).Select(a => a.Id).Order()
            );
            foreach (var id in new[] { plain, secret })
            {
                Assert.Equal(expected.Contains(id), await store.ReadAsync(id) is not null);
                // Seeing is never enough to change.
                var error = await Assert.ThrowsAsync<ToolException>(() => store.RemoveAsync(id));
                Assert.Contains(expected.Contains(id) ? "cannot change" : "not available", error.Message);
                await Assert.ThrowsAsync<ToolException>(() => store.CaptionAsync(id, "no"));
            }
            var add = await Assert.ThrowsAsync<ToolException>(() =>
                store.AddAsync(Kind, standard.Id, "other.jpg", Jpeg(7, 7), null)
            );
            Assert.Contains(expected.Length > 0 ? "cannot change" : "is available to you", add.Message);
        }

        await Sees();
        var share = Grant(owner.Id, other.Id, "health", sensitive: false);
        await Sees(plain);
        Revoke(share);
        await Sees();
        Grant(owner.Id, other.Id, "health", sensitive: true);
        await Sees(plain, secret);

        await using var core = fx.Core();
        var log = await core
            .AccessLog.Where(l => l.SubjectId == owner.Id && l.Domain == "health")
            .ToListAsync();
        Assert.Contains(log, l => l.Tool == "view_attachment" && l.Outcome == "denied");
        Assert.Contains(log, l => l.Tool == "view_attachment" && l.Outcome == "allowed");
        Assert.Contains(log, l => l.Tool == "list_attachments" && l.Outcome == "allowed");
        // Refused changes too, whether the record was hidden from the caller or only shared for viewing.
        foreach (var tool in new[] { "add_attachment", "set_attachment_caption", "remove_attachment" })
            Assert.Contains(log, l => l.Tool == tool && l.Outcome == "denied");
    }

    /// <summary>A guardian manages a child's record photos.</summary>
    [DbFact]
    public async Task A_guardian_may_attach_to_a_childs_record()
    {
        var (store, _) = NewStore();
        var parent = fx.NewPerson();
        var child = fx.NewPerson();
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    GuardianId = parent.Id,
                    ChildId = child.Id,
                    StartsOn = TimeProvider.System.Today().AddDays(-1),
                }
            );
            await core.SaveChangesAsync();
        }
        var record = await NewRecord(child.Id, Sensitivity.Sensitive);
        using var caller = DbFixture.As(parent.Login);

        var added = await store.AddAsync(Kind, record.Id, "child.jpg", Jpeg(10, 9), null);

        await store.RemoveAsync(added.Attachment.Id);
    }

    /// <summary>
    /// A revised record has a new id: its photos are reached through either, the same photo is not stored twice, and a later
    /// sensitive version hides earlier photos from a standard share.
    /// </summary>
    [DbFact]
    public async Task Photos_stay_with_a_record_when_it_is_revised()
    {
        var (store, _) = NewStore();
        var owner = fx.NewPerson();
        var reader = fx.NewPerson();
        Grant(owner.Id, reader.Id, "health", sensitive: false);
        var first = await NewRecord(owner.Id, Sensitivity.Standard);
        var photo = Jpeg(11, 9);
        Guid id;
        using (DbFixture.As(owner.Login))
            id = (await store.AddAsync(Kind, first.Id, "first.jpg", photo, null)).Attachment.Id;

        var second = await NewRecord(owner.Id, Sensitivity.Sensitive, first);

        using (DbFixture.As(owner.Login))
        {
            Assert.Equal(id, Assert.Single(await store.ListAsync(null, second.Id)).Id);
            Assert.True((await store.AddAsync(Kind, second.Id, "again.jpg", photo, null)).AlreadyAttached);
        }
        using (DbFixture.As(reader.Login))
        {
            Assert.Empty(await store.ListAsync(null, first.Id));
            Assert.Null(await store.ReadAsync(id));
        }
    }

    /// <summary>
    /// Deleting health data removes the rows and files of health record media, and keeps another person's use of the same
    /// file. A missing attachment folder stops it before anything changes.
    /// </summary>
    [DbFact]
    public async Task Deleting_health_data_removes_record_photos_and_videos()
    {
        var root = Path.Combine(fx.DocumentRoot, "attachments");
        var (store, _) = NewStore(root);
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var mine = await NewRecord(owner.Id, Sensitivity.Standard);
        var theirs = await NewRecord(other.Id, Sensitivity.Standard);
        var shared = Jpeg(12, 9);
        Guid kept;
        using (DbFixture.As(other.Login))
            kept = (await store.AddAsync(Kind, theirs.Id, "shared.jpg", shared, null)).Attachment.Id;
        using var caller = DbFixture.As(owner.Login);
        var alsoUsed = await store.AddAsync(Kind, mine.Id, "shared.jpg", shared, null);
        var own = await store.AddAsync(Kind, mine.Id, "own.jpg", Jpeg(13, 9), null);
        using var video = await store.StageVideoAsync(
            "synthetic.mp4",
            new MemoryStream([0, 0, 0, 24, .. "ftypisom"u8, .. RandomNumberGenerator.GetBytes(200)])
        );
        await store.AddVideoAsync(Kind, mine.Id, video, null);
        var service = fx.Get<HealthDataDeletionService>();

        var preview = await service.PreviewAsync(owner.Id);
        Assert.Equal(3, preview.Counts.Attachments);
        var moved = root + "-moved";
        Directory.Move(root, moved);
        var refused = await Assert.ThrowsAsync<ToolException>(() => service.DeleteAsync(owner.Id, preview.Code));
        Assert.Contains("fully intact", refused.Message);
        Assert.Contains(AttachmentStore.RootKey, refused.Message);
        Directory.Move(moved, root);

        var result = await service.DeleteAsync(owner.Id, preview.Code);

        Assert.True(result.Complete, result.Message);
        await using var core = fx.Core();
        Assert.False(await core.Attachments.AnyAsync(a => a.SubjectId == owner.Id));
        Assert.Equal(3, await core.AttachmentAudit.CountAsync(a => a.SubjectId == owner.Id && a.Action == "removed"));
        // Only the file the other person still uses is left.
        var left = Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.StartsWith(Path.Combine(root, "photos"), left);
        using (DbFixture.As(other.Login))
            Assert.Equal(shared, (await store.ReadAsync(kept))!.Bytes);
        _ = (alsoUsed, own);
    }

    /// <summary>
    /// Recording photos follow the recording: a health share gives nothing, a recordings share views only, and deleting the
    /// recording removes them.
    /// </summary>
    [DbFact]
    public async Task Call_recording_photos_follow_the_recording_and_go_with_it()
    {
        var root = Path.Combine(fx.DocumentRoot, "rec-media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var recordings = new CallRecordingService(
            Factory(),
            fx.DocumentRoot,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32)),
            attachmentRoot: root
        );
        var store = new AttachmentStore(
            Factory(),
            [new CallRecordingAttachmentTargets(recordings)],
            root,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        var owner = fx.NewPerson();
        var healthReader = fx.NewPerson();
        var recordingReader = fx.NewPerson();
        Grant(owner.Id, healthReader.Id, "health", sensitive: true);
        Grant(owner.Id, recordingReader.Id, CallRecordingService.Domain, sensitive: false);
        var recording = new CallRecording
        {
            SubjectId = owner.Id,
            StoragePath = "recordings/synthetic-" + Guid.NewGuid().ToString("N"),
            Sha256 = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
            ContentType = "audio/mp4",
            FileName = "synthetic.m4a",
        };
        // Deletion removes the audio file first, so its folder has to exist.
        Directory.CreateDirectory(Path.Combine(fx.DocumentRoot, "recordings"));
        await using (var core = fx.Core())
        {
            core.CallRecordings.Add(recording);
            await core.SaveChangesAsync();
        }
        const string kind = CallRecordingAttachmentTargets.Kind;
        Guid id;
        using (DbFixture.As(owner.Login))
            id = (await store.AddAsync(kind, recording.Id, "call.jpg", Jpeg(14, 9), null)).Attachment.Id;

        using (DbFixture.As(healthReader.Login))
        {
            Assert.Empty(await store.ListAsync(null, recording.Id));
            Assert.Null(await store.ReadAsync(id));
        }
        using (DbFixture.As(recordingReader.Login))
        {
            Assert.NotNull(await store.ReadAsync(id));
            var error = await Assert.ThrowsAsync<ToolException>(() => store.RemoveAsync(id));
            Assert.Contains("cannot change", error.Message);
            await Assert.ThrowsAsync<ToolException>(() =>
                store.AddAsync(kind, recording.Id, "no.jpg", Jpeg(15, 9), null)
            );
        }
        using (DbFixture.As(owner.Login))
            await recordings.DeleteAsync(recording.Id);

        await using var after = fx.Core();
        Assert.False(await after.Attachments.AnyAsync(a => a.RecordId == recording.Id));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>A record deleted while its photo uploads leaves no row and no file.</summary>
    [DbFact]
    public async Task An_upload_that_outlives_its_record_saves_nothing()
    {
        var owner = fx.NewPerson();
        var root = Path.Combine(fx.DocumentRoot, "gone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var store = new AttachmentStore(
            Factory(),
            [new Vanishing(owner.Id)],
            root,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        using var caller = DbFixture.As(owner.Login);
        var record = Guid.NewGuid();

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            store.AddAsync(Vanishing.Kind, record, "late.jpg", Jpeg(16, 9), null)
        );

        Assert.Contains("deleted while", error.Message);
        await using var core = fx.Core();
        Assert.False(await core.Attachments.AnyAsync(a => a.RecordId == record));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    // Found when the upload starts, gone when it is about to commit.
    private sealed class Vanishing(Guid subject) : IAttachmentTargets
    {
        public const string Kind = HealthAttachmentTargets.Kind;
        private int _finds;

        public IReadOnlyCollection<string> Kinds { get; } = [Kind];

        public Task<AttachmentTarget?> FindAsync(string kind, Guid recordId) =>
            Task.FromResult(
                _finds++ == 0 ? new AttachmentTarget("synthetic", Kind, recordId, subject) : null
            );
    }

    private IDbContextFactory<CoreDbContext> Factory() => fx.Get<IDbContextFactory<CoreDbContext>>();

    private (AttachmentStore Store, string Root) NewStore(string? root = null)
    {
        root ??= Path.Combine(fx.DocumentRoot, "media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return (
            new AttachmentStore(
                Factory(),
                fx.Services!.GetServices<IAttachmentTargets>(),
                root,
                new DocumentFiles(RandomNumberGenerator.GetBytes(32))
            ),
            root
        );
    }

    private async Task<HealthResource> NewRecord(Guid subject, string sensitivity, HealthResource? previous = null)
    {
        await using var health = fx.Health();
        var record = new HealthResource
        {
            SubjectId = subject,
            ResourceType = "Condition",
            FhirId = previous?.FhirId ?? "synthetic-" + Guid.NewGuid().ToString("N"),
            Version = (previous?.Version ?? 0) + 1,
            Sensitivity = sensitivity,
            ContentHash = Guid.NewGuid().ToString("N"),
        };
        if (previous is not null)
            (await health.Resources.SingleAsync(r => r.Id == previous.Id)).IsCurrent = false;
        health.Resources.Add(record);
        await health.SaveChangesAsync();
        return record;
    }

    private Guid Grant(Guid subject, Guid grantee, string domain, bool sensitive)
    {
        using var core = fx.Core();
        var grant = new AccessGrant
        {
            SubjectId = subject,
            GranteeId = grantee,
            Domain = domain,
            IncludesSensitive = sensitive,
        };
        core.AccessGrants.Add(grant);
        core.SaveChanges();
        return grant.Id;
    }

    private void Revoke(Guid grant)
    {
        using var core = fx.Core();
        core.AccessGrants.Single(g => g.Id == grant).RevokedAt = DateTimeOffset.UtcNow;
        core.SaveChanges();
    }

    private static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }
}
