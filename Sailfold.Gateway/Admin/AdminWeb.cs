using Sailfold.Core.Auditing;
using Serilog;

namespace Sailfold.Gateway.Admin;

/// <summary>
/// Keeps the admin explorer off the public site and in the hands of named administrators (ADR-0006). Its endpoints answer
/// only on a second loopback listener that Tailscale Funnel never maps, and need a web session on the administrator list.
/// </summary>
internal static class AdminWeb
{
    /// <summary>The rate limit policy of the explorer's endpoints.</summary>
    internal const string Limit = "web-admin";

    /// <summary>The header Tailscale adds to Funnel requests, after deleting any copy the caller sent.</summary>
    internal const string FunnelHeader = "Tailscale-Funnel-Request";

    private static readonly string[] AdminListenerFiles = ["/", "/healthz", "/favicon.svg", "/favicon.ico", "/apple-touch-icon.png", "/icon-512.png", "/web/session", "/web/signout"];

    private static readonly string[] AdminListenerFolders = ["/dashboard", "/assets", "/web/admin"];

    /// <summary>Whether this request arrived on the admin listener.</summary>
    internal static bool IsAdminListener(this HttpContext context, GatewayOptions options) =>
        options.Admin.Enabled && context.Connection.LocalPort == options.Admin.Port;

    /// <summary>
    /// Answers 404 for the explorer anywhere but the admin listener, and for everything else on the admin listener except the
    /// web app and its session. A request that came through Funnel is refused there whatever it asks for.
    /// </summary>
    internal static void UseAdminListener(this IApplicationBuilder app, GatewayOptions options) =>
        app.Use(
            async (context, next) =>
            {
                // The versioned and older addresses of a route are one rule.
                var path = ApiRoutes.Unversioned(context.Request.Path);
                if (context.IsAdminListener(options))
                {
                    if (context.Request.Headers.ContainsKey(FunnelHeader))
                    {
                        Log.Error(
                            "A Tailscale Funnel request reached the admin listener on port {Port} and was refused. Funnel must never map this port: run 'tailscale funnel status' on the host and remove that mapping.",
                            options.Admin.Port
                        );
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                        return;
                    }
                    if (!AdminListenerFiles.Any(f => path.Equals(f, StringComparison.OrdinalIgnoreCase))
                        && !AdminListenerFolders.Any(f => path.StartsWithSegments(f, StringComparison.OrdinalIgnoreCase)))
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                        return;
                    }
                }
                else if (path.StartsWithSegments("/web/admin", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                await next();
            }
        );

    /// <summary>Maps <c>/web/admin/*</c> when an administrator and the admin listener are configured.</summary>
    internal static void MapAdminExplorer(this WebApplication app, GatewayOptions options)
    {
        if (!options.Admin.Enabled)
            return;
        foreach (var prefix in ApiRoutes.Prefixes)
        {
            var routes = app.MapGroup(prefix + "/web/admin")
                .RequireAuthorization(GatewayPolicy.KnownUser)
                .RequireRateLimiting(Limit)
                // Internal only: it answers on the tailnet admin listener, never the public API (ADR-0006).
                .ExcludeFromDescription();
            routes.AddEndpointFilter(
                async (invocation, next) =>
                {
                    var context = invocation.HttpContext;
                    context.Response.Headers.CacheControl = "no-store";
                    // Defense in depth: the middleware already refused other listeners.
                    if (!context.IsAdminListener(options))
                        return Results.NotFound();
                    if (context.User.Identity?.AuthenticationType != WebSignIn.SessionScheme)
                        return Refuse("The admin explorer accepts only a web sign-in, not a token. Sign in on the website.", StatusCodes.Status401Unauthorized);
                    var login = WebSignIn.LoginOf(context.User);
                    using var scope = AuditContext.Begin(login, "web-admin", context.TraceIdentifier);
                    var explorer = context.RequestServices.GetRequiredService<AdminExplorer>();
                    try
                    {
                        if (!options.Admin.Users.Contains(login, StringComparer.Ordinal))
                        {
                            Log.Warning("Admin explorer refused: {Login} is not in Gateway:Admin:Users.", login);
                            await explorer.RecordRefusalAsync();
                            return Refuse("Your account is not a Sailfold administrator. The owner adds administrators in Gateway:Admin:Users.", StatusCodes.Status403Forbidden);
                        }
                        Log.Information("Admin explorer request {Path} by {Login}, reference {Reference}.", context.Request.Path.Value, login, context.TraceIdentifier);
                        return await next(invocation);
                    }
                    catch (AdminRequestException ex)
                    {
                        return Refuse(ex.Message, ex.Status);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log.Error(ex, "Admin explorer request {Path} failed, reference {Reference}.", context.Request.Path.Value, context.TraceIdentifier);
                        return Refuse(
                            $"The explorer could not read the database or write the access log ({ex.GetType().Name}). Nothing is shown. Search the Gateway log for reference {context.TraceIdentifier}.",
                            StatusCodes.Status500InternalServerError
                        );
                    }
                }
            );
            routes.MapGet("/tables", (AdminExplorer explorer, CancellationToken ct) => explorer.CatalogAsync(ct));
            routes.MapGet("/status", (AdminExplorer explorer, CancellationToken ct) => explorer.StatusAsync(ct));
            // Values travel in the body, never the address, so they stay out of history and proxy logs.
            if (prefix.Length == 0)
                routes.MapPost("/rows", (AdminRowsRequest request, AdminExplorer explorer, CancellationToken ct) => explorer.RowsAsync(request, ct));
            else
                routes.MapPost("/rows", (AdminRowsQuery query, HttpContext context, AdminExplorer explorer, CancellationToken ct) =>
                    explorer.PageAsync(query, WebSignIn.LoginOf(context.User), ct));
            routes.MapPost("/find", (AdminFindRequest request, AdminExplorer explorer, CancellationToken ct) => explorer.FindAsync(request.Id, ct));
        }
    }

    private static IResult Refuse(string error, int status) => ApiProblem.Result(status, error);
}

/// <summary>A request to find the tables holding a record.</summary>
/// <param name="Id">The record id.</param>
public sealed record AdminFindRequest(string? Id);
