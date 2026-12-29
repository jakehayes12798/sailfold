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

    /// <summary>Maps the page and its button.</summary>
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
            .RequireRateLimiting("health-systems-callback");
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
            .RequireRateLimiting("health-systems-callback");
    }

    private static string Intro(PendingHealthSignIn pending) =>
        $"<h1>Connect a health record</h1><p><b>{WebUtility.HtmlEncode(pending.ProviderName)}</b>: {WebUtility.HtmlEncode(RequesterSession.SavedTo(pending.PersonName))}</p><p>Sign in to that person's own portal record. Continue only if you asked for this link.</p>";
}
