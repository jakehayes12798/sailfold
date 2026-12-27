using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>
/// Marks a read-only route that a browser element requests by itself, such as an audio source, so it cannot send the CSRF header.
/// A web session may use it only with a GET or HEAD that the browser reports as coming from this site.
/// </summary>
internal sealed class SameOriginReadMetadata;

/// <summary>Serves recording audio to the web app's player, to a signed-in browser only.</summary>
internal static class WebRecordingEndpoint
{
    /// <summary>The rate limit of the audio route. A player asks for several ranges while a member seeks.</summary>
    internal const string Limit = "web-recordings";

    /// <summary>Maps <c>GET /web/recordings/{recordingId}/audio</c>.</summary>
    /// <param name="app">The route builder.</param>
    internal static void MapWebRecordings(this IEndpointRouteBuilder app) =>
        app.MapApi(HttpMethods.Get, "/web/recordings/{recordingId:guid}/audio", PlayAsync)
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .WithMetadata(new SameOriginReadMetadata())
            .Documented(
                "getWebRecordingAudio",
                "Call recordings",
                "Play a recording in the web app",
                "Answers with the audio of a recording the member may play, and writes the access log.",
                new(ApiAuth.Web, [400, 404], ResponseContentType: "audio/*")
            );

    private static async Task<IResult> PlayAsync(
        Guid recordingId,
        HttpContext http,
        CallRecordingService service
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        // A token reaching this route would skip the checks a phone session gets on /mobile/recordings.
        if (http.User.Identity?.AuthenticationType != WebSignIn.SessionScheme)
            return PhoneUpload.Error(
                401,
                "This recording address accepts only the web app's sign-in. Sign in on the Sailfold website and play it there."
            );
        if (!http.Request.IsHttps)
            return PhoneUpload.Error(
                400,
                "Call recordings require HTTPS. Open the web app at its https address and try again.",
                ProblemCodes.HttpsRequired
            );
        if (GatewayPolicy.AccessOf(http.User) is not ("read" or "write"))
            return PhoneUpload.Error(
                403,
                "This account cannot read call recordings. Ask the household administrator to check its access, then sign in again."
            );
        return await RecordingAudio.ServeAsync(recordingId, http, service, web: true);
    }
}
