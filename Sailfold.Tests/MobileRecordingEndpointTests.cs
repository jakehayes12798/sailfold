using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Exercises the recording upload workflow with authenticated synthetic members and recordings.</summary>
public sealed class MobileRecordingEndpointTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>A preview has no database side effect, is session-bound, and retries keep one encrypted recording.</summary>
    [DbFact]
    public async Task Preview_and_confirmation_are_bound_to_the_original_native_session()
    {
        var owner = fx.NewPerson();
        var viewer = fx.NewPerson();
        using var drafts = new MobileRecordingDrafts();
        var service = Service();
        var ownerSession = new MobileSession(Guid.NewGuid(), owner.Id, Guid.NewGuid());
        var audio = SyntheticAudio.Wav(137);

        var preview = await Preview(
            owner.Login,
            ownerSession,
            drafts,
            service,
            audio,
            """{"counterparty":"  Synthetic counterparty  "}"""
        );
        var details = Body(preview, 200);
        var id = details.GetProperty("draftId").GetGuid();
        Assert.Equal(owner.Id, details.GetProperty("subjectId").GetGuid());
        Assert.Equal("Synthetic counterparty", details.GetProperty("counterparty").GetString());
        Assert.Equal("audio/wav", details.GetProperty("contentType").GetString());
        Assert.Equal(audio.Length, details.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(137, details.GetProperty("durationSeconds").GetInt32());
        await using (var db = fx.Core())
            Assert.False(await db.CallRecordings.AnyAsync(r => r.SubjectId == owner.Id));

        var denied = await MobileRecordingEndpoint.ConfirmAsync(
            id,
            Context(owner.Login, ownerSession with { Id = Guid.NewGuid() }),
            service,
            drafts
        );
        Assert.Equal(404, Status(denied));
        Assert.Equal(
            404,
            Status(
                MobileRecordingEndpoint.Discard(
                    id,
                    Context(
                        viewer.Login,
                        new MobileSession(Guid.NewGuid(), viewer.Id, Guid.NewGuid())
                    ),
                    drafts
                )
            )
        );

        var first = await MobileRecordingEndpoint.ConfirmAsync(
            id,
            Context(owner.Login, ownerSession),
            service,
            drafts
        );
        var recorded = Body(first, 200);
        var recordingId = recorded.GetProperty("recording").GetProperty("id").GetGuid();
        Assert.False(recorded.GetProperty("alreadyImported").GetBoolean());
        Assert.Equal(
            404,
            Status(
                await MobileRecordingEndpoint.ConfirmAsync(
                    id,
                    Context(owner.Login, ownerSession),
                    service,
                    drafts
                )
            )
        );

        var retry = Body(await Preview(owner.Login, ownerSession, drafts, service, audio), 200)
            .GetProperty("draftId")
            .GetGuid();
        var duplicate = Body(
            await MobileRecordingEndpoint.ConfirmAsync(
                retry,
                Context(owner.Login, ownerSession),
                service,
                drafts
            ),
            200
        );
        Assert.True(duplicate.GetProperty("alreadyImported").GetBoolean());
        Assert.Equal(recordingId, duplicate.GetProperty("recording").GetProperty("id").GetGuid());
        await using (var db = fx.Core())
            Assert.Equal(1, await db.CallRecordings.CountAsync(r => r.SubjectId == owner.Id));

        var unrelated = Context(
            viewer.Login,
            new MobileSession(Guid.NewGuid(), viewer.Id, Guid.NewGuid()),
            write: false
        );
        Assert.Equal(
            404,
            Status(await MobileRecordingEndpoint.PlayAsync(recordingId, unrelated, service))
        );
        Assert.Equal("no-store", unrelated.Response.Headers.CacheControl.ToString());
        // Another person's recording is answered exactly like one that does not exist.
        Assert.Equal(
            Body(await MobileRecordingEndpoint.PlayAsync(Guid.NewGuid(), unrelated, service), 404).GetRawText(),
            Body(await MobileRecordingEndpoint.PlayAsync(recordingId, unrelated, service), 404).GetRawText()
        );
        await using (var db = fx.Core())
        {
            db.AccessGrants.Add(
                new AccessGrant
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = owner.Id,
                    GranteeId = viewer.Id,
                    Domain = "health",
                }
            );
            await db.SaveChangesAsync();
        }
        Assert.Equal(
            404,
            Status(await MobileRecordingEndpoint.PlayAsync(recordingId, unrelated, service))
        );
        await using (var db = fx.Core())
        {
            db.AccessGrants.Add(
                new AccessGrant
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = owner.Id,
                    GranteeId = viewer.Id,
                    Domain = CallRecordingService.Domain,
                }
            );
            await db.SaveChangesAsync();
        }
        var playable = await MobileRecordingEndpoint.PlayAsync(recordingId, unrelated, service);
        Assert.Equal("audio/wav", Assert.IsAssignableFrom<IFileHttpResult>(playable).ContentType);
        using (DbFixture.As(viewer.Login))
        {
            var read = await service.ReadAudioAsync(recordingId);
            Assert.NotNull(read);
            Assert.Equal(audio, read.Bytes);
        }
    }

    /// <summary>Boundary errors restrict remote uploads and return an actionable explanation.</summary>
    [Fact]
    public async Task Preview_rejects_insecure_non_native_and_read_only_requests_before_reading_audio()
    {
        var session = new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var insecure = Context("https://example.invalid|fixture", session);
        insecure.Request.Scheme = "http";
        Assert.Contains(
            "HTTPS",
            Body(await MobileRecordingEndpoint.PreviewAsync(insecure, null!, null!), 400)
                .GetProperty("error")
                .GetString()
        );
        var anonymous = Context("https://example.invalid|fixture", null);
        Assert.Contains(
            "mobile session",
            Body(await MobileRecordingEndpoint.PreviewAsync(anonymous, null!, null!), 401)
                .GetProperty("error")
                .GetString()
        );
        var readOnly = Context("https://example.invalid|fixture", session, write: false);
        Assert.Contains(
            "read-only",
            Body(await MobileRecordingEndpoint.PreviewAsync(readOnly, null!, null!), 403)
                .GetProperty("error")
                .GetString()
        );
        var oversized = Context("https://example.invalid|fixture", session);
        oversized.Request.ContentLength = MobileRecordingEndpoint.MaxRequestBytes + 1;
        Assert.Contains(
            "50 MB",
            Body(await MobileRecordingEndpoint.PreviewAsync(oversized, null!, null!), 413)
                .GetProperty("error")
                .GetString()
        );
    }

    /// <summary>Invalid metadata and mismatched audio are refused, and expired previews clear their bytes.</summary>
    [DbFact]
    public async Task Invalid_uploads_and_expired_previews_cannot_be_saved()
    {
        var owner = fx.NewPerson();
        var session = new MobileSession(Guid.NewGuid(), owner.Id, Guid.NewGuid());
        var clock = new Clock();
        using var drafts = new MobileRecordingDrafts(clock);
        var service = Service();
        var audio = SyntheticAudio.Wav(139);

        var malformed = await Preview(
            owner.Login,
            session,
            drafts,
            service,
            audio,
            """{"unspecified":"synthetic"}"""
        );
        Assert.Contains("metadata", Body(malformed, 400).GetProperty("error").GetString());
        var wrong = await Preview(
            owner.Login,
            session,
            drafts,
            service,
            audio,
            fileName: "fixture.m4a"
        );
        Assert.Contains("Rename", Body(wrong, 400).GetProperty("error").GetString());

        using (DbFixture.As(owner.Login))
        {
            var proposed = new RecordingImport(
                "me",
                "fixture.wav",
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null
            );
            var item = await service.PreviewUploadAsync(proposed, audio);
            var draft = Assert.IsType<MobileRecordingDrafts.Draft>(drafts.Add(session, item));
            clock.Now += MobileRecordingDrafts.Lifetime;
            Assert.Equal(
                404,
                Status(
                    await MobileRecordingEndpoint.ConfirmAsync(
                        draft.Id,
                        Context(owner.Login, session),
                        service,
                        drafts
                    )
                )
            );
        }
        Assert.All(audio, value => Assert.Equal(0, value));
        await using var db = fx.Core();
        Assert.False(await db.CallRecordings.AnyAsync(r => r.SubjectId == owner.Id));
    }

    /// <summary>The Android app percent-encodes the filename, so it is decoded and only then checked.</summary>
    [DbFact]
    public async Task Preview_decodes_the_filename_before_checking_it()
    {
        var owner = fx.NewPerson();
        var session = new MobileSession(Guid.NewGuid(), owner.Id, Guid.NewGuid());
        using var drafts = new MobileRecordingDrafts();
        var service = Service();

        var spaced = await Preview(
            owner.Login,
            session,
            drafts,
            service,
            SyntheticAudio.Wav(149),
            fileName: "synthetic%20call%20%C3%A9.wav",
            plainFileNameOnly: true
        );
        Assert.Equal(
            "synthetic call \u00e9.wav",
            Body(spaced, 200).GetProperty("fileName").GetString()
        );
        var traversal = await Preview(
            owner.Login,
            session,
            drafts,
            service,
            SyntheticAudio.Wav(151),
            fileName: "..%2Ffixture.wav",
            plainFileNameOnly: true
        );
        Assert.Contains(
            "no valid audio filename",
            Body(traversal, 400).GetProperty("error").GetString()
        );
    }

    /// <summary>Capability discovery requires a signed mobile session and only permits writes with a configured document store.</summary>
    [DbFact]
    public void Capabilities_only_offer_upload_with_write_access_and_configured_encryption()
    {
        var owner = fx.NewPerson();
        var session = new MobileSession(Guid.NewGuid(), owner.Id, Guid.NewGuid());
        var enabled = new CallRecordingService(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.DocumentRoot,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        var unavailable = new CallRecordingService(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.DocumentRoot,
            new DocumentFiles()
        );
        var readOnly = Body(
            MobileRecordingEndpoint.Capabilities(
                Context(owner.Login, session, write: false),
                enabled
            ),
            200
        );
        Assert.False(readOnly.GetProperty("upload").GetBoolean());
        Assert.True(readOnly.GetProperty("playback").GetBoolean());
        var noStore = Body(
            MobileRecordingEndpoint.Capabilities(Context(owner.Login, session), unavailable),
            200
        );
        Assert.False(noStore.GetProperty("upload").GetBoolean());
        Assert.False(noStore.GetProperty("playback").GetBoolean());
        var write = Body(
            MobileRecordingEndpoint.Capabilities(Context(owner.Login, session), enabled),
            200
        );
        Assert.True(write.GetProperty("upload").GetBoolean());
        Assert.True(write.GetProperty("playback").GetBoolean());
        var denied = Context(owner.Login, session);
        ((ClaimsIdentity)denied.User.Identity!).RemoveClaim(
            denied.User.FindFirst(GatewayPolicy.AccessClaim)!
        );
        Assert.Equal(403, Status(MobileRecordingEndpoint.Capabilities(denied, enabled)));
        Assert.Equal(
            401,
            Status(MobileRecordingEndpoint.Capabilities(Context(owner.Login, null), enabled))
        );
    }

    /// <summary>Preview stops before reading the request when the encrypted store is unavailable.</summary>
    [Fact]
    public async Task Preview_requires_configured_recording_storage()
    {
        var session = new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var http = Context("https://example.invalid|fixture", session);
        var service = new CallRecordingService(null!, "", new DocumentFiles());
        Assert.Contains(
            "encrypted recording store",
            Body(await MobileRecordingEndpoint.PreviewAsync(http, service, null!), 503)
                .GetProperty("error")
                .GetString()
        );
    }

    private CallRecordingService Service()
    {
        var root = Path.Combine(
            fx.DocumentRoot,
            "mobile-recording-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(root);
        return new CallRecordingService(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            root,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
    }

    private static async Task<IResult> Preview(
        string login,
        MobileSession session,
        MobileRecordingDrafts drafts,
        CallRecordingService service,
        byte[] audio,
        string? metadata = null,
        string fileName = "fixture.wav",
        bool plainFileNameOnly = false
    )
    {
        var context = Context(login, session);
        using var content = new MultipartFormDataContent("guardianeye-fixture");
        using var file = new ByteArrayContent(audio);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        // .NET also sends filename*; the Android app sends only filename.
        if (plainFileNameOnly)
        {
            file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
            {
                Name = "\"file\"",
                FileName = "\"" + fileName + "\"",
            };
            content.Add(file);
        }
        else
            content.Add(file, "file", fileName);
        if (metadata is not null)
            content.Add(new StringContent(metadata), "metadata");
        var body = await content.ReadAsByteArrayAsync();
        context.Request.ContentType = content.Headers.ContentType!.ToString();
        context.Request.ContentLength = body.Length;
        using var input = new MemoryStream(body);
        context.Request.Body = input;
        return await MobileRecordingEndpoint.PreviewAsync(context, service, drafts);
    }

    private static DefaultHttpContext Context(
        string login,
        MobileSession? session,
        bool write = true
    )
    {
        var split = login.Split('|', 2);
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim("iss", split[0]),
                    new Claim("sub", split[1]),
                    new Claim(GatewayPolicy.AccessClaim, write ? "write" : "read"),
                ],
                "fixture"
            )
        );
        if (session is not null)
            context.Features.Set(session);
        return context;
    }

    private static int? Status(IResult result) =>
        Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

    private static JsonElement Body(IResult result, int status)
    {
        Assert.Equal(status, Status(result));
        return JsonSerializer.SerializeToElement(
            Assert.IsAssignableFrom<IValueHttpResult>(result).Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
