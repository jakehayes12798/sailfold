using System.Net;
using System.Security.Cryptography;
using System.Text;
using Sailfold.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>
/// Ties a one-use sign-in or import link to the web app session of the person who asked for it. A link is finished only in a browser
/// signed in as that person: the pages a member uses directly check the web session cookie, and the pages a provider returns to check a
/// short-lived cookie set for that one link, because the session cookie (SameSite=Strict) is not sent on a return from another site.
/// </summary>
internal static class RequesterSession
{
    private const string CookiePrefix = "__Host-sailfold-link-";

    private static readonly TimeSpan BindingLifetime = TimeSpan.FromMinutes(10);

    // Per process, like the pending links themselves, so a restart ends both.
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    /// <summary>What to tell someone whose browser is not signed in as the person who asked for the link.</summary>
    internal const string SignInNeeded =
        "This link can only be finished by the person who asked for it, in a browser signed in to the Sailfold web app. Sign in as that person, then press Continue again. If this server has no web sign-in, the household administrator sets Gateway:Web:ClientId and Gateway:Web:ClientSecretSecretId (docs/web-app.md). Nothing was saved.";

    /// <summary>The person signed in to the web app in the requesting browser.</summary>
    /// <param name="context">The current request. Its own page must have sent it, so another site cannot act with the session.</param>
    /// <returns>The person, or <see langword="null"/> without a current session, a linked person or a same-origin request.</returns>
    internal static async Task<Guid?> PersonAsync(HttpContext context)
    {
        var services = context.RequestServices;
        var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();
        if (await schemes.GetSchemeAsync(WebSignIn.SessionScheme) is null)
            return null;
        if (!SentByThisSite(context, services.GetRequiredService<GatewayOptions>()))
        {
            Log.Warning(
                "Sign-in link request to {Path} was not sent by this site's own page, so no session was used. Open the link again from the address in Gateway:PublicUrl.",
                context.Request.Path.Value
            );
            return null;
        }
        var result = await context.AuthenticateAsync(WebSignIn.SessionScheme);
        if (!result.Succeeded || result.Principal is null)
            return null;
        var login = WebSignIn.LoginOf(result.Principal);
        await using var core = await services
            .GetRequiredService<IDbContextFactory<CoreDbContext>>()
            .CreateDbContextAsync(context.RequestAborted);
        return await core
            .PersonAccounts.AsNoTracking()
            .Where(a => a.Login == login)
            .Select(a => (Guid?)a.PersonId)
            .SingleOrDefaultAsync(context.RequestAborted);
    }

    // The browser's own word comes first: these pages send "Referrer-Policy: no-referrer", which makes a form post's Origin "null".
    private static bool SentByThisSite(HttpContext context, GatewayOptions options)
    {
        var site = context.Request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0)
            return site is "same-origin" or "none";
        var origin = context.Request.Headers.Origin.ToString();
        return origin.Length == 0
            || string.Equals(
                origin,
                new Uri(options.PublicUrl).GetLeftPart(UriPartial.Authority),
                StringComparison.OrdinalIgnoreCase
            );
    }

    /// <summary>Marks this browser as the one that may finish a link when the provider returns to the Gateway.</summary>
    /// <param name="context">The request whose session was just checked.</param>
    /// <param name="flow">The kind of link.</param>
    /// <param name="state">The link's one-use state.</param>
    /// <param name="personId">The signed-in person.</param>
    internal static void Bind(HttpContext context, string flow, string state, Guid personId) =>
        context.Response.Cookies.Append(
            CookieName(flow, state),
            $"{personId:N}.{Sign(flow, state, personId)}",
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Path = "/",
                MaxAge = BindingLifetime,
                IsEssential = true,
            }
        );

    /// <summary>The person this browser was marked for by <see cref="Bind">Bind</see>.</summary>
    /// <param name="context">The provider's return.</param>
    /// <param name="flow">The kind of link.</param>
    /// <param name="state">The returned state.</param>
    /// <returns>The person, or <see langword="null"/> when this browser was not marked for this link.</returns>
    internal static Guid? Bound(HttpContext context, string flow, string? state)
    {
        if (
            state is null
            || context.Request.Cookies[CookieName(flow, state)]?.Split('.') is not [var id, var mac]
            || !Guid.TryParseExact(id, "N", out var personId)
        )
            return null;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(mac),
            Encoding.ASCII.GetBytes(Sign(flow, state, personId))
        )
            ? personId
            : null;
    }

    // One cookie for each link, so starting a second link of the same kind does not undo the first. Each expires on its own.
    private static string CookieName(string flow, string state) =>
        $"{CookiePrefix}{flow}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)))[..16]}";

    private static string Sign(string flow, string state, Guid personId) =>
        Convert.ToHexString(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"{flow}\n{state}\n{personId:N}")));

    /// <summary>
    /// The provider return addresses configured on another host than <c>Gateway:PublicUrl</c>. A browser sends its web session and link
    /// cookies only to the host that set them, so a link using such an address can never be finished.
    /// </summary>
    /// <param name="publicUrl">The Gateway's public address.</param>
    /// <param name="config">The settings holding the provider addresses.</param>
    /// <returns>One message for each mismatched setting, naming it and what to change.</returns>
    internal static IReadOnlyList<string> OtherHostProblems(string publicUrl, IConfiguration config)
    {
        if (!Uri.TryCreate(publicUrl, UriKind.Absolute, out var site))
            return [];
        return new[] { "Sailfold:Plaid:PublicUrl", "Sailfold:HealthSystems:RedirectUri", "Sailfold:Google:RedirectUri" }
            .Select(setting => (Setting: setting, Url: Uri.TryCreate(config[setting], UriKind.Absolute, out var url) ? url : null))
            .Where(x => x.Url is not null && !string.Equals(x.Url.Host, site.Host, StringComparison.OrdinalIgnoreCase))
            .Select(x =>
                $"{x.Setting} is on host '{x.Url!.Host}' but Gateway:PublicUrl is on '{site.Host}', so links that use it cannot be finished. Change {x.Setting} to the Gateway:PublicUrl host and restart.")
            .ToList();
    }

    /// <summary>The sentence naming whose records a link saves to.</summary>
    /// <param name="person">The person's display name.</param>
    /// <returns>Plain text, not yet HTML encoded.</returns>
    internal static string SavedTo(string person) =>
        $"These records will be saved to {person}'s Sailfold records and readable by {person} and their guardians.";

    /// <summary>A plain page.</summary>
    /// <param name="body">HTML in which any outside text is already encoded.</param>
    /// <param name="status">The status code.</param>
    /// <returns>The response.</returns>
    internal static IResult Page(string body, int status) =>
        Results.Content(MailboxPages.Page(body), "text/html; charset=utf-8", statusCode: status);

    /// <summary>The button that starts a link, shown under what the link will do.</summary>
    /// <param name="action">The route the button posts to.</param>
    /// <param name="state">The link's one-use state.</param>
    /// <returns>The form's HTML.</returns>
    internal static string ContinueForm(string action, string state) =>
        $"<form method=\"post\" action=\"{action}\"><input type=\"hidden\" name=\"state\" value=\"{WebUtility.HtmlEncode(state)}\"><p><button type=\"submit\">Continue</button></p></form>";

    /// <summary>The refusal shown when the browser is not signed in as the person who asked.</summary>
    /// <param name="action">The route the retry button posts to.</param>
    /// <param name="state">The link's one-use state.</param>
    /// <returns>The response.</returns>
    internal static IResult Refused(string action, string state) =>
        Page(
            $"<p>{WebUtility.HtmlEncode(SignInNeeded)}</p><p><a href=\"/web/signin\" target=\"_blank\" rel=\"noopener\">Sign in to the web app</a></p>{ContinueForm(action, state)}",
            StatusCodes.Status403Forbidden
        );
}
