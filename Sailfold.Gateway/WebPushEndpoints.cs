using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>The keys a browser gives with its push subscription.</summary>
/// <param name="P256dh">The browser's public key, base64url.</param>
/// <param name="Auth">The browser's authentication secret, base64url.</param>
internal sealed record WebPushKeys(string? P256dh, string? Auth);

/// <summary>A browser's push subscription, sent by the web app.</summary>
/// <param name="Endpoint">The push service address of this browser.</param>
/// <param name="Keys">The subscription's keys.</param>
/// <param name="Enable">True when the member chose to turn notifications on; false only keeps an existing one alive.</param>
internal sealed record WebPushSubscription(string? Endpoint, WebPushKeys? Keys, bool Enable);

/// <summary>The browser to stop sending to.</summary>
/// <param name="Endpoint">This browser's push service address.</param>
internal sealed record WebPushRemoval(string? Endpoint);

/// <summary>Browser push enrollment for a signed-in web session: <c>/web/push</c> and its subscriptions.</summary>
internal static class WebPushEndpoints
{
    /// <summary>Maps the enrollment routes. They accept only the web app's cookie session, with its CSRF header.</summary>
    /// <param name="app">The web application.</param>
    /// <param name="publicKey">The VAPID public key, or null when browser push is not set up.</param>
    internal static void MapWebPush(this WebApplication app, string? publicKey)
    {
        app.MapApi(HttpMethods.Get, "/web/push", (HttpContext context) =>
                context.User.Identity?.AuthenticationType != WebSignIn.SessionScheme
                    ? Results.Unauthorized()
                    : Results.Json(new WebPushStatus(publicKey is not null, publicKey))
            )
            .AllowAnonymous()
            .RequireRateLimiting(WebSignIn.SessionLimit)
            .Produces<WebPushStatus>()
            .Documented(
                "getWebPushStatus",
                "Notifications",
                "Whether browser notifications are set up",
                "Gives the key a browser subscribes with.",
                new(ApiAuth.Web, [])
            );

        app.MapApi(
                HttpMethods.Post,
                "/web/push/subscription",
                async (WebPushSubscription subscription, HttpContext context, TimeProvider time) =>
                {
                    if (context.User.Identity?.AuthenticationType != WebSignIn.SessionScheme)
                        return Results.Unauthorized();
                    if (publicKey is null)
                        return Problem(
                            503,
                            "Browser notifications are not set up on this Gateway. The owner sets Sailfold:WebPush:VapidKeySecretId (docs/notifications.md).",
                            ProblemCodes.NotConfigured
                        );
                    if (Invalid(subscription) is { } cause)
                        return Problem(400, cause);
                    var factory = context.RequestServices.GetRequiredService<
                        IDbContextFactory<CoreDbContext>
                    >();
                    await using var db = await factory.CreateDbContextAsync(context.RequestAborted);
                    if (
                        await BrowserSession.CheckAsync(db, context.User, context.RequestAborted) is
                        not { } session
                    )
                        return Problem(
                            403,
                            "This sign-in is linked to no person, so it cannot receive notifications. The household administrator runs scripts/add-household-member.ps1 for it; then sign in again."
                        );
                    return await SaveAsync(
                        db,
                        session,
                        subscription,
                        time.GetUtcNow(),
                        context.RequestAborted
                    )
                        is { } enrolled
                        ? Results.Json(new WebPushEnrollment(enrolled))
                        : Problem(
                            409,
                            "This browser's subscription belongs to another account. Turn notifications off, reload the page and turn them on again."
                        );
                }
            )
            .AllowAnonymous()
            .RequireRateLimiting(WebSignIn.SessionLimit)
            .Produces<WebPushEnrollment>()
            .Documented(
                "saveWebPushSubscription",
                "Notifications",
                "Subscribe this browser",
                "Saves or refreshes this browser's push subscription for the signed-in member. Sending it again changes nothing else.",
                new(ApiAuth.Web, [400, 409, 415, 503])
            );

        app.MapApi(
                HttpMethods.Post,
                "/web/push/remove",
                async (WebPushRemoval removal, HttpContext context) =>
                {
                    if (context.User.Identity?.AuthenticationType != WebSignIn.SessionScheme)
                        return Results.Unauthorized();
                    if (string.IsNullOrEmpty(removal.Endpoint))
                        return Problem(400, "Send this browser's endpoint.");
                    var factory = context.RequestServices.GetRequiredService<
                        IDbContextFactory<CoreDbContext>
                    >();
                    await using var db = await factory.CreateDbContextAsync(context.RequestAborted);
                    var session = await BrowserSession.CheckAsync(
                        db,
                        context.User,
                        context.RequestAborted
                    );
                    var removed = session is null
                        ? 0
                        : await db.Database.ExecuteSqlAsync(
                            $"""
                            DELETE FROM notifications.push_registration
                            WHERE provider={PushDispatcher.WebPush} AND account_id={session.AccountId}
                              AND token={removal.Endpoint}
                            """,
                            context.RequestAborted
                        );
                    return Results.Json(new WebPushRemoved(removed));
                }
            )
            .AllowAnonymous()
            .RequireRateLimiting(WebSignIn.SessionLimit)
            .Produces<WebPushRemoved>()
            .Documented(
                "removeWebPushSubscription",
                "Notifications",
                "Unsubscribe this browser",
                "Stops sending the member's notifications to this browser. Repeating it removes nothing.",
                new(ApiAuth.Web, [400, 415])
            );
    }

    /// <summary>
    /// Saves or refreshes a browser's subscription for the signed-in member. A browser has one subscription, so a second
    /// member signing in there takes it from the first, who would otherwise keep notifying a browser someone else uses.
    /// </summary>
    /// <param name="db">The core database.</param>
    /// <param name="session">The signed-in member.</param>
    /// <param name="subscription">A validated subscription.</param>
    /// <param name="now">The instant of this signed-in request.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>Whether the member is now enrolled here; null when the endpoint is another account's and could not be taken.</returns>
    internal static async Task<bool?> SaveAsync(
        CoreDbContext db,
        BrowserSession session,
        WebPushSubscription subscription,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var endpoint = subscription.Endpoint!;
        var key = subscription.Keys!.P256dh!;
        var auth = subscription.Keys.Auth!;
        var signedIn = now.ToUniversalTime();
        // Matching keys show the caller holds this browser's subscription, not just its address.
        await db.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM notifications.push_registration
            WHERE provider={PushDispatcher.WebPush} AND token={endpoint} AND p256dh={key} AND auth={auth}
              AND account_id<>{session.AccountId}
            """,
            ct
        );
        if (!subscription.Enable)
            return await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE notifications.push_registration SET web_session_id={session.Id},signed_in_at={signedIn}
                WHERE provider={PushDispatcher.WebPush} AND token={endpoint} AND p256dh={key} AND auth={auth}
                  AND account_id={session.AccountId} AND person_id={session.PersonId}
                """,
                ct
            ) > 0;
        var saved = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO notifications.push_registration
                (id,person_id,account_id,provider,token,permission_granted,updated_at,p256dh,auth,web_session_id,signed_in_at)
            SELECT {Guid.NewGuid()},a.person_id,a.id,{PushDispatcher.WebPush},{endpoint},true,now(),{key},{auth},{session.Id},{signedIn}
            FROM core.person_account a WHERE a.id={session.AccountId} AND a.person_id={session.PersonId}
            ON CONFLICT (token) WHERE provider='webpush' DO UPDATE SET p256dh=EXCLUDED.p256dh,auth=EXCLUDED.auth,
                person_id=EXCLUDED.person_id,web_session_id=EXCLUDED.web_session_id,signed_in_at=EXCLUDED.signed_in_at,updated_at=now()
            WHERE push_registration.account_id=EXCLUDED.account_id
            """,
            ct
        );
        return saved > 0 ? true : null;
    }

    /// <summary>Stops the browsers enrolled under the web session that is signing out.</summary>
    /// <param name="context">The sign-out request.</param>
    internal static async Task ForgetSessionAsync(HttpContext context)
    {
        if (
            !Guid.TryParse(context.User.FindFirstValue(BrowserSession.IdClaim), out var session)
            || context.RequestServices.GetService<IDbContextFactory<CoreDbContext>>()
                is not { } factory
        )
            return;
        try
        {
            await using var db = await factory.CreateDbContextAsync(context.RequestAborted);
            await db.Database.ExecuteSqlAsync(
                $"""
                DELETE FROM notifications.push_registration
                WHERE provider={PushDispatcher.WebPush} AND web_session_id={session}
                """,
                context.RequestAborted
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sign-out must still end the session. The web app also unsubscribes the browser, which stops delivery.
            Log.Error(
                ex,
                "Sign-out could not remove this browser's push subscription from notifications.push_registration. Check the database connection and the Gateway role's grants; if the browser did not unsubscribe itself, that browser keeps receiving until 30 days pass without a sign-in there."
            );
        }
    }

    private static string? Invalid(WebPushSubscription subscription)
    {
        if (WebPushProvider.Endpoint(subscription.Endpoint) is null)
            return "The subscription endpoint is not an https address of a supported browser push service (Chrome, Edge, Firefox or Safari). Use one of those browsers.";
        try
        {
            WebPushEncryption.PublicKey(Base64Url.DecodeFromChars(subscription.Keys?.P256dh));
            if (Base64Url.DecodeFromChars(subscription.Keys!.Auth).Length != 16)
                return "The subscription's auth secret is not 16 bytes. Turn notifications off and on again in this browser.";
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return "The subscription's keys are not valid base64url P-256 Web Push keys. Turn notifications off and on again in this browser.";
        }
        return null;
    }

    private static IResult Problem(int status, string detail, string? code = null) =>
        ApiProblem.Result(status, detail, code);
}
