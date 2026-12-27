using Sailfold.Gateway.Admin;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Sailfold.Core.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>Marks an endpoint a signed-in browser may call without the CSRF header, because it changes nothing a member owns.</summary>
internal sealed class CsrfExemptMetadata;

/// <summary>
/// Sign-in for the web app (ADR-0005). The Gateway runs the Auth0 authorization code flow with PKCE, keeps the session itself and gives the
/// browser only a cookie. No Auth0 token is stored or sent to the browser.
/// </summary>
internal static class WebSignIn
{
    /// <summary>The authentication scheme of a signed-in browser session.</summary>
    internal const string SessionScheme = "GuardianEye.Web";

    private const string OidcScheme = "GuardianEye.WebOidc";
    private const string SelectorScheme = "GuardianEye.Selector";

    internal const string CookieName = "__Host-ge-session";
    internal const string CsrfHeader = "GuardianEye-CSRF";
    private const string CsrfClaim = "ge:csrf";

    internal const string CallbackPath = "/web/signin-callback";

    /// <summary>Rate limit policy for starting and finishing a sign-in.</summary>
    internal const string SignInLimit = "web-signin";

    /// <summary>Rate limit policy for reading and ending a session.</summary>
    internal const string SessionLimit = "web-session";

    /// <summary>
    /// Auth0's Google connection. Web sign-in is Google only; the owner confirms 2-step verification or a passkey on each member's Google
    /// account, which Auth0 cannot report to the Gateway.
    /// </summary>
    private const string GoogleConnection = "google-oauth2";

    /// <summary>
    /// Hides any session cookie from the sign-in callback. Without this the cookie handler keeps the existing session key and puts the
    /// new member's ticket under it, so whoever planted that cookie would gain the session.
    /// </summary>
    private sealed class FreshSignInCookieManager : ICookieManager
    {
        private readonly ChunkingCookieManager cookies = new();

        public string? GetRequestCookie(HttpContext context, string key) =>
            context.Request.Path.Equals(CallbackPath, StringComparison.OrdinalIgnoreCase)
                ? null
                : cookies.GetRequestCookie(context, key);

        public void AppendResponseCookie(
            HttpContext context,
            string key,
            string? value,
            CookieOptions options
        ) => cookies.AppendResponseCookie(context, key, value, options);

        public void DeleteCookie(HttpContext context, string key, CookieOptions options) =>
            cookies.DeleteCookie(context, key, options);
    }

    /// <summary>Whether this host registered web sign-in.</summary>
    private sealed record Registration(bool Enabled);

    /// <summary>Reads the web client's secret, so a missing setting turns web sign-in off instead of stopping the Gateway.</summary>
    /// <param name="configuration">The Gateway's configuration.</param>
    /// <param name="options">The bound Gateway options.</param>
    /// <param name="readSecret">Reads a Secrets Manager secret by id; null reads from Secrets Manager.</param>
    /// <returns>The secret, or null when web sign-in is not set up.</returns>
    /// <exception cref="InvalidOperationException">Web sign-in is partly set up; the message names the missing setting.</exception>
    internal static string? LoadClientSecret(
        IConfiguration configuration,
        GatewayOptions options,
        Func<string, string?>? readSecret = null
    )
    {
        var web = options.Web;
        if (string.IsNullOrWhiteSpace(web.ClientId))
            return null;
        if (string.IsNullOrWhiteSpace(options.Authority))
            throw new InvalidOperationException(
                "Gateway:Web:ClientId is set but Gateway:Authority is not. Set the Auth0 issuer URL and restart."
            );
        // Validate() refuses a plain ClientSecret outside Development.
        if (!string.IsNullOrWhiteSpace(web.ClientSecret))
            return web.ClientSecret;
        var id = web.ClientSecretSecretId?.Trim();
        if (string.IsNullOrEmpty(id))
            throw new InvalidOperationException(
                "Gateway:Web:ClientId is set but Gateway:Web:ClientSecretSecretId is not. Store the Auth0 application's client secret in the gateway's Secrets Manager project, set the setting to its id and restart."
            );
        string? secret;
        try
        {
            secret = (readSecret ?? ReadFromVault)(id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The provider's message can carry secret material, so only the failure type is repeated.
            throw new InvalidOperationException(
                $"Reading the secret named by Gateway:Web:ClientSecretSecretId failed ({ex.GetType().Name}). Check the gateway's Secrets Manager token and that the secret is in its project, then restart."
            );
        }
        return string.IsNullOrWhiteSpace(secret)
            ? throw new InvalidOperationException(
                "The secret named by Gateway:Web:ClientSecretSecretId is empty or unreadable. Check the id and the gateway's Secrets Manager token, then restart."
            )
            : secret;

        string? ReadFromVault(string secretId)
        {
            BwsAccessToken.Apply(configuration);
            const string key = "Gateway:Web:ResolvedClientSecret";
            return new ConfigurationBuilder()
                .AddSecretsManager([new SecretMapping(secretId, key)])
                .Build()[key];
        }
    }

    /// <summary>Registers the session store and, when a client secret is available, the sign-in schemes. Call after the bearer schemes.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="options">The bound Gateway options.</param>
    /// <param name="clientSecret">The web client's secret, or null when web sign-in is not set up.</param>
    /// <param name="configureProvider">Overrides the identity provider connection, for tests.</param>
    internal static void AddWebSignIn(
        this IServiceCollection services,
        GatewayOptions options,
        string? clientSecret,
        Action<OpenIdConnectOptions>? configureProvider = null
    )
    {
        services.AddSingleton(new Registration(clientSecret is not null));
        services.AddSingleton<WebSessionStore>();
        if (clientSecret is null)
            return;

        services
            .AddOptions<CookieAuthenticationOptions>(SessionScheme)
            .Configure<WebSessionStore>((o, store) => o.SessionStore = store);
        services
            .AddAuthentication()
            .AddCookie(SessionScheme, o =>
            {
                o.Cookie.Name = CookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.Path = "/";
                o.CookieManager = new FreshSignInCookieManager();
                // The store enforces the idle and absolute limits; this only bounds the ticket itself.
                o.ExpireTimeSpan = TimeSpan.FromHours(options.Web.AbsoluteHours);
                o.SlidingExpiration = false;
                o.Events.OnRedirectToLogin = context =>
                    Status(context.Response, StatusCodes.Status401Unauthorized);
                o.Events.OnRedirectToAccessDenied = context =>
                    Status(context.Response, StatusCodes.Status403Forbidden);
            })
            .AddOpenIdConnect(OidcScheme, o =>
            {
                o.Authority = options.Authority;
                o.ClientId = options.Web.ClientId;
                o.ClientSecret = clientSecret;
                o.SignInScheme = SessionScheme;
                o.CallbackPath = CallbackPath;
                o.ResponseType = OpenIdConnectResponseType.Code;
                // A query response keeps the correlation cookie SameSite=Lax; form_post would need SameSite=None.
                o.ResponseMode = OpenIdConnectResponseMode.Query;
                o.UsePkce = true;
                o.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                o.MapInboundClaims = false;
                o.SaveTokens = false;
                o.GetClaimsFromUserInfoEndpoint = false;
                // The default actions delete iss and azp from the session, which identify the member and the app.
                o.ClaimActions.Clear();
                o.Scope.Clear();
                o.Scope.Add("openid");
                o.Scope.Add(GatewayPolicy.ReadScope);
                o.Scope.Add(GatewayPolicy.WriteScope);
                foreach (var cookie in new[] { o.CorrelationCookie, o.NonceCookie })
                {
                    cookie.SameSite = SameSiteMode.Lax;
                    cookie.SecurePolicy = CookieSecurePolicy.Always;
                }
                o.Events.OnRedirectToIdentityProvider = context =>
                {
                    // Never built from the request's Host, which a caller chooses.
                    context.ProtocolMessage.RedirectUri =
                        options.PublicUrl.TrimEnd('/') + CallbackPath;
                    context.ProtocolMessage.SetParameter("audience", options.Audience);
                    context.ProtocolMessage.SetParameter("connection", GoogleConnection);
                    return Task.CompletedTask;
                };
                o.Events.OnTokenValidated = context => CompleteAsync(context, options);
                o.Events.OnRemoteFailure = context =>
                {
                    Log.Warning(
                        "Web sign-in failed: {Cause}. Check the Auth0 application's callback URL, client secret and API audience.",
                        context.Failure?.Message ?? "no cause reported"
                    );
                    context.Response.Redirect("/?signin=failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
                configureProvider?.Invoke(o);
            })
            .AddPolicyScheme(SelectorScheme, null, o =>
                // The cookie is honored only for the MCP endpoint, the web app's own routes and the attached photo and webhook setup
                // routes the web app shares with the phone. An Authorization header always wins, so connectors and phones behave as before.
                o.ForwardDefaultSelector = context =>
                    !context.Request.Headers.ContainsKey("Authorization")
                    && context.Request.Cookies.ContainsKey(CookieName)
                    && (
                        context.Request.Path.StartsWithSegments("/mcp")
                        || ApiRoutes.Unversioned(context.Request.Path).StartsWithSegments("/web")
                        || ApiRoutes.Unversioned(context.Request.Path).StartsWithSegments("/attachments")
                        || ApiRoutes.Unversioned(context.Request.Path).StartsWithSegments("/webhooks")
                    )
                        ? SessionScheme
                        : JwtBearerDefaults.AuthenticationScheme
            );
        services.Configure<AuthenticationOptions>(o =>
            o.DefaultAuthenticateScheme = SelectorScheme
        );
    }

    /// <summary>Turns a validated Auth0 response into a session, or refuses it and says why in the log.</summary>
    private static async Task CompleteAsync(
        Microsoft.AspNetCore.Authentication.OpenIdConnect.TokenValidatedContext context,
        GatewayOptions options
    )
    {
        var id = context.Principal!;
        var provider = await context.Options.ConfigurationManager!.GetConfigurationAsync(
            context.HttpContext.RequestAborted
        );
        var access = await new JsonWebTokenHandler().ValidateTokenAsync(
            context.TokenEndpointResponse?.AccessToken ?? "",
            new TokenValidationParameters
            {
                ValidIssuer = provider.Issuer,
                ValidAudience = options.Audience,
                IssuerSigningKeys = provider.SigningKeys,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
            }
        );
        if (!access.IsValid)
        {
            Refuse(
                "failed",
                $"Auth0 returned no valid access token for the Gateway's API ({access.Exception?.GetType().Name}). Check that Gateway:Audience is the Auth0 API identifier."
            );
            return;
        }

        var issuer = access.Issuer;
        var subject = access.ClaimsIdentity.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject) || subject != id.FindFirst("sub")?.Value)
        {
            Refuse("failed", "The access token and ID token name different subjects.");
            return;
        }
        var login = $"{issuer}|{subject}";
        // The connection parameter is only a request, so the account that came back is checked.
        if (!subject.StartsWith(GoogleConnection + "|", StringComparison.Ordinal))
        {
            Refuse(
                "google",
                $"The account {login} did not sign in with Google. Enable only the Google connection for the web application in Auth0."
            );
            return;
        }
        if (!options.Users.Any(u => string.Equals(u.Subject, login, StringComparison.Ordinal)))
        {
            Refuse(
                "refused",
                $"The account {login} is not in Gateway:Users. Add it with scripts/add-household-member.ps1 if it belongs to a member."
            );
            return;
        }
        var scopes = access.ClaimsIdentity.FindFirst("scope")?.Value ?? "";
        if (!scopes.Split(' ').Contains(GatewayPolicy.ReadScope))
        {
            Refuse(
                "refused",
                $"The access token for {login} lacks {GatewayPolicy.ReadScope}. Grant the scope to the web application in Auth0."
            );
            return;
        }

        context.Principal = new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim("iss", issuer),
                    new Claim("sub", subject),
                    new Claim("scope", scopes),
                    new Claim("azp", options.Web.ClientId!),
                    new Claim(CsrfClaim, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))),
                    // Approvals are bound to this sign-in, so another session cannot confirm them.
                    new Claim(BrowserSession.IdClaim, Guid.NewGuid().ToString()),
                ],
                SessionScheme,
                "sub",
                "role"
            )
        );
        Log.Information("AUDIT web sign-in by {Subject}", login);

        void Refuse(string outcome, string cause)
        {
            Log.Warning("Web sign-in refused. {Cause}", cause);
            context.Response.Redirect("/?signin=" + outcome);
            context.HandleResponse();
        }
    }

    /// <summary>
    /// Refuses a request authenticated by the browser cookie unless it comes from the web app: the same origin and the session's CSRF
    /// token in the <c>GuardianEye-CSRF</c> header. Bearer requests pass untouched.
    /// </summary>
    /// <param name="app">The application pipeline, after authentication.</param>
    /// <param name="options">The bound Gateway options.</param>
    internal static void UseWebCsrfProtection(this IApplicationBuilder app, GatewayOptions options)
    {
        var publicOrigin = new Uri(options.PublicUrl).GetLeftPart(UriPartial.Authority);
        var adminOrigin = options.Admin.Enabled
            ? new Uri(options.Admin.PublicUrl!).GetLeftPart(UriPartial.Authority)
            : publicOrigin;
        app.Use(
            async (context, next) =>
            {
                if (context.User.Identity?.AuthenticationType != SessionScheme)
                {
                    await next();
                    return;
                }
                context.Response.Headers.CacheControl = "no-store";
                if (context.GetEndpoint()?.Metadata.GetMetadata<CsrfExemptMetadata>() is null)
                {
                    // Each listener is served on its own origin.
                    var origin = context.IsAdminListener(options) ? adminOrigin : publicOrigin;
                    var sentOrigin = context.Request.Headers.Origin.ToString();
                    var site = context.Request.Headers["Sec-Fetch-Site"].ToString();
                    // A browser element cannot add a header, so such a read is accepted on the browser's own word that this
                    // site asked for it. The SameSite=Strict cookie already keeps other sites' requests signed out.
                    var sameOriginRead =
                        context.GetEndpoint()?.Metadata.GetMetadata<SameOriginReadMetadata>()
                            is not null
                        && (HttpMethods.IsGet(context.Request.Method)
                            || HttpMethods.IsHead(context.Request.Method))
                        && site == "same-origin";
                    var cause =
                        sentOrigin.Length > 0
                        && !string.Equals(sentOrigin, origin, StringComparison.OrdinalIgnoreCase)
                            ? "The request's Origin is not this site's address (Gateway:PublicUrl, or Gateway:Admin:PublicUrl on the admin listener)."
                        : site is not ("" or "same-origin" or "none")
                            ? "The browser reports a cross-site request."
                        : !sameOriginRead && !CryptographicOperations.FixedTimeEquals(
                            Encoding.UTF8.GetBytes(
                                context.Request.Headers[CsrfHeader].ToString()
                            ),
                            Encoding.UTF8.GetBytes(
                                context.User.FindFirstValue(CsrfClaim) ?? Guid.NewGuid().ToString()
                            )
                        )
                            ? $"The {CsrfHeader} header is missing or does not match this session."
                        : null;
                    if (cause is not null)
                    {
                        Log.Warning(
                            "Web request to {Path} refused. {Cause}",
                            context.Request.Path.Value,
                            cause
                        );
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        var detail = cause + " Reload the page and try again.";
                        // The MCP endpoint keeps its own error reply.
                        if (ApiProblem.IsJsonApi(context.Request.Path))
                            await ApiProblem.WriteAsync(
                                context,
                                StatusCodes.Status403Forbidden,
                                detail,
                                ProblemCodes.CsrfRejected
                            );
                        else
                            await context.Response.WriteAsJsonAsync(new { error = detail });
                        return;
                    }
                }
                await next();
            }
        );
    }

    /// <summary>Maps <c>/web/signin</c>, the callback, <c>/web/session</c> and <c>/web/signout</c>.</summary>
    /// <param name="app">The web application.</param>
    /// <param name="options">The bound Gateway options.</param>
    internal static void MapWebSignIn(this WebApplication app, GatewayOptions options)
    {
        var enabled = app.Services.GetRequiredService<Registration>().Enabled;
        var exempt = new CsrfExemptMetadata();

        app.MapGet("/web/signin", (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return enabled
                    ? Results.Challenge(
                        new AuthenticationProperties
                        {
                            RedirectUri = ReturnPath(context.Request.Query["returnUrl"]),
                        },
                        [OidcScheme]
                    )
                    : NotSetUp();
            })
            .AllowAnonymous()
            .WithMetadata(exempt)
            .RequireRateLimiting(SignInLimit);

        // The OpenID Connect handler answers the callback before routing runs this. It exists so the callback carries the rate limit.
        app.MapGet(CallbackPath, () => enabled ? Results.BadRequest() : NotSetUp())
            .AllowAnonymous()
            .WithMetadata(exempt)
            .RequireRateLimiting(SignInLimit);

        app.MapApi(HttpMethods.Get, "/web/session", async (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                if (!enabled)
                    return Results.Json(new { configured = false, signedIn = false });
                var onAdmin = context.IsAdminListener(options);
                var result = await context.AuthenticateAsync(SessionScheme);
                var user = result.Principal;
                var access = GatewayPolicy.AccessOf(user);
                if (!result.Succeeded || user is null || access is null)
                    // Sign-in happens on the public site only; its cookie is then sent to the admin port of the same host.
                    return onAdmin
                        ? Results.Json(new { configured = true, signedIn = false, signInAt = options.PublicUrl })
                        : Results.Json(new { configured = true, signedIn = false });
                var login = LoginOf(user);
                return Results.Json(
                    new
                    {
                        configured = true,
                        signedIn = true,
                        access,
                        name = options.Users.First(u => u.Subject == login).Name,
                        member = MemberKey(login),
                        csrfToken = user.FindFirstValue(CsrfClaim),
                        adminSite = onAdmin,
                        admin = options.Admin.Enabled && options.Admin.Users.Contains(login, StringComparer.Ordinal)
                            ? new { here = onAdmin, url = options.Admin.PublicUrl!.TrimEnd('/') + "/dashboard/admin" }
                            : null,
                    }
                );
            })
            .AllowAnonymous()
            .WithMetadata(exempt)
            .RequireRateLimiting(SessionLimit)
            .Produces<WebSessionState>()
            .Documented(
                "getWebSession",
                "Web sign-in",
                "Whether this browser is signed in",
                "Gives the member's sign-in state and the CSRF token for changes. It answers 200 when signed out, so it needs no sign-in.",
                new(ApiAuth.Anonymous, [])
            );

        app.MapApi(HttpMethods.Post, "/web/signout", async (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                if (!enabled)
                    return ApiProblem.Result(503, NotSetUpDetail, ProblemCodes.NotConfigured);
                if (context.User.Identity?.AuthenticationType != SessionScheme)
                    return Results.Unauthorized();
                await WebPushEndpoints.ForgetSessionAsync(context);
                await context.SignOutAsync(SessionScheme);
                return Results.Json(new SignOutResult(await SignOutAddressAsync(context, options)));
            })
            .AllowAnonymous()
            .RequireRateLimiting(SessionLimit)
            .Produces<SignOutResult>()
            .Documented(
                "signOutWeb",
                "Web sign-in",
                "Sign this browser out",
                "Ends the web session, stops this browser's notifications and gives the address that ends the identity provider's session.",
                new(ApiAuth.Web, [503])
            );
    }

    /// <summary>
    /// An opaque, stable id for a member. The web app keys browser preferences on it, so it holds no login or name.
    /// </summary>
    /// <param name="login">The member's login, from <see cref="LoginOf">LoginOf</see>.</param>
    /// <returns>The first 32 hexadecimal characters of the login's SHA-256 hash.</returns>
    internal static string MemberKey(string login) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(login)))[..32];

    /// <summary>The issuer-qualified login of a principal, as Gateway:Users lists it.</summary>
    internal static string LoginOf(ClaimsPrincipal user) =>
        $"{user.FindFirstValue("iss")}|{user.FindFirstValue("sub")}";

    private const string NotSetUpDetail =
        "Web sign-in is not set up on this Gateway. The owner sets Gateway:Web:ClientId and Gateway:Web:ClientSecretSecretId (docs/web-app.md).";

    // The sign-in and callback routes are browser navigations, not the JSON API.
    private static IResult NotSetUp() =>
        Results.Json(
            new { error = NotSetUpDetail },
            statusCode: StatusCodes.Status503ServiceUnavailable
        );

    /// <summary>The address that also ends the Auth0 session, so the next sign-in asks for credentials again.</summary>
    private static async Task<string> SignOutAddressAsync(
        HttpContext context,
        GatewayOptions options
    )
    {
        var oidc = context
            .RequestServices.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OidcScheme);
        var home = Uri.EscapeDataString(options.PublicUrl.TrimEnd('/') + "/");
        var client = Uri.EscapeDataString(options.Web.ClientId!);
        string? endSession = null;
        try
        {
            endSession = (
                await oidc.ConfigurationManager!.GetConfigurationAsync(context.RequestAborted)
            ).EndSessionEndpoint;
        }
        catch (InvalidOperationException ex)
        {
            // The local session is already gone; fall back to Auth0's fixed logout route.
            Log.Warning(
                "Could not read the identity provider's metadata during sign-out ({Cause}). Using the Auth0 logout route.",
                ex.GetType().Name
            );
        }
        return string.IsNullOrWhiteSpace(endSession)
            ? $"{options.Authority!.TrimEnd('/')}/v2/logout?client_id={client}&returnTo={home}"
            : $"{endSession}?client_id={client}&post_logout_redirect_uri={home}";
    }

    /// <summary>Where to go after signing in: only a page of the web app, so the value cannot send anyone elsewhere.</summary>
    /// <param name="requested">The requested path.</param>
    /// <returns>The requested path when it is a web app page; otherwise <c>/dashboard</c>.</returns>
    internal static string ReturnPath(string? requested) =>
        requested is not null
        && (
            requested == "/dashboard"
            || requested.StartsWith("/dashboard/", StringComparison.Ordinal)
        )
        && !requested.Contains("//", StringComparison.Ordinal)
        && !requested.Contains("..", StringComparison.Ordinal)
        && !requested.Any(c => c == '\\' || c == '%' || char.IsControl(c))
            ? requested
            : "/dashboard";

    private static Task Status(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}
