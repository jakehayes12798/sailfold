using System.Net;
using Sailfold.Lens.Mail;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// The pages for connecting a Google mailbox. A link from <c>start_mailbox_connection</c> opens a page that says who will be able to
/// read the mailbox; going on to Google needs the web app session of the person who asked (<see cref="RequesterSession">RequesterSession</see>).
/// Also serves the public privacy policy Google's consent screen links to.
/// </summary>
internal static class MailboxPages
{
    /// <summary>The rate limit policy name.</summary>
    internal const string Limit = "google-connect";

    /// <summary>The privacy policy. It describes what the software does and names no household.</summary>
    internal const string Privacy = """
        <h1>Sailfold privacy policy</h1>
        <p>Sailfold is source-available software that a household runs on its own computer. It is not a hosted service.</p>
        <h2>Google data</h2>
        <p>A household member may connect a Gmail mailbox with read-only access. Sailfold searches and reads mail only when a signed-in household member asks. It asks Google's Gmail service for the results and passes them to that member's AI assistant, whose provider processes them under its own terms.</p>
        <p>Sailfold does not store message content or addresses from the mailbox, does not send, change or delete mail, and does not sell Google data, use it for advertising or use it to train models. It stores a sign-in token in the household's secret manager and keeps a log of who used a mailbox, without message content.</p>
        <p>Disconnecting a mailbox revokes the sign-in and deletes the token. Access can also be removed in the Google account's third-party connections.</p>
        <p>Sailfold's use of information received from Google APIs adheres to the <a href="https://developers.google.com/terms/api-services-user-data-policy">Google API Services User Data Policy</a>, including the Limited Use requirements.</p>
        <p>Questions: open an issue at <a href="https://github.com/jakehayes12798/sailfold">the project page</a>.</p>
        """;

    /// <summary>Wraps trusted HTML in a plain page.</summary>
    /// <param name="body">HTML in which any outside text is already encoded.</param>
    /// <returns>The page.</returns>
    internal static string Page(string body) =>
        "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Sailfold</title><body style=\"font-family:sans-serif;line-height:1.6;max-width:40rem;margin:2rem auto;padding:0 1rem\">"
        + body;

    private const string Gone =
        "<p>This link has expired or was already used. Ask your assistant for a new one.</p>";

    private const string Route = "/google/connect";
    private const string Flow = "google";

    /// <summary>The page shown before going to Google.</summary>
    /// <param name="consent">Who is connecting what.</param>
    /// <param name="next">The HTML that goes on from here.</param>
    /// <returns>The page.</returns>
    internal static string Consent(MailboxConsent consent, string next)
    {
        var who = consent.Shared
            ? $"Every adult in {WebUtility.HtmlEncode(consent.PersonName)}'s household"
            : $"{WebUtility.HtmlEncode(consent.PersonName)}, and no one else in the household,";
        return Page(
            $"<h1>Connect a mailbox</h1><p>{who} will be able to search and read the Google mailbox you sign in to, saved as <b>{WebUtility.HtmlEncode(consent.Alias)}</b>.</p><p>Continue only if you asked for this link.</p>{next}"
        );
    }

    /// <summary>Maps <c>/google/connect</c>, <c>/google/callback</c> and <c>/privacy</c>.</summary>
    /// <param name="app">The web application.</param>
    internal static void MapMailboxPages(this WebApplication app)
    {
        app.MapGet("/privacy", () => Html(Page(Privacy), StatusCodes.Status200OK)).AllowAnonymous();
        app.MapGet(Route, async (HttpContext c, MailboxService mailboxes) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                var state = c.Request.Query["state"].FirstOrDefault();
                var consent = await mailboxes.ConsentAsync(state);
                return consent is null
                    ? Html(Page(Gone), StatusCodes.Status400BadRequest)
                    : Html(
                        Consent(consent, RequesterSession.ContinueForm(Route, state!)),
                        StatusCodes.Status200OK
                    );
            })
            .AllowAnonymous()
            .RequireRateLimiting(Limit);
        app.MapPost(Route, async (HttpContext c, MailboxService mailboxes) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                var state = c.Request.HasFormContentType
                    ? (await c.Request.ReadFormAsync(c.RequestAborted))["state"].FirstOrDefault()
                    : null;
                var consent = await mailboxes.ConsentAsync(state);
                if (consent is null)
                    return Html(Page(Gone), StatusCodes.Status400BadRequest);
                if (await RequesterSession.PersonAsync(c) != consent.PersonId)
                    return RequesterSession.Refused(Route, state!);
                RequesterSession.Bind(c, Flow, state!, consent.PersonId);
                return Html(
                    Consent(
                        consent,
                        $"<p><a href=\"{WebUtility.HtmlEncode(consent.GoogleUrl)}\">Continue to Google</a></p>"
                    ),
                    StatusCodes.Status200OK
                );
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
            .RequireRateLimiting(Limit);
        app.MapGet("/google/callback", async (HttpContext c, MailboxService mailboxes) =>
            {
                c.Response.Headers.CacheControl = "no-store";
                var state = c.Request.Query["state"].FirstOrDefault();
                var (connected, message) = await mailboxes.CompleteAsync(
                    state,
                    c.Request.Query["code"].FirstOrDefault(),
                    c.Request.Query["error"].FirstOrDefault(),
                    RequesterSession.Bound(c, Flow, state)
                );
                return Html(
                    Page($"<p>{WebUtility.HtmlEncode(message)}</p>"),
                    connected ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest
                );
            })
            .AllowAnonymous()
            .RequireRateLimiting(Limit);
    }

    private static IResult Html(string html, int status) =>
        Results.Content(html, "text/html; charset=utf-8", statusCode: status);
}
