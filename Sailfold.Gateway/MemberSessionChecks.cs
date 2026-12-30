using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>Links a signed-in phone or web request to its member's session, on the routes that need one.</summary>
internal static class MemberSessionChecks
{
    /// <summary>
    /// Adds the checks. A phone session that is missing, revoked or unlinked is refused. A web session with no linked
    /// person carries on without a <see cref="MemberSession">MemberSession</see>, so member features stay hidden.
    /// </summary>
    /// <param name="app">The application pipeline, after <c>UseGatewaySecurity</c>.</param>
    /// <param name="options">The bound Gateway options.</param>
    internal static void UseMemberSessions(this WebApplication app, GatewayOptions options)
    {
        app.Use(
            async (http, next) =>
            {
                if (
                    GatewayRateLimit.RouteName(http) is var route
                    && (route is GatewayRateLimit.McpLimit or MobileRecordingEndpoint.Limit or AttachmentEndpoint.Limit or InboundWebhookEndpoints.SetupLimit
                        || route == LocalChatEndpoint.Limit && LocalChatEndpoint.IsMobilePath(http)
                        || PhoneUpload.Noun(route) is not null)
                    && options.IsMobile(http.User)
                    && options.MobileSessionClaim is { Length: > 0 } claim
                )
                {
                    var factory = http.RequestServices.GetRequiredService<
                        IDbContextFactory<CoreDbContext>
                    >();
                    await using var db = await factory.CreateDbContextAsync(http.RequestAborted);
                    var reason = "unavailable-session";
                    var session = await MobileSession.CheckAsync(
                        db,
                        http.User,
                        claim,
                        http.Request.Headers["Sailfold-Platform"].FirstOrDefault(),
                        http.RequestAborted,
                        category => reason = category
                    );
                    if (session is null)
                    {
                        var reference = Guid.NewGuid().ToString("N");
                        Log.Warning(
                            "Native session rejected {Reference} for {Category}. Check Gateway:MobileSessionClaim, issuer mapping and the login link. Revoked or relinked sessions require a fresh login.",
                            reference,
                            reason
                        );
                        http.Response.Headers["Sailfold-Session-Reference"] = reference;
                        if (PhoneUpload.Noun(route) is { } noun)
                            await ApiProblem
                                .Result(
                                    401,
                                    noun + " upload was refused because the native session is missing, revoked or unlinked. Sign in again on the phone and retry."
                                )
                                .ExecuteAsync(http);
                        else if (GatewayRateLimit.RouteName(http) == MobileRecordingEndpoint.Limit)
                        {
                            http.Response.Headers.CacheControl = "no-store";
                            await MobileRecordingEndpoint.NativeSessionRequired().ExecuteAsync(http);
                        }
                        else if (route == AttachmentEndpoint.Limit)
                            await ApiProblem
                                .Result(
                                    401,
                                    "Attached photos and videos need a current phone session; this one is missing, revoked or unlinked. Sign in again on the phone and retry."
                                )
                                .ExecuteAsync(http);
                        else if (route == LocalChatEndpoint.Limit)
                        {
                            http.Response.Headers.CacheControl = "no-store";
                            await LocalChatEndpoint.MobileSessionRequired().ExecuteAsync(http);
                        }
                        else
                            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }
                    http.Features.Set(session);
                }
                await next();
            }
        );

        app.Use(
            async (http, next) =>
            {
                // The cookie scheme is what tells a web app session apart from a connector's token.
                if (
                    http.User.Identity?.AuthenticationType == WebSignIn.SessionScheme
                    && GatewayRateLimit.RouteName(http) is GatewayRateLimit.McpLimit or LocalChatEndpoint.Limit or InboundWebhookEndpoints.SetupLimit
                )
                {
                    var factory = http.RequestServices.GetRequiredService<
                        IDbContextFactory<CoreDbContext>
                    >();
                    await using var db = await factory.CreateDbContextAsync(http.RequestAborted);
                    if (
                        await BrowserSession.CheckAsync(db, http.User, http.RequestAborted) is { } session
                    )
                        http.Features.Set(session);
                    else
                        Log.Warning(
                            "Web session for {Subject} has no linked person, so activity and approval tools are hidden. Link the login with scripts/add-household-member.ps1 and sign in again.",
                            WebSignIn.LoginOf(http.User)
                        );
                }
                await next();
            }
        );
    }
}
