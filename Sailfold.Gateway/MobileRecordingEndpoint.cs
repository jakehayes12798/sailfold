using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.AspNetCore.Http.Features;

namespace Sailfold.Gateway;

/// <summary>Requires a currently valid native session for every recording action.</summary>
internal static class MobileRecordingEndpoint
{
    internal const string Limit = "mobile-recordings";
    internal const long MaxRequestBytes = PendingFolder.MaxBytes + 32 * 1024;
    private const int MaxMetadataBytes = 8 * 1024;
    private static readonly SemaphoreSlim UploadReaders = new(2, 2);
    private static readonly JsonSerializerOptions MetadataJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 3,
    };

    internal sealed record RecordingMetadata(
        string? Subject,
        string? Counterparty,
        DateTimeOffset? CalledAt,
        string? Direction,
        string? ConsentNote,
        string? Notes,
        DateOnly? ExpiresOn
    );

    internal static IResult Capabilities(HttpContext http, CallRecordingService service)
    {
        if (Gate(http, write: false) is { } rejection)
            return rejection;
        var playback = service.MobileStorageAvailable;
        return Results.Ok(
            new RecordingCapabilities(playback && GatewayPolicy.AccessOf(http.User) == "write", playback)
        );
    }

    internal static async Task<IResult> PreviewAsync(
        HttpContext http,
        CallRecordingService service,
        MobileRecordingDrafts drafts
    )
    {
        if (Gate(http, write: true) is { } rejection)
            return rejection;
        if (http.Request.ContentLength > MaxRequestBytes)
            return TooLarge();
        if (!service.MobileStorageAvailable)
            return Error(
                503,
                "The encrypted recording store is unavailable. Ask the gateway operator to check the document store directory and encryption configuration, then preview again."
            );
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxRequestBytes;
        if (!await UploadReaders.WaitAsync(0, http.RequestAborted))
            return Error(
                429,
                "The gateway is reading other recording uploads. Wait for those previews, then retry."
            );

        byte[]? bytes = null;
        RecordingUpload? upload = null;
        try
        {
            var (fileName, metadata, audio) = await ReadUploadAsync(
                http.Request,
                http.RequestAborted
            );
            bytes = audio;
            using var audit = RecordingAudio.Audit(http);
            upload = await service.PreviewUploadAsync(
                new RecordingImport(
                    metadata.Subject,
                    fileName,
                    metadata.Counterparty,
                    metadata.CalledAt,
                    metadata.Direction,
                    "phone-app",
                    "android-share",
                    metadata.ConsentNote,
                    metadata.Notes,
                    metadata.ExpiresOn
                ),
                audio
            );
            bytes = null;
            var draft = drafts.Add(MobileSession.Require(http), upload);
            if (draft is null)
                return Error(
                    429,
                    "The gateway already holds three recording previews. Save or discard one, then preview again."
                );
            upload = null;
            var reviewed = draft.Upload;
            return Results.Ok(
                new RecordingPreview(
                    draft.Id,
                    draft.ExpiresAt,
                    reviewed.SubjectId,
                    reviewed.Subject,
                    reviewed.Counterparty,
                    reviewed.FileName,
                    reviewed.ContentType,
                    reviewed.SizeBytes,
                    reviewed.DurationSeconds,
                    CallRecordingService.ConsentReminder
                )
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
                "The recording metadata is not valid JSON. Check its field names and dates, then preview again."
            );
        }
        catch (InvalidDataException)
        {
            return Error(
                400,
                "The recording form is incomplete or malformed. Share one audio file and preview again."
            );
        }
        catch (ToolException ex)
        {
            return Error(400, ex.Message);
        }
        finally
        {
            upload?.Dispose();
            if (bytes is not null)
                CryptographicOperations.ZeroMemory(bytes);
            UploadReaders.Release();
        }
    }

    internal static async Task<IResult> ConfirmAsync(
        Guid draftId,
        HttpContext http,
        CallRecordingService service,
        MobileRecordingDrafts drafts
    )
    {
        if (Gate(http, write: true) is { } rejection)
            return rejection;
        var (draft, busy) = drafts.Begin(draftId, MobileSession.Require(http));
        if (busy)
            return Error(
                409,
                "That recording preview is already being saved. Wait for it to finish before retrying."
            );
        if (draft is null)
            return MissingDraft();
        var saved = false;
        try
        {
            using var audit = RecordingAudio.Audit(http);
            var result = await service.ConfirmUploadAsync(draft.Upload);
            saved = true;
            return Results.Ok(result);
        }
        catch (ToolException ex)
        {
            return Error(400, ex.Message);
        }
        finally
        {
            drafts.Finish(draft, saved);
        }
    }

    internal static IResult Discard(Guid draftId, HttpContext http, MobileRecordingDrafts drafts)
    {
        if (Gate(http, write: true) is { } rejection)
            return rejection;
        return drafts.Discard(draftId, MobileSession.Require(http))
            ? Results.NoContent()
            : MissingDraft();
    }

    internal static async Task<IResult> PlayAsync(
        Guid recordingId,
        HttpContext http,
        CallRecordingService service
    )
    {
        if (Gate(http, write: false) is { } rejection)
            return rejection;
        return await RecordingAudio.ServeAsync(recordingId, http, service, web: false);
    }

    internal static IResult NativeSessionRequired() =>
        Error(
            401,
            "Call recordings require a current mobile session. Sign in on the phone again and retry."
        );

    private static IResult? Gate(HttpContext http, bool write)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!http.Request.IsHttps)
            return Error(
                400,
                "Call recordings require HTTPS. Check your gateway address and reconnect before retrying.",
                ProblemCodes.HttpsRequired
            );
        if (http.Features.Get<MobileSession>() is null)
            return NativeSessionRequired();
        var access = GatewayPolicy.AccessOf(http.User);
        if (access is not ("read" or "write"))
            return Error(
                403,
                "The current token cannot read call recordings. Ask the gateway administrator to check access, then sign in again."
            );
        if (write && access != "write")
            return Error(
                403,
                "The current token has read-only gateway access. Ask the administrator for write access, then sign in again."
            );
        return null;
    }

    private static readonly UploadMessages Messages = new(
        "The recording request must use multipart form data. Share the audio file from the app and try again.",
        "The recording form boundary is missing or invalid. Preview the file again from the app.",
        "The recording has no valid audio filename of at most 255 characters. Rename it and share it again.",
        "The recording form must have one file and at most one metadata field. Remove duplicates and try again.",
        "The recording preview has no audio file. Choose one WAV, MP3, or M4A and try again."
    );

    private static async Task<(string FileName, RecordingMetadata Metadata, byte[] Bytes)> ReadUploadAsync(
        HttpRequest request,
        CancellationToken token
    )
    {
        var (fileName, bytes, metadataBytes) = await MultipartUpload.ReadAsync(
            request,
            PendingFolder.MaxBytes,
            MaxMetadataBytes,
            MaxRequestBytes,
            Messages,
            token
        );
        RecordingMetadata? metadata = null;
        try
        {
            if (metadataBytes is not null)
                metadata = JsonSerializer.Deserialize<RecordingMetadata>(metadataBytes, MetadataJson)
                    ?? throw new JsonException();
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
        finally
        {
            if (metadataBytes is not null)
                CryptographicOperations.ZeroMemory(metadataBytes);
        }
        return (
            fileName,
            metadata ?? new RecordingMetadata(null, null, null, null, null, null, null),
            bytes
        );
    }

    private static IResult Error(int status, string message, string? code = null) =>
        ApiProblem.Result(status, message, code);

    private static IResult TooLarge() =>
        Error(
            413,
            "The audio or metadata exceeds the upload limit. Share one complete audio file of at most 50 MB and shorten any notes."
        );

    private static IResult MissingDraft() =>
        Error(
            404,
            "That recording preview is expired or unavailable to this session. Preview the audio again before saving."
        );
}
