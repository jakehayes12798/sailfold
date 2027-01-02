using Sailfold.Gateway.Admin;
using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>Marks a response as a page of the web app, which takes the stricter Content-Security-Policy.</summary>
internal sealed class WebAppPageMetadata;

/// <summary>The order of the Gateway's security middleware, its response headers and the web app's static files.</summary>
internal static class WebHosting
{
    /// <summary>The request item holding the Content-Security-Policy nonce of the Gateway's own pages.</summary>
    internal const string CspNonceKey = "Sailfold.CspNonce";

    /// <summary>The policy of the web app's pages: only its own files, no inline script or style.</summary>
    internal const string AppPolicy =
        "default-src 'none'; base-uri 'none'; object-src 'none'; form-action 'self'; frame-ancestors 'none'; "
        + "script-src 'self'; style-src 'self'; font-src 'self'; img-src 'self' data:; connect-src 'self'; media-src 'self'; manifest-src 'self'";

    /// <summary>
    /// The middleware every request passes before reaching an endpoint: trusted proxy headers, response headers, the sign-in rate limit,
    /// authentication, CSRF protection, the remaining rate limits and authorization.
    /// </summary>
    /// <param name="app">The web application.</param>
    /// <param name="options">The bound Gateway options.</param>
    internal static void UseGatewaySecurity(this WebApplication app, GatewayOptions options)
    {
        app.UseForwardedHeaders();
        app.UseGatewayResponseHeaders(options);
        app.UseAdminListener(options);
        // Authentication answers the sign-in callback itself, so its limit has to run first. The two branches are exclusive, so a
        // callback that passes through authentication is still counted once.
        static bool IsSignInCallback(HttpContext context) =>
            GatewayRateLimit.RouteName(context) == WebSignIn.SignInLimit
            && context.Request.Path.Equals(
                WebSignIn.CallbackPath,
                StringComparison.OrdinalIgnoreCase
            );
        app.UseWhen(IsSignInCallback, branch => branch.UseRateLimiter());
        app.UseAuthentication();
        app.UseWebCsrfProtection(options);
        app.UseWhen(context => !IsSignInCallback(context), branch => branch.UseRateLimiter());
        app.UseAuthorization();
    }

    /// <summary>Adds HSTS for HTTPS deployments, browser protections for pages, and a cache policy for MCP responses.</summary>
    private static void UseGatewayResponseHeaders(
        this IApplicationBuilder app,
        GatewayOptions options
    )
    {
        var https = options.PublicUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        app.Use(
            async (context, next) =>
            {
                var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
                context.Items[CspNonceKey] = nonce;
                context.Response.OnStarting(() =>
                {
                    var headers = context.Response.Headers;
                    if (https)
                        headers["Strict-Transport-Security"] = "max-age=31536000";
                    if (GatewayRateLimit.RouteName(context) == GatewayRateLimit.McpLimit)
                        headers.CacheControl = "no-store";
                    if (
                        context.Response.ContentType?.StartsWith(
                            "text/html",
                            StringComparison.OrdinalIgnoreCase
                        ) == true
                    )
                    {
                        headers["Content-Security-Policy"] =
                            context.GetEndpoint()?.Metadata.GetMetadata<WebAppPageMetadata>()
                                is not null
                                ? AppPolicy
                                : "default-src 'none'; base-uri 'none'; object-src 'none'; form-action 'self'; frame-ancestors 'none'; "
                                    + $"script-src 'self' https://cdn.plaid.com 'nonce-{nonce}'; "
                                    + "style-src 'self' 'unsafe-inline'; img-src 'self' data:; media-src 'self'; "
                                    + "connect-src 'self' https://production.plaid.com https://sandbox.plaid.com; "
                                    + "frame-src https://cdn.plaid.com";
                        headers["X-Content-Type-Options"] = "nosniff";
                        headers["X-Frame-Options"] = "DENY";
                        headers["Referrer-Policy"] = "no-referrer";
                    }
                    return Task.CompletedTask;
                });
                await next();
            }
        );
    }

    /// <summary>
    /// Serves the built web app: its hashed files under <c>/assets</c> and its page on <c>/</c>, <c>/dashboard</c> and below. There is no
    /// catch-all fallback, so no other route can be answered by the app. Without a build, <c>/</c> keeps the brand landing page.
    /// </summary>
    /// <param name="app">The web application.</param>
    /// <param name="options">The bound Gateway options.</param>
    internal static void MapWebApp(this WebApplication app, GatewayOptions options)
    {
        var root = Path.GetFullPath(
            string.IsNullOrWhiteSpace(options.Web.StaticRoot)
                ? Path.Combine(AppContext.BaseDirectory, "webapp")
                : options.Web.StaticRoot
        );
        var index = Path.Combine(root, "index.html");
        if (!File.Exists(index))
        {
            Log.Warning(
                "The web app is not built into this Gateway ({Index} is missing), so / shows the landing page. Run 'npm ci' and 'npm run build' in web/, then publish the Gateway again.",
                index
            );
            app.MapGet(
                    "/",
                    () => Results.Content(BrandAssets.LandingPage, "text/html; charset=utf-8")
                )
                .AllowAnonymous();
            return;
        }

        var assets = Path.Combine(root, "assets");
        if (Directory.Exists(assets))
            app.UseStaticFiles(
                new StaticFileOptions
                {
                    FileProvider = new PhysicalFileProvider(assets),
                    RequestPath = "/assets",
                    OnPrepareResponse = file =>
                    {
                        // The file names carry a hash of their content, and they hold code only, never household data.
                        file.Context.Response.Headers.CacheControl =
                            "public, max-age=31536000, immutable";
                        file.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                    },
                }
            );
        // The push service worker and the Home Screen manifest must sit at the root; a service worker controls only below itself.
        foreach (
            var (file, type) in new[]
            {
                ("sw.js", "text/javascript; charset=utf-8"),
                ("manifest.webmanifest", "application/manifest+json"),
            }
        )
        {
            var path = Path.Combine(root, file);
            if (File.Exists(path))
                app.MapGet("/" + file, (HttpContext context) =>
                    {
                        // Revalidated, so a browser takes a new service worker after a republish.
                        context.Response.Headers.CacheControl = "no-cache";
                        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                        return Results.File(path, type);
                    })
                    .AllowAnonymous();
        }
        foreach (var route in new[] { "/", "/dashboard", "/dashboard/{**path}" })
            app.MapGet(route, (HttpContext context) =>
                {
                    // Not stored, so the back button cannot restore a signed-in page after sign-out.
                    context.Response.Headers.CacheControl = "no-store";
                    return Results.File(index, "text/html; charset=utf-8");
                })
                .AllowAnonymous()
                .WithMetadata(new WebAppPageMetadata());
    }
}
