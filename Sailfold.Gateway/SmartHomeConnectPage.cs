using System.Net;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.AspNetCore.Mvc;

namespace Sailfold.Gateway;

/// <summary>
/// The page where the owner pastes the Home Assistant access token, so it never passes through chat (ADR-0023). It is opened with a
/// one-use link from <c>start_home_assistant_connection</c>; the page and its replies never contain the token.
/// </summary>
public static class SmartHomeConnectPage
{
    /// <summary>The route.</summary>
    public const string Route = "/smarthome/connect";

    /// <summary>The rate-limit policy.</summary>
    public const string Limit = "smarthome-connect";

    /// <summary>Largest accepted form.</summary>
    public const int MaxRequestBytes = 16 * 1024;

    /// <summary>Maps the page and its form post.</summary>
    /// <param name="app">The application.</param>
    public static void Map(WebApplication app)
    {
        app.MapGet(Route, (HttpContext c, SmartHomeConnections connections) =>
            {
                NoStore(c);
                var state = c.Request.Query["state"].FirstOrDefault();
                return connections.PendingOrigin(state) is { } origin
                    ? Page(Form(state!, origin), 200)
                    : Page(
                        "<p>This link has expired or was already used. Ask your assistant for a new one.</p>",
                        400
                    );
            })
            .AllowAnonymous()
            .RequireRateLimiting(Limit);
        app.MapPost(Route, async (HttpContext c, SmartHomeConnections connections) =>
            {
                NoStore(c);
                if (!c.Request.HasFormContentType)
                    return Page(
                        "<p>Open the link from your assistant and use the form on that page.</p>",
                        400
                    );
                var form = await c.Request.ReadFormAsync(c.RequestAborted);
                var result = await connections.CompleteAsync(
                    form["state"].FirstOrDefault(),
                    form["token"].FirstOrDefault(),
                    c.RequestAborted
                );
                var back = result.Connected
                    ? ""
                    : "<p>Use your browser's back button to try again.</p>";
                return Page(
                    $"<p>{WebUtility.HtmlEncode(result.Message)}</p>{back}",
                    result.Connected ? 200 : 400
                );
            })
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .RequireRateLimiting(Limit);
    }

    /// <summary>Builds the form.</summary>
    /// <param name="state">The one-use state.</param>
    /// <param name="origin">The hub being connected.</param>
    /// <returns>The HTML fragment.</returns>
    internal static string Form(string state, string origin) => $"""
        <h1>Connect Home Assistant</h1>
        <p>Sailfold will connect to <strong>{WebUtility.HtmlEncode(
            origin
        )}</strong>. It reads only the entities you choose afterwards. It switches nothing unless you later turn on control for a light or plug.</p>
        <p>In Home Assistant, open your user profile, choose Security, and create a long-lived access token. Paste it here. Do not send it in chat.</p>
        <form method="post" action="{Route}">
        <input type="hidden" name="state" value="{WebUtility.HtmlEncode(state)}">
        <p><label>Access token<br><input type="password" name="token" autocomplete="off" required style="width:100%"></label></p>
        <p><button type="submit">Connect</button></p>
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
