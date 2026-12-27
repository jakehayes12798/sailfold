using System.Security.Claims;
using System.Security.Cryptography;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>The one way recording audio leaves the Gateway, for the phone and the web app alike.</summary>
internal static class RecordingAudio
{
    /// <summary>
    /// Checks the caller's access, logs the read and answers with the decrypted audio, honoring a byte range. The caller must
    /// already have checked the sign-in.
    /// </summary>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="http">The signed-in request.</param>
    /// <param name="service">The recording service, which decides access on every call.</param>
    /// <param name="web">True when a browser asked, which the access log records.</param>
    /// <returns>The audio, or an error naming the next step.</returns>
    internal static async Task<IResult> ServeAsync(
        Guid recordingId,
        HttpContext http,
        CallRecordingService service,
        bool web
    )
    {
        try
        {
            using var audit = Audit(http);
            var playback = await service.ReadAudioAsync(recordingId, web);
            if (playback is null)
                return PhoneUpload.Error(
                    404,
                    "This recording is missing or you cannot play it. Open the recordings you can access and choose an available item."
                );
            http.Response.OnCompleted(() =>
            {
                CryptographicOperations.ZeroMemory(playback.Bytes);
                return Task.CompletedTask;
            });
            return Results.File(playback.Bytes, playback.ContentType, enableRangeProcessing: true);
        }
        catch (ToolException ex)
        {
            return PhoneUpload.Error(400, ex.Message);
        }
    }

    /// <summary>Attributes what follows to the signed-in login.</summary>
    /// <param name="http">The signed-in request.</param>
    /// <returns>The audit scope, ended by disposing it.</returns>
    internal static IDisposable Audit(HttpContext http) =>
        AuditContext.Begin(
            $"{http.User.FindFirstValue("iss")}|{http.User.FindFirstValue("sub")}",
            "remote",
            http.TraceIdentifier
        );
}
