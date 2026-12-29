using System.Net;
using Sailfold.Lens.Health.Services;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// The page a link from <c>start_health_connection</c> opens. It names whose record will be connected, and gives the portal's sign-in
/// address only to a browser signed in to the web app as the person who asked (<see cref="RequesterSession">RequesterSession</see>).
/// </summary>
internal static class HealthConnectPage
{
    /// <summary>The route.</summary>
    internal const string Route = "/health-systems/connect";

    /// <summary>The kind of link, as <see cref="RequesterSession">RequesterSession</see> marks a browser for it.</summary>
    internal const string Flow = "health";

    private const string Gone =
        "<p>This link has expired or was already used. Ask your assistant for a new one.</p>";

    /// <summary>Maps the page, its button and the portal's callback.</summary>
    /// <param name="app">The web application.</param>
    internal static void MapHealthConnectPage(this WebApplication app)
    {
        app.MapGet("/health-systems/connect", (HttpContext c, HealthSystemSignIn signIn) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                var state = c.Request.Query["state"].FirstOrDefault();
                return signIn.Find(state) is { } pending
                    ? RequesterSession.Page(Intro(pending) + RequesterSession.ContinueForm(Route, state!), 200)
                    : RequesterSession.Page(Gone, 400);
            })
            .AllowAnonymous()
            .RequireRateLimiting(GatewayRateLimit.HealthCallbackLimit);
        app.MapPost("/health-systems/connect", async (HttpContext c, HealthSystemSignIn signIn) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                var state = c.Request.HasFormContentType
                    ? (await c.Request.ReadFormAsync(c.RequestAborted))["state"].FirstOrDefault()
                    : null;
                if (signIn.Find(state) is not { } pending)
                    return RequesterSession.Page(Gone, 400);
                if (await RequesterSession.PersonAsync(c) != pending.CallerPersonId)
                    return RequesterSession.Refused(Route, state!);
                RequesterSession.Bind(c, Flow, state!, pending.CallerPersonId);
                return RequesterSession.Page(
                    Intro(pending)
                        + $"<p><a href=\"{WebUtility.HtmlEncode(pending.AuthorizeUrl)}\">Continue to the patient portal</a></p>",
                    200
                );
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
            .RequireRateLimiting(GatewayRateLimit.HealthCallbackLimit);

        // The health system app registers an HTTPS redirect. A sign-in started from chat (start_health_connection) is finished here, and only when the
        // state is one the server issued, once, before it expires. Anything else is the local --health-connect sign-in: the browser (on the same PC) is
        // handed on to its listener. The target is fixed, so it cannot be used to redirect anywhere else; the code in the query is useless without the
        // sign-in's PKCE verifier. Pages carry no token, code or secret, and an unknown state gets the same answer as before.
        app.MapGet("/health-systems/callback", async (HttpContext c, HealthSystemSignIn healthSignIn) =>
            {
                var result = await healthSignIn.CompleteAsync(
                    c.Request.Query["state"],
                    c.Request.Query["code"],
                    c.Request.Query["error"].FirstOrDefault(),
                    RequesterSession.Bound(c, HealthConnectPage.Flow, c.Request.Query["state"])
                );
                if (result.Kind == HealthCallbackKind.NotOurs)
                    return Results.Redirect("http://localhost:8765/callback" + c.Request.QueryString.Value);
                c.Response.Headers.CacheControl = "no-store";
                c.Response.Headers["Referrer-Policy"] = "no-referrer";
                return Results.Content(
                    $"<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Sailfold</title><p style=\"font-family:sans-serif;font-size:1.1rem;margin:2rem\">{WebUtility.HtmlEncode(result.Message)}</p>",
                    "text/html; charset=utf-8",
                    statusCode: result.Kind == HealthCallbackKind.Connected ? 200 : 400
                );
            })
            .AllowAnonymous()
            .RequireRateLimiting(GatewayRateLimit.HealthCallbackLimit);
    }

    private static string Intro(PendingHealthSignIn pending) =>
        $"<h1>Connect a health record</h1><p><b>{WebUtility.HtmlEncode(pending.ProviderName)}</b>: {WebUtility.HtmlEncode(RequesterSession.SavedTo(pending.PersonName))}</p><p>Sign in to that person's own portal record. Continue only if you asked for this link.</p>";
}
