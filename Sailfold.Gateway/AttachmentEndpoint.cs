using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// Uploads and serves attached photos and videos for Sailfold's own apps: a phone session or a web app session. An AI connector's token is
/// refused here; an assistant receives a photo only through the <c>get_attachment</c> tool, one at a time, and never a video.
/// </summary>
internal static class AttachmentEndpoint
{
    /// <summary>The rate limit of the attachment routes.</summary>
    internal const string Limit = "attachments";

    private const long MaxRequestBytes = AttachmentStore.MaxBytes + 32 * 1024;
    private const long MaxVideoRequestBytes = AttachmentStore.MaxVideoBytes + 32 * 1024;
    private const int MaxMetadataBytes = 8 * 1024;
    private static readonly SemaphoreSlim UploadReaders = new(2, 2);
    // Videos take minutes on a slow connection, so they do not hold up photos.
    private static readonly SemaphoreSlim VideoReaders = new(2, 2);
    private static readonly JsonSerializerOptions MetadataJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 3,
    };
    private static readonly UploadMessages Messages = new(
        "The photo upload must use multipart form data with a file part and a metadata part. Choose the photo again in the app.",
        "The photo upload's form boundary is missing or invalid. Choose the photo again and retry.",
        "The photo has no valid file name of at most 255 characters. Rename it and upload it again.",
        "A photo upload takes one file and one metadata field. Upload photos one at a time.",
        "The upload has no photo. Choose one JPEG, PNG, WebP or HEIC file and try again."
    );

    private static readonly UploadMessages VideoMessages = new(
        "The video upload must use multipart form data with a file part and a metadata part. Choose the video again in the app.",
        "The video upload's form boundary is missing or invalid. Choose the video again and retry.",
        "The video has no valid file name of at most 255 characters. Rename it and upload it again.",
        "A video upload takes one file and one metadata field. Upload videos one at a time.",
        "The upload has no video. Choose one MP4, MOV, 3GP or WebM file and try again."
    );

    internal sealed record AttachmentMetadata(string? Kind, Guid? RecordId, string? Caption);

    /// <summary>Maps <c>POST /attachments</c> and <c>/attachments/videos</c>, and <c>GET /attachments/{id}/content</c>,
    /// <c>/view</c> and <c>/watch</c>.</summary>
    /// <param name="app">The route builder.</param>
    internal static void MapAttachments(this IEndpointRouteBuilder app)
    {
        app.MapApi(HttpMethods.Post, "/attachments", UploadAsync)
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .Produces<AttachmentAdded>()
            .Documented(
                "addPhoto",
                "Attachments",
                "Attach a photo to a record",
                "Stores one JPEG, PNG, WebP or HEIC photo on a record the member may change. Sending the same photo to the same record again adds nothing and says it was already attached.",
                new(ApiAuth.PhoneOrWeb, [400, 413, 415], typeof(AttachmentMetadata), FileField: "file")
            );
        app.MapApi(HttpMethods.Post, "/attachments/videos", UploadVideoAsync)
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .WithMetadata(new RequestSizeLimitAttribute(MaxVideoRequestBytes))
            .Produces<AttachmentAdded>()
            .Documented(
                "addVideo",
                "Attachments",
                "Attach a video to a record",
                "Stores one MP4, MOV, 3GP or WebM video on a record the member may change. Retrying the same video does not add it twice.",
                new(ApiAuth.PhoneOrWeb, [400, 413, 415], typeof(AttachmentMetadata), FileField: "file")
            );
        app.MapApi(HttpMethods.Get, "/attachments/{attachmentId:guid}/content", ContentAsync)
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .WithMetadata(new SameOriginReadMetadata())
            .Documented(
                "getAttachmentContent",
                "Attachments",
                "Read an attached photo or video",
                "Answers with the file as it was uploaded, and writes the access log.",
                new(ApiAuth.PhoneOrWeb, [400, 404], ResponseContentType: "application/octet-stream")
            );
        app.MapGet("/attachments/{attachmentId:guid}/view", View)
            .AllowAnonymous()
            .RequireRateLimiting(Limit)
            .WithMetadata(new CsrfExemptMetadata())
            .ExcludeFromDescription();
        app.MapGet("/attachments/{attachmentId:guid}/watch", Watch)
            .AllowAnonymous()
            .RequireRateLimiting(Limit)
            .WithMetadata(new CsrfExemptMetadata())
            .ExcludeFromDescription();
    }

    // Neither page holds record data, so neither needs sign-in: its media request is same-origin and carries the session, which
    // a link opened from another site would not.
    private static IResult View(Guid attachmentId, HttpContext http) =>
        Page(
            http,
            "photo",
            $"""<img src="{ApiRoutes.Prefix}/attachments/{attachmentId}/content" alt="Attached photo. If it does not show, sign in to the Sailfold website, then reload this page." style="max-width:100%">"""
        );

    private static IResult Watch(Guid attachmentId, HttpContext http) =>
        Page(
            http,
            "video",
            $"""<video src="{ApiRoutes.Prefix}/attachments/{attachmentId}/content" controls playsinline preload="metadata" aria-label="Attached video" style="max-width:100%;max-height:85vh"></video>"""
        );

    private static IResult Page(HttpContext http, string what, string media)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Content(
            $"""<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Sailfold {what}</title><body style="font-family:sans-serif;margin:1rem">{media}<p><a href="/">Sign in to Sailfold</a>, then reload this page, if the {what} does not show.</p>""",
            "text/html; charset=utf-8"
        );
    }

    private static async Task<IResult> UploadAsync(HttpContext http, AttachmentStore store)
    {
        if (Gate(http, write: true) is { } rejection)
            return rejection;
        if (http.Request.ContentLength > MaxRequestBytes)
            return TooLarge();
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxRequestBytes;
        if (!await UploadReaders.WaitAsync(0, http.RequestAborted))
            return Error(429, "The gateway is reading other photo uploads. Wait a moment, then retry.");

        byte[]? bytes = null;
        try
        {
            var (fileName, file, metadataBytes) = await MultipartUpload.ReadAsync(
                http.Request,
                AttachmentStore.MaxBytes,
                MaxMetadataBytes,
                MaxRequestBytes,
                Messages,
                http.RequestAborted
            );
            bytes = file;
            var metadata = metadataBytes is null
                ? null
                : JsonSerializer.Deserialize<AttachmentMetadata>(metadataBytes, MetadataJson);
            if (metadata?.RecordId is not { } recordId)
                return Error(
                    400,
                    "The upload does not say what to attach the photo to. Send a metadata field with kind and recordId."
                );
            using var audit = RecordingAudio.Audit(http);
            return Results.Ok(
                await store.AddAsync(metadata.Kind, recordId, fileName, bytes, metadata.Caption)
            );
        }
        catch (BadHttpRequestException ex)
            when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TooLarge();
        }
        catch (JsonException)
        {
            return Error(
                400,
                "The photo's metadata is not valid JSON with kind, recordId and caption. Check the field names and the id, then retry."
            );
        }
        catch (InvalidDataException)
        {
            return Error(400, "The photo upload is incomplete or malformed. Choose the photo again and retry.");
        }
        catch (ToolException ex)
        {
            return Error(400, ex.Message);
        }
        finally
        {
            if (bytes is not null)
                CryptographicOperations.ZeroMemory(bytes);
            UploadReaders.Release();
        }
    }

    private static async Task<IResult> UploadVideoAsync(HttpContext http, AttachmentStore store)
    {
        if (Gate(http, write: true) is { } rejection)
            return rejection;
        if (http.Request.ContentLength > MaxVideoRequestBytes)
            return VideoTooLarge();
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxVideoRequestBytes;
        if (!await VideoReaders.WaitAsync(0, http.RequestAborted))
            return Error(429, "The gateway is receiving other videos. Wait for them to finish, then retry.");

        StagedVideo? video = null;
        try
        {
            var (_, staged, metadataBytes) = await MultipartUpload.ReadAsync(
                http.Request,
                (fileName, body) => store.StageVideoAsync(fileName, body, http.RequestAborted),
                discarded => discarded.Dispose(),
                MaxMetadataBytes,
                MaxVideoRequestBytes,
                VideoMessages,
                http.RequestAborted
            );
            video = staged;
            var metadata = metadataBytes is null
                ? null
                : JsonSerializer.Deserialize<AttachmentMetadata>(metadataBytes, MetadataJson);
            if (metadata?.RecordId is not { } recordId)
                return Error(
                    400,
                    "The upload does not say what to attach the video to. Send a metadata field with kind and recordId."
                );
            using var audit = RecordingAudio.Audit(http);
            return Results.Ok(await store.AddVideoAsync(metadata.Kind, recordId, video, metadata.Caption));
        }
        catch (BadHttpRequestException ex)
            when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return VideoTooLarge();
        }
        catch (InvalidDataException ex)
            when (ex.InnerException is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            return VideoTooLarge();
        }
        catch (JsonException)
        {
            return Error(
                400,
                "The video's metadata is not valid JSON with kind, recordId and caption. Check the field names and the id, then retry."
            );
        }
        catch (ToolException ex)
        {
            return Error(400, ex.Message);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return Error(
                400,
                "The video upload stopped before it finished, or was malformed, so nothing was saved. Check the connection and retry the same video; it is not added twice."
            );
        }
        finally
        {
            video?.Dispose();
            VideoReaders.Release();
        }
    }

    private static async Task<IResult> ContentAsync(
        Guid attachmentId,
        HttpContext http,
        AttachmentStore store
    )
    {
        if (Gate(http, write: false) is { } rejection)
            return rejection;
        try
        {
            using var audit = RecordingAudio.Audit(http);
            var content = await store.OpenAsync(attachmentId);
            if (content is null)
                return Error(
                    404,
                    "This photo or video is missing or you cannot see it. Open the record again and choose a current one."
                );
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            // The result disposes the stream. Range requests are how a player seeks.
            return Results.Stream(content.Content, content.Attachment.ContentType, enableRangeProcessing: true);
        }
        catch (ToolException ex)
        {
            return Error(400, ex.Message);
        }
    }

    private static IResult? Gate(HttpContext http, bool write)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!http.Request.IsHttps)
            return Error(
                400,
                "Attached photos and videos require HTTPS. Check the gateway address and reconnect before retrying.",
                ProblemCodes.HttpsRequired
            );
        if (
            http.User.Identity?.AuthenticationType != WebSignIn.SessionScheme
            && http.Features.Get<MobileSession>() is null
        )
            return Error(
                401,
                "Attached photos and videos accept only a Sailfold phone or web app sign-in. Sign in to the app or website and retry."
            );
        var access = GatewayPolicy.AccessOf(http.User);
        if (access is not ("read" or "write"))
            return Error(
                403,
                "This account cannot see attached photos or videos. Ask the household administrator to check its access, then sign in again."
            );
        if (write && access != "write")
            return Error(
                403,
                "This account is read-only, so it cannot add photos or videos. Ask the household administrator for write access, then sign in again."
            );
        return null;
    }

    private static IResult Error(int status, string message, string? code = null) =>
        ApiProblem.Result(status, message, code);

    private static IResult VideoTooLarge() =>
        Error(
            413,
            $"The video exceeds the {AttachmentStore.MaxVideoBytes / 1024 / 1024} MB upload limit. Trim it or choose a smaller copy and upload it again."
        );

    private static IResult TooLarge() =>
        Error(
            413,
            $"The photo exceeds the {AttachmentStore.MaxBytes / 1024 / 1024} MB upload limit. Choose a smaller copy and upload it again."
        );
}
