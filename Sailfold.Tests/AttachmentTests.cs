using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using SkiaSharp;

namespace Sailfold.Tests;

/// <summary>Attached photos and videos, with synthetic files: the store, the upload and read routes, and the tools.</summary>
public sealed class AttachmentTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly (string, string) SameOrigin = ("Sec-Fetch-Site", "same-origin");

    /// <summary>The type is read from the content, so a renamed video or document is refused whatever its name says.</summary>
    [Fact]
    public void Photo_types_are_recognized_from_their_content()
    {
        Assert.Equal("image/jpeg", AttachmentStore.Detect(Jpeg(2, 2))!.Value.ContentType);
        Assert.Equal("image/png", AttachmentStore.Detect(Encode(2, 2, SKEncodedImageFormat.Png))!.Value.ContentType);
        Assert.Equal("image/webp", AttachmentStore.Detect(Encode(2, 2, SKEncodedImageFormat.Webp))!.Value.ContentType);
        Assert.Equal("image/heic", AttachmentStore.Detect("\0\0\0\u0018ftypheic\0\0\0\0"u8)!.Value.ContentType);
        Assert.Null(AttachmentStore.Detect("\0\0\0\u0018ftypisom\0\0\0\0"u8));
        Assert.Null(AttachmentStore.Detect("%PDF-1.7 synthetic"u8));
        Assert.Null(AttachmentStore.Detect([]));
    }

    /// <summary>A large photo is scaled and turned upright for an assistant; a small one loses its location too; HEIC is not sent.</summary>
    [Fact]
    public void An_assistant_gets_a_bounded_copy()
    {
        var small = WithExif(Jpeg(20, 10), orientation: 6);
        var copy = AttachmentPreview.For(small, "image/jpeg");
        Assert.DoesNotContain("SyntheticPlace", Encoding.ASCII.GetString(copy.Bytes!));
        using (var upright = SKBitmap.Decode(copy.Bytes))
            Assert.Equal((10, 20), (upright.Width, upright.Height));

        // Orientation 6 means the phone was held upright while the pixels were stored sideways.
        var large = WithExif(Encode(2400, 1200, SKEncodedImageFormat.Jpeg, noise: true), orientation: 6);
        var preview = AttachmentPreview.For(large, "image/jpeg");
        using var decoded = SKBitmap.Decode(preview.Bytes);
        Assert.Equal((784, 1568), (decoded.Width, decoded.Height));
        Assert.DoesNotContain("SyntheticPlace", Encoding.ASCII.GetString(preview.Bytes!));

        Assert.Null(AttachmentPreview.For(small, "image/heic").Bytes);
        Assert.Contains("link", AttachmentPreview.For(small, "image/heic").Note);
        Assert.Null(AttachmentPreview.For(new byte[100], "image/png").Bytes);
    }

    /// <summary>Upload, a retried upload, listing, reading, captions and removal, each audited, with location kept.</summary>
    [DbFact]
    public async Task A_photo_is_stored_once_encrypted_read_back_unchanged_and_removed()
    {
        var (store, root) = NewStore();
        var (petId, _) = await NewPet();
        var photo = WithExif(Jpeg(16, 16), orientation: 1);
        using var caller = DbFixture.As(fx.NewPerson().Login);

        var first = await store.AddAsync("pet", petId, "synthetic.jpg", photo, "  At the window  ");
        var retried = await store.AddAsync("pet", petId, "synthetic.jpg", photo, null);

        Assert.False(first.AlreadyAttached);
        Assert.True(retried.AlreadyAttached);
        Assert.Equal(first.Attachment.Id, retried.Attachment.Id);
        Assert.Equal("At the window", first.Attachment.Caption);
        var file = Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.StartsWith(Path.Combine(root, "photos"), file);
        Assert.DoesNotContain("SyntheticPlace", Encoding.ASCII.GetString(await File.ReadAllBytesAsync(file)));
        Assert.Single(await store.ListAsync(petId, null));

        var read = await store.ReadAsync(first.Attachment.Id);
        Assert.Equal(photo, read!.Bytes);
        Assert.Contains("SyntheticPlace", Encoding.ASCII.GetString(read.Bytes));

        Assert.Equal("Asleep", (await store.CaptionAsync(first.Attachment.Id, "Asleep")).Caption);
        await store.RemoveAsync(first.Attachment.Id);
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.Empty(await store.ListAsync(petId, null));
        Assert.Null(await store.ReadAsync(first.Attachment.Id));
        await Assert.ThrowsAsync<ToolException>(() => store.RemoveAsync(first.Attachment.Id));

        await using var core = fx.Core();
        Assert.Equal(
            ["added", "viewed", "captioned", "removed"],
            await core.AttachmentAudit.Where(a => a.AttachmentId == first.Attachment.Id)
                .OrderBy(a => a.At)
                .Select(a => a.Action)
                .ToListAsync()
        );
    }

    /// <summary>One file on two records stays until the last record drops it.</summary>
    [DbFact]
    public async Task Removing_a_shared_file_keeps_it_for_the_other_record()
    {
        var (store, root) = NewStore();
        var (first, _) = await NewPet();
        var (second, _) = await NewPet();
        var photo = Jpeg(12, 12);
        var one = await store.AddAsync("pet", first, "synthetic.jpg", photo, null);
        var two = await store.AddAsync("pet", second, "synthetic.jpg", photo, null);

        await store.RemoveAsync(one.Attachment.Id);

        Assert.Equal(photo, (await store.ReadAsync(two.Attachment.Id))!.Bytes);
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>Each refusal names what was wrong and what to do, and stores nothing.</summary>
    [DbFact]
    public async Task Refusals_name_the_cause_and_the_next_step()
    {
        var (store, root) = NewStore();
        var (petId, _) = await NewPet();
        var photo = Jpeg(8, 8);
        var tooLarge = new byte[AttachmentStore.MaxBytes + 1];
        photo.CopyTo(tooLarge, 0);

        async Task Refused(string cause, string step, string? kind, Guid id, string name, byte[] bytes, string? caption = null)
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => store.AddAsync(kind, id, name, bytes, caption));
            Assert.Contains(cause, error.Message);
            Assert.Contains(step, error.Message);
        }

        await Refused("at most 50 MB", "upload it again", "pet", petId, "big.jpg", tooLarge);
        await Refused("is empty", "retry", "pet", petId, "empty.jpg", []);
        await Refused("not a photo", "upload it again", "pet", petId, "clip.jpg", "synthetic video"u8.ToArray());
        await Refused("file name", "upload it again", "pet", petId, "..\\escape.jpg", photo);
        await Refused("caption is 501", "Shorten it", "pet", petId, "a.jpg", photo, new string('x', 501));
        await Refused("'invoice'", "pet, visit", "invoice", petId, "a.jpg", photo);
        await Refused("No visit with id", "use its current id", "visit", petId, "a.jpg", photo);
        var missingFolder = new AttachmentStore(Factory(), Targets(), Path.Combine(root, "absent"), Codec());
        Assert.Contains(
            "attachment folder does not exist",
            (await Assert.ThrowsAsync<ToolException>(() => missingFolder.AddAsync("pet", petId, "a.jpg", photo, null))).Message
        );
        var unencrypted = new AttachmentStore(Factory(), Targets(), root, new DocumentFiles());
        Assert.Contains(
            "EncryptionKeySecretId",
            (await Assert.ThrowsAsync<ToolException>(() => unencrypted.AddAsync("pet", petId, "a.jpg", photo, null))).Message
        );
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.Empty(await store.ListAsync(petId, null));
    }

    /// <summary>Deleting a record moves its photos to the pet instead of stranding them.</summary>
    [DbFact]
    public async Task A_deleted_records_photos_move_to_the_pet()
    {
        var (store, _) = NewStore();
        var (petId, name) = await NewPet();
        var tools = fx.Get<PetsTools>();
        var visit = JsonDocument.Parse(await tools.RecordVisit(name, "2026-01-02")).RootElement;
        var visitId = visit.EnumerateObject().First().Value.GetGuid();
        var added = await store.AddAsync("visit", visitId, "synthetic.jpg", Jpeg(9, 9), null);
        Assert.Equal(visitId, Assert.Single(await store.ListAsync(null, visitId)).RecordId);

        await tools.DeleteRecord("visit", visitId.ToString());

        var moved = Assert.Single(await store.ListAsync(petId, null));
        Assert.Equal((added.Attachment.Id, "pet", petId), (moved.Id, moved.Kind, moved.RecordId));
    }

    /// <summary>The tools give details and a link, the image only for the one asked for, and are limited by account access.</summary>
    [DbFact]
    public async Task Tools_list_links_and_send_one_image_on_request()
    {
        var (store, _) = NewStore();
        var (petId, _) = await NewPet();
        var tools = new AttachmentTools(store, new GatewayOptions { PublicUrl = "https://gateway.test.example/" });
        var photo = Jpeg(10, 10);
        var id = (await store.AddAsync("pet", petId, "synthetic.jpg", photo, null)).Attachment.Id;

        var list = await tools.ListAsync(petId);
        Assert.Contains($"https://gateway.test.example/attachments/{id}/view", list);
        Assert.DoesNotContain(Convert.ToBase64String(photo), list);
        Assert.DoesNotContain("photos/", list);

        var blocks = (await tools.GetAsync(id)).ToList();
        var image = Assert.Single(blocks.OfType<ImageContentBlock>());
        Assert.Equal("image/jpeg", image.MimeType);
        using (var copy = SKBitmap.Decode(image.DecodedData.ToArray()))
            Assert.Equal((10, 10), (copy.Width, copy.Height));

        await Assert.ThrowsAsync<McpException>(() => tools.GetAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<McpException>(() => tools.ListAsync());

        foreach (var tool in new[] { "list_attachments", "get_attachment", "set_attachment_caption", "remove_attachment" })
        {
            Assert.False(GatewayPolicy.Allows(null, tool));
            Assert.True(GatewayPolicy.Allows("write", tool));
        }
        Assert.False(GatewayPolicy.Allows("read", "remove_attachment"));
        Assert.False(GatewayPolicy.Allows("read", "set_attachment_caption"));
    }

    /// <summary>A web session with write access uploads and reads; everyone else is refused and gets no bytes.</summary>
    [DbFact]
    public async Task Over_http_only_an_allowed_app_session_uploads_or_reads()
    {
        var (store, _) = NewStore();
        var (petId, _) = await NewPet();
        var photo = WithExif(Jpeg(14, 14), orientation: 1);
        await using var host = await WebAppTests.Host.StartAsync(
            configure: o => o.Users =
            [
                .. o.Users,
                new() { Subject = "https://idp.test/|google-oauth2|writer", Name = "Writer", Access = "write" },
                new() { Subject = "https://idp.test/|google-oauth2|reader", Name = "Reader", Access = "read" },
            ],
            services: s => s.AddSingleton(store),
            map: app => app.MapAttachments()
        );
        MultipartFormDataContent Form() => Upload(photo, $$"""{"kind":"pet","recordId":"{{petId}}"}""");

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Post("/attachments", Form())).StatusCode);

        var csrf = await host.SignIn("google-oauth2|writer");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Post("/attachments", Form())).StatusCode);
        var added = await host.Post("/attachments", Form(), csrf);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var id = JsonDocument.Parse(await added.Content.ReadAsStringAsync())
            .RootElement.GetProperty("attachment").GetProperty("id").GetGuid();
        var again = await host.Post("/attachments", Form(), csrf);
        Assert.Contains("\"alreadyAttached\":true", await again.Content.ReadAsStringAsync());

        var rejected = await host.Post(
            "/attachments",
            Upload("synthetic text"u8.ToArray(), $$"""{"kind":"pet","recordId":"{{petId}}"}"""),
            csrf
        );
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("not a photo", await rejected.Content.ReadAsStringAsync());
        var unaddressed = await host.Post("/attachments", Upload(photo, "{}"), csrf);
        Assert.Contains("kind and recordId", await unaddressed.Content.ReadAsStringAsync());

        var path = $"/attachments/{id}/content";
        var got = await host.Send(HttpMethod.Get, path, null, SameOrigin);
        Assert.Equal(HttpStatusCode.OK, got.StatusCode);
        Assert.Equal("image/jpeg", got.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", got.Headers.CacheControl!.ToString());
        Assert.Equal(photo, await got.Content.ReadAsByteArrayAsync());

        await host.SignIn("google-oauth2|reader");
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, path, null, SameOrigin)).StatusCode);
        var readerCsrf = (await host.Session()).GetProperty("csrfToken").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Post("/attachments", Form(), readerCsrf)).StatusCode);

        host.Cookies.Clear();
        var anonymous = await host.Send(HttpMethod.Get, path, null, SameOrigin);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        // The viewer page is public and holds nothing about the photo.
        var page = await host.Send(HttpMethod.Get, $"/attachments/{id}/view");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.DoesNotContain("synthetic.jpg", await page.Content.ReadAsStringAsync());
    }

    /// <summary>A file that cannot be deleted leaves the attachment removed, and the message names the file left behind.</summary>
    [DbFact]
    public async Task A_removal_is_kept_when_its_file_cannot_be_deleted()
    {
        var (store, root) = NewStore();
        var (petId, _) = await NewPet();
        using var caller = DbFixture.As(fx.NewPerson().Login);
        var added = await store.AddAsync("pet", petId, "synthetic.jpg", Jpeg(18, 18), null);
        var file = Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        // A folder where the file was cannot be deleted as a file.
        File.Delete(file);
        Directory.CreateDirectory(file);

        var refused = await Assert.ThrowsAsync<ToolException>(() => store.RemoveAsync(added.Attachment.Id));

        Assert.Contains("was removed", refused.Message);
        Assert.Contains("photos/", refused.Message);
        Assert.Empty(await store.ListAsync(petId, null));
    }

    /// <summary>The type is read from the content; photos, audio and other containers are not videos.</summary>
    [Fact]
    public void Video_types_are_recognized_from_their_content()
    {
        Assert.Equal("video/mp4", AttachmentStore.DetectVideo(Video(64))!.Value.ContentType);
        Assert.Equal("video/quicktime", AttachmentStore.DetectVideo("\0\0\0\u0014ftypqt  \0\0\0\0"u8)!.Value.ContentType);
        Assert.Equal("video/3gpp", AttachmentStore.DetectVideo("\0\0\0\u0014ftyp3gp4\0\0\0\0"u8)!.Value.ContentType);
        byte[] webm = [0x1A, 0x45, 0xDF, 0xA3, .. "synthetic webm"u8];
        Assert.Equal("video/webm", AttachmentStore.DetectVideo(webm)!.Value.ContentType);
        byte[] matroska = [0x1A, 0x45, 0xDF, 0xA3, .. "synthetic matroska"u8];
        Assert.Null(AttachmentStore.DetectVideo(matroska));
        Assert.Null(AttachmentStore.DetectVideo("\0\0\0\u0018ftypheic\0\0\0\0"u8));
        Assert.Null(AttachmentStore.DetectVideo("\0\0\0\u0018ftypM4A \0\0\0\0"u8));
        Assert.Null(AttachmentStore.DetectVideo(Jpeg(4, 4)));
        Assert.Null(AttachmentStore.DetectVideo([]));
    }

    /// <summary>Encryption at rest still allows reading from any position, across and at segment boundaries.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(64 * 1024)]
    [InlineData(64 * 1024 + 1)]
    [InlineData(200_000)]
    public async Task A_segmented_file_is_read_from_any_position(int size)
    {
        var codec = Codec();
        var content = RandomNumberGenerator.GetBytes(size);
        var path = TempFile();
        var head = content.AsMemory(0, Math.Min(64, size));

        var written = await codec.WriteSegmentedAsync(head, new MemoryStream(content[head.Length..]), path, size);

        Assert.Equal((Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(), (long)size), (written!.Sha256, written.Length));
        await codec.VerifySegmentedAsync(path, written.Sha256, size);
        await using var read = codec.OpenSegmented(path, written.Sha256, size);
        foreach (var (from, count) in new[] { (0, size), (size / 2, 100), (size - 1, 10), (64 * 1024 - 3, 8), (size, 5) })
        {
            if (from > size)
                continue;
            read.Position = from;
            var buffer = new byte[count];
            var got = await read.ReadAtLeastAsync(buffer, count, throwOnEndOfStream: false);
            Assert.Equal(content.AsSpan(from, Math.Min(count, size - from)).ToArray(), buffer[..got]);
        }
        if (size > 32)
            Assert.False((await File.ReadAllBytesAsync(path)).AsSpan().IndexOf(content.AsSpan(0, 32)) >= 0);
    }

    /// <summary>Damage, truncation, another file, another key and content over the limit are all refused.</summary>
    [Fact]
    public async Task A_damaged_or_swapped_segmented_file_is_refused()
    {
        var codec = Codec();
        var content = RandomNumberGenerator.GetBytes(150_000);
        var path = TempFile();
        var written = await codec.WriteSegmentedAsync(default, new MemoryStream(content), path, content.Length);
        var stored = await File.ReadAllBytesAsync(path);

        Assert.Throws<DocumentFileException>(() => codec.OpenSegmented(path, new string('0', 64), content.Length));
        Assert.Throws<DocumentFileException>(() => Codec().OpenSegmented(path, written!.Sha256, content.Length));
        await File.WriteAllBytesAsync(path, stored[..^1]);
        Assert.Throws<DocumentFileException>(() => codec.OpenSegmented(path, written!.Sha256, content.Length));
        stored[^20] ^= 1;
        await File.WriteAllBytesAsync(path, stored);
        await Assert.ThrowsAsync<DocumentFileException>(() => codec.VerifySegmentedAsync(path, written!.Sha256, content.Length));

        var tooLarge = TempFile();
        Assert.Null(await codec.WriteSegmentedAsync(default, new MemoryStream(content), tooLarge, content.Length - 1));
        Assert.False(File.Exists(tooLarge));
    }

    /// <summary>A video is stored once however often it is retried, after an interrupted upload left nothing behind.</summary>
    [DbFact]
    public async Task A_video_upload_can_be_retried_without_duplicates_and_is_stored_encrypted()
    {
        var (store, root) = NewStore();
        var (petId, _) = await NewPet();
        var video = Video(200_000);
        var login = fx.NewPerson().Login;
        using var caller = DbFixture.As(login);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.StageVideoAsync("synthetic.mp4", new Interrupted(video, 100_000)));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        async Task<AttachmentAdded> Add()
        {
            using var staged = await store.StageVideoAsync("synthetic.mp4", new MemoryStream(video));
            return await store.AddVideoAsync("pet", petId, staged, null);
        }
        var first = await Add();
        var retried = await Add();

        Assert.False(first.AlreadyAttached);
        Assert.True(retried.AlreadyAttached);
        Assert.Equal(first.Attachment.Id, retried.Attachment.Id);
        Assert.Equal(("video/mp4", (long)video.Length), (first.Attachment.ContentType, first.Attachment.SizeBytes));
        var file = Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.StartsWith(Path.Combine(root, "videos"), file);
        Assert.False((await File.ReadAllBytesAsync(file)).AsSpan().IndexOf(video.AsSpan(0, 64)) >= 0);
        Assert.Single(await store.ListAsync(petId, null));

        // A damaged copy is repaired by uploading the video again.
        await File.WriteAllBytesAsync(file, [1, 2, 3]);
        await Assert.ThrowsAsync<ToolException>(() => store.OpenAsync(first.Attachment.Id));
        Assert.True((await Add()).AlreadyAttached);

        // A player opens the video many times; one viewing is logged.
        for (var i = 0; i < 3; i++)
        {
            await using var content = (await store.OpenAsync(first.Attachment.Id))!.Content;
            var copy = new MemoryStream();
            await content.CopyToAsync(copy);
            Assert.Equal(video, copy.ToArray());
        }
        await using (var core = fx.Core())
            Assert.Equal(1, await core.AttachmentAudit.CountAsync(a => a.AttachmentId == first.Attachment.Id && a.Action == "viewed"));
        Assert.Contains("is a video", (await Assert.ThrowsAsync<ToolException>(() => store.ReadAsync(first.Attachment.Id))).Message);

        await store.RemoveAsync(first.Attachment.Id);
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>The size limit and every other refusal names the cause and the next step, and nothing is kept.</summary>
    [DbFact]
    public async Task Video_refusals_name_the_cause_and_keep_nothing()
    {
        var (_, root) = NewStore();
        var store = new AttachmentStore(Factory(), Targets(), root, Codec(), maxVideoBytes: 100_000);
        var (petId, _) = await NewPet();
        Assert.Equal(500L * 1024 * 1024, AttachmentStore.MaxVideoBytes);

        async Task Refused(string cause, string step, string name, byte[] bytes)
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => store.StageVideoAsync(name, new MemoryStream(bytes)));
            Assert.Contains(cause, error.Message);
            Assert.Contains(step, error.Message);
        }
        await Refused("500 MB", "upload it again", "big.mp4", Video(100_001));
        await Refused("is empty", "retry", "empty.mp4", []);
        await Refused("not a video", "upload it again", "photo.mp4", Jpeg(4, 4));
        await Refused("file name", "upload it again", "..\\escape.mp4", Video(64));
        using (var staged = await store.StageVideoAsync("exact.mp4", new MemoryStream(Video(100_000))))
            Assert.Contains(
                "'invoice'",
                (await Assert.ThrowsAsync<ToolException>(() => store.AddVideoAsync("invoice", petId, staged, null))).Message
            );
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>An assistant gets a video's details and a link to play it, never its content.</summary>
    [DbFact]
    public async Task Tools_give_a_video_link_and_no_content()
    {
        var (store, _) = NewStore();
        var (petId, _) = await NewPet();
        var tools = new AttachmentTools(store, new GatewayOptions { PublicUrl = "https://gateway.test.example/" });
        var video = Video(1000);
        using var staged = await store.StageVideoAsync("synthetic.mp4", new MemoryStream(video));
        var id = (await store.AddVideoAsync("pet", petId, staged, null)).Attachment.Id;

        var block = Assert.IsType<TextContentBlock>(Assert.Single(await tools.GetAsync(id)));
        Assert.Contains($"https://gateway.test.example/attachments/{id}/watch", block.Text);
        Assert.Contains("no video content", block.Text);
        Assert.DoesNotContain(Convert.ToBase64String(video[..48]), block.Text);
        Assert.Contains($"/attachments/{id}/watch", await tools.ListAsync(petId));
    }

    /// <summary>Over HTTP a video uploads, survives a cut-off attempt, is read in ranges, and is refused to everyone else.</summary>
    [DbFact]
    public async Task Over_http_a_video_is_uploaded_and_streamed_in_ranges_only_to_an_allowed_session()
    {
        var (store, root) = NewStore();
        var (petId, _) = await NewPet();
        var video = Video(200_000);
        await using var host = await WebAppTests.Host.StartAsync(
            configure: o => o.Users =
            [
                .. o.Users,
                new() { Subject = "https://idp.test/|google-oauth2|writer", Name = "Writer", Access = "write" },
                new() { Subject = "https://idp.test/|google-oauth2|reader", Name = "Reader", Access = "read" },
            ],
            services: s => s.AddSingleton(store),
            map: app => app.MapAttachments()
        );
        var metadata = $$"""{"kind":"pet","recordId":"{{petId}}"}""";
        MultipartFormDataContent Form() => Upload(video, metadata, "synthetic.mp4", "video/mp4");

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Post("/attachments/videos", Form())).StatusCode);
        var csrf = await host.SignIn("google-oauth2|writer");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Post("/attachments/videos", Form())).StatusCode);

        // The connection drops part way through the file: the form never ends.
        var sent = Form();
        var body = await sent.ReadAsByteArrayAsync();
        var cut = new ByteArrayContent(body[..(body.Length / 2)]);
        cut.Headers.ContentType = sent.Headers.ContentType;
        var interrupted = await host.Post("/attachments/videos", cut, csrf);
        Assert.Equal(HttpStatusCode.BadRequest, interrupted.StatusCode);
        Assert.Contains("retry", await interrupted.Content.ReadAsStringAsync());
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        var added = await host.Post("/attachments/videos", Form(), csrf);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var id = JsonDocument.Parse(await added.Content.ReadAsStringAsync())
            .RootElement.GetProperty("attachment").GetProperty("id").GetGuid();
        Assert.Contains("\"alreadyAttached\":true", await (await host.Post("/attachments/videos", Form(), csrf)).Content.ReadAsStringAsync());
        Assert.Single(await store.ListAsync(petId, null));
        var notVideo = await host.Post("/attachments/videos", Upload(Jpeg(4, 4), metadata, "synthetic.mp4", "video/mp4"), csrf);
        Assert.Contains("not a video", await notVideo.Content.ReadAsStringAsync());

        var path = $"/attachments/{id}/content";
        var all = await host.Send(HttpMethod.Get, path, null, SameOrigin);
        Assert.Equal("video/mp4", all.Content.Headers.ContentType!.MediaType);
        Assert.Equal(video, await all.Content.ReadAsByteArrayAsync());
        async Task Range(string range, int from, int to)
        {
            var part = await host.Send(HttpMethod.Get, path, null, SameOrigin, ("Range", range));
            Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
            Assert.Equal($"bytes {from}-{to}/{video.Length}", part.Content.Headers.ContentRange!.ToString());
            Assert.Equal(video[from..(to + 1)], await part.Content.ReadAsByteArrayAsync());
        }
        await Range("bytes=0-99", 0, 99);
        await Range("bytes=65530-131080", 65530, 131080);
        await Range("bytes=150000-", 150000, video.Length - 1);
        await Range("bytes=-500", video.Length - 500, video.Length - 1);
        Assert.Equal(
            HttpStatusCode.RequestedRangeNotSatisfiable,
            (await host.Send(HttpMethod.Get, path, null, SameOrigin, ("Range", "bytes=999999-"))).StatusCode
        );

        await host.SignIn("google-oauth2|reader");
        await Range("bytes=10-20", 10, 20);
        var readerCsrf = (await host.Session()).GetProperty("csrfToken").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Post("/attachments/videos", Form(), readerCsrf)).StatusCode);

        host.Cookies.Clear();
        var anonymous = await host.Send(HttpMethod.Get, path, null, SameOrigin, ("Range", "bytes=0-99"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var page = await host.Send(HttpMethod.Get, $"/attachments/{id}/watch");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.DoesNotContain("synthetic.mp4", await page.Content.ReadAsStringAsync());
    }

    private static string TempFile() => Path.Combine(Path.GetTempPath(), "ge-segmented-" + Guid.NewGuid().ToString("N"));

    // An MP4 file-type box followed by random bytes: enough to be stored and streamed, not to be played.
    private static byte[] Video(int size)
    {
        var video = RandomNumberGenerator.GetBytes(size);
        ReadOnlySpan<byte> start = "\0\0\0\u0014ftypisom\0\0\0\0"u8;
        start[..Math.Min(start.Length, size)].CopyTo(video);
        return video;
    }

    // A connection that drops after part of the file.
    private sealed class Interrupted(byte[] bytes, int after) : MemoryStream(bytes, 0, after)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            return read > 0 ? read : throw new IOException("Synthetic connection reset.");
        }
    }

    private static MultipartFormDataContent Upload(
        byte[] bytes,
        string metadata,
        string name = "synthetic.jpg",
        string type = "image/jpeg"
    )
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent
        {
            { file, "file", name },
            { new StringContent(metadata), "metadata" },
        };
    }

    private IDbContextFactory<CoreDbContext> Factory() => fx.Get<IDbContextFactory<CoreDbContext>>();

    private IEnumerable<IAttachmentTargets> Targets() => fx.Services!.GetServices<IAttachmentTargets>();

    private static DocumentFiles Codec() => new(RandomNumberGenerator.GetBytes(32));

    private (AttachmentStore Store, string Root) NewStore()
    {
        var root = Path.Combine(fx.DocumentRoot, "attachments-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return (new AttachmentStore(Factory(), Targets(), root, Codec()), root);
    }

    private async Task<(Guid Id, string Name)> NewPet()
    {
        var name = "Pet-" + Guid.NewGuid().ToString("N")[..8];
        await fx.Get<PetsTools>().AddPet(name, "Cat");
        await using var db = fx.Pets();
        return ((await PetLookup.MatchPetsAsync(db, name)).Single().SubjectId, name);
    }

    private static byte[] Jpeg(int width, int height) => Encode(width, height, SKEncodedImageFormat.Jpeg);

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format, bool noise = false)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        if (noise)
        {
            // Noise does not compress, so the file is as large as a real photo.
            var random = new Random(1);
            var pixels = new SKColor[width * height];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new SKColor((uint)random.Next() | 0xFF000000);
            bitmap.Pixels = pixels;
        }
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    // An EXIF block after the JPEG start marker: an orientation and a made-up description standing in for a location.
    private static byte[] WithExif(byte[] jpeg, ushort orientation)
    {
        var place = "SyntheticPlace\0"u8.ToArray();
        var tiff = new byte[8 + 2 + 2 * 12 + 4 + place.Length];
        "MM\0*"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(8), 2);
        void Entry(int at, ushort tag, ushort type, uint count, uint value)
        {
            BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(at + 4), count);
            BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(at + 8), value);
        }
        Entry(10, 0x010E, 2, (uint)place.Length, 38);
        Entry(22, 0x0112, 3, 1, (uint)orientation << 16);
        place.CopyTo(tiff, 38);
        var length = 2 + 6 + tiff.Length;
        return [.. jpeg[..2], 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8, .. tiff, .. jpeg[2..]];
    }
}
