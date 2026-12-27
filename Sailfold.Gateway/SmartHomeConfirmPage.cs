using System.Net;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// The page where a person confirms a smart home change (ADR-0023). It is opened with a one-use link, shows what will happen and
/// changes nothing until a button is pressed. No assistant tool confirms.
/// </summary>
public static class SmartHomeConfirmPage
{
    /// <summary>The route.</summary>
    public const string Route = "/smarthome/confirm";

    /// <summary>The rate-limit policy.</summary>
    public const string Limit = "smarthome-confirm";

    private const int MaxRequestBytes = 4 * 1024;

    private const string Expired =
        "<p>This link has expired, was already used or was cancelled. Ask your assistant for a new one.</p>";

    /// <summary>Maps the page and its form post.</summary>
    /// <param name="app">The application.</param>
    public static void Map(WebApplication app)
    {
        // A browser signed in to the web app sends its cookie here and cannot add the CSRF header from a plain form. The one-use
        // state is what a forged request would be missing, and the change is made as the person who asked, not the cookie's.
        var exempt = new CsrfExemptMetadata();
        app.MapGet(Route, async (HttpContext c, SmartHomeControl control) =>
            {
                NoStore(c);
                var state = c.Request.Query["state"].FirstOrDefault();
                return await control.PendingAsync(state) is { } pending
                    ? Page(Form(state!, pending), 200)
                    : Page(Expired, 400);
            })
            .AllowAnonymous()
            .WithMetadata(exempt)
            .RequireRateLimiting(Limit);
        app.MapPost(Route, async (HttpContext c, SmartHomeControl control) =>
            {
                NoStore(c);
                if (!c.Request.HasFormContentType)
                    return Page(
                        "<p>Open the link from your assistant and use the buttons on that page.</p>",
                        400
                    );
                var form = await c.Request.ReadFormAsync(c.RequestAborted);
                // Only the confirm button makes the change; anything else cancels.
                var result = await control.ConfirmAsync(
                    form["state"].FirstOrDefault(),
                    form["decision"].FirstOrDefault() == "confirm"
                );
                return Page(
                    $"<p>{WebUtility.HtmlEncode(result.Message)}</p>",
                    result.Done ? 200 : 400
                );
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes), exempt)
            .RequireRateLimiting(Limit);
    }

    /// <summary>Builds the form.</summary>
    /// <param name="state">The one-use state.</param>
    /// <param name="pending">What confirming does.</param>
    /// <returns>The HTML fragment.</returns>
    internal static string Form(string state, SmartHomePendingControl pending) => $"""
        <h1>Confirm a smart home change</h1>
        <p><strong>{WebUtility.HtmlEncode(pending.WillDo)}</strong></p>
        <p>Asked by {WebUtility.HtmlEncode(pending.RequestedBy)}. Nothing has changed yet. If you did not ask for this, cancel.</p>
        <form method="post" action="{Route}">
        <input type="hidden" name="state" value="{WebUtility.HtmlEncode(state)}">
        <p><button type="submit" name="decision" value="confirm">Confirm</button>
        <button type="submit" name="decision" value="cancel">Cancel</button></p>
        </form>
        """;

    private static void NoStore(HttpContext c)
    {
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private static IResult Page(string body, int status) =>
        Results.Content(
            $"<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Sailfold</title><body style=\"font-family:sans-serif;margin:2rem;max-width:36rem\">{body}",
            "text/html; charset=utf-8",
            statusCode: status
        );
}
