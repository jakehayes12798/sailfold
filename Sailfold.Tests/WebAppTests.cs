using Sailfold.Gateway.Admin;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Sailfold.Tests;

/// <summary>The web app's routes, sign-in, sessions and browser protections, against a synthetic identity provider.</summary>
public sealed class WebAppTests
{
    private const string Public = "https://guardianeye.example.ts.net";

    /// <summary>The app's pages are served on its routes only; service routes keep their own answers.</summary>
    [Fact]
    public async Task App_is_served_on_its_routes_and_swallows_no_other_route()
    {
        await using var host = await Host.StartAsync();
        foreach (var path in new[] { "/", "/dashboard", "/dashboard/lenses/pets" })
        {
            var page = await host.Send(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("synthetic-app", await page.Content.ReadAsStringAsync());
            Assert.Equal("no-store", page.Headers.CacheControl!.ToString());
            Assert.Equal(WebHosting.AppPolicy, Header(page, "Content-Security-Policy"));
            // The app brings its own fonts, which "default-src none" would otherwise block.
            Assert.Contains("font-src 'self';", WebHosting.AppPolicy);
            Assert.Equal("max-age=31536000", Header(page, "Strict-Transport-Security"));
            Assert.Equal("DENY", Header(page, "X-Frame-Options"));
            Assert.Equal("nosniff", Header(page, "X-Content-Type-Options"));
            Assert.Equal("no-referrer", Header(page, "Referrer-Policy"));
        }

        // The service worker and manifest sit at the root, revalidated, and the policy lets the page load the manifest.
        foreach (var (path, type) in new[] { ("/sw.js", "text/javascript"), ("/manifest.webmanifest", "application/manifest+json") })
        {
            var file = await host.Send(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.OK, file.StatusCode);
            Assert.Equal(type, file.Content.Headers.ContentType!.MediaType);
            Assert.Equal("no-cache", file.Headers.CacheControl!.ToString());
        }
        Assert.Contains("manifest-src 'self'", WebHosting.AppPolicy);
        // Enrollment needs the web session; a token or nothing is refused.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/web/push")).StatusCode);

        var health = await host.Send(HttpMethod.Get, "/healthz");
        Assert.Equal("""{"status":"ok"}""", await health.Content.ReadAsStringAsync());
        Assert.Equal("max-age=31536000", Header(health, "Strict-Transport-Security"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/mcp")).StatusCode);
        foreach (var path in new[] { "/mcp/x", "/assets/missing.js", "/health/x", "/web/x", "/other", "/index.html" })
            Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, path)).StatusCode);

        var asset = await host.Send(HttpMethod.Get, "/assets/app-abc123.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Contains("immutable", asset.Headers.CacheControl!.ToString());
        Assert.Equal("nosniff", Header(asset, "X-Content-Type-Options"));
    }

    /// <summary>Without a build, the root keeps the brand landing page.</summary>
    [Fact]
    public async Task Without_a_build_the_landing_page_stays()
    {
        await using var host = await Host.StartAsync(built: false);
        var page = await host.Send(HttpMethod.Get, "/");
        Assert.Contains("Sailfold", await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, "/dashboard")).StatusCode);
    }

    /// <summary>Sign-in uses PKCE and Google, gives only a locked-down cookie, and the session needs its CSRF token.</summary>
    [Fact]
    public async Task Sign_in_creates_a_session_protected_by_cookie_and_csrf()
    {
        await using var host = await Host.StartAsync();
        var start = await host.Send(HttpMethod.Get, "/web/signin?returnUrl=/dashboard/pets");
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(Public + "/web/signin-callback", query["redirect_uri"]);
        Assert.Equal("guardianeye-mcp", query["audience"]);
        Assert.Equal("google-oauth2", query["connection"]);
        Assert.Equal("openid guardianeye:read guardianeye:write", query["scope"]);

        var finished = await host.Finish(start, "google-oauth2|alex");
        Assert.Equal("/dashboard/pets", finished.Headers.Location!.ToString());
        var cookie = finished.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(WebSignIn.CookieName + "=", StringComparison.Ordinal));
        foreach (var attribute in new[] { "secure", "httponly", "samesite=strict", "path=/" })
            Assert.Contains(attribute, cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        // The cookie is a key into the Gateway's store, not a token.
        Assert.DoesNotContain(host.Provider.LastAccessToken!, cookie);

        var session = await host.Session();
        Assert.True(session.GetProperty("signedIn").GetBoolean());
        Assert.Equal("write", session.GetProperty("access").GetString());
        var csrf = session.GetProperty("csrfToken").GetString()!;
        // The browser keys preferences on an opaque id that carries neither the login nor the name.
        var member = session.GetProperty("member").GetString()!;
        Assert.Equal(WebSignIn.MemberKey("https://idp.test/|google-oauth2|alex"), member);
        Assert.Matches("^[0-9A-F]{32}$", member);
        Assert.NotEqual(member, WebSignIn.MemberKey("https://idp.test/|google-oauth2|sam"));

        var refused = await host.Send(HttpMethod.Post, "/mcp");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains(WebSignIn.CsrfHeader, await refused.Content.ReadAsStringAsync());
        // The MCP endpoint keeps its own reply; a JSON API route refused the same way answers with Problem Details.
        Assert.Equal("application/json", refused.Content.Headers.ContentType!.MediaType);
        var api = await host.Send(HttpMethod.Post, "/web/signout");
        Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
        Assert.Equal(ApiProblem.ContentType, api.Content.Headers.ContentType!.MediaType);
        Assert.Contains("\"code\":\"csrf_rejected\"", await api.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, "/mcp", "wrong")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Send(HttpMethod.Post, "/mcp", csrf, ("Origin", "https://attacker.example"))).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Send(HttpMethod.Post, "/mcp", csrf, ("Sec-Fetch-Site", "cross-site"))).StatusCode
        );
        var allowed = await host.Send(HttpMethod.Post, "/mcp", csrf, ("Origin", Public));
        Assert.Equal("write", await allowed.Content.ReadAsStringAsync());
        Assert.Equal("no-store", allowed.Headers.CacheControl!.ToString());

        // The cookie opens only /mcp and the web routes, not the phone's endpoints.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/mobile/recordings", csrf)).StatusCode);
    }

    /// <summary>Signing out ends the session on the server, so a copied cookie is dead.</summary>
    [Fact]
    public async Task Sign_out_ends_the_session_even_for_a_copied_cookie()
    {
        await using var host = await Host.StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");
        var copy = host.Cookies[WebSignIn.CookieName];

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, "/web/signout")).StatusCode);
        var signedOut = await host.Send(HttpMethod.Post, "/web/signout", csrf);
        var redirect = (await signedOut.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirect").GetString()!;
        Assert.StartsWith("https://idp.test/logout?client_id=web-client", redirect);
        Assert.Contains(Uri.EscapeDataString(Public + "/"), redirect);

        host.Cookies[WebSignIn.CookieName] = copy;
        Assert.False((await host.Session()).GetProperty("signedIn").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/mcp", csrf)).StatusCode);
    }

    /// <summary>A session ends when idle too long and, however busy, at its absolute limit.</summary>
    [Fact]
    public async Task Sessions_expire_when_idle_and_at_the_absolute_limit()
    {
        await using var host = await Host.StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");
        host.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/mcp", csrf)).StatusCode);

        csrf = await host.SignIn("google-oauth2|alex");
        for (var minutes = 25; minutes < 8 * 60; minutes += 25)
        {
            host.Clock.Advance(TimeSpan.FromMinutes(25));
            Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Post, "/mcp", csrf)).StatusCode);
        }
        host.Clock.Advance(TimeSpan.FromMinutes(25));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/mcp", csrf)).StatusCode);
    }

    /// <summary>Signing in issues a new session key, so a cookie planted beforehand never becomes the new member's session.</summary>
    [Fact]
    public async Task Signing_in_again_replaces_the_session_key()
    {
        await using var host = await Host.StartAsync();
        await host.SignIn("google-oauth2|sam");
        var planted = host.Cookies[WebSignIn.CookieName];

        var start = await host.Send(HttpMethod.Get, "/web/signin");
        await host.Finish(start, "google-oauth2|alex");
        Assert.NotEqual(planted, host.Cookies[WebSignIn.CookieName]);

        host.Cookies[WebSignIn.CookieName] = planted;
        Assert.Equal("Sam", (await host.Session()).GetProperty("name").GetString());
    }

    /// <summary>Each sign-in gets its own approval identity, kept by the Gateway and stable for that session.</summary>
    [Fact]
    public async Task Each_sign_in_has_its_own_session_id()
    {
        await using var host = await Host.StartAsync();
        async Task<Guid> Id(string csrf) =>
            Guid.Parse(Header(await host.Send(HttpMethod.Post, "/mcp", csrf), "Synthetic-Session-Id"));

        var csrf = await host.SignIn("google-oauth2|alex");
        var first = await Id(csrf);
        Assert.Equal(first, await Id(csrf));
        Assert.NotEqual(first, await Id(await host.SignIn("google-oauth2|alex")));
    }

    /// <summary>Two members keep separate sessions and tokens.</summary>
    [Fact]
    public async Task One_member_cannot_use_another_members_csrf_token()
    {
        await using var host = await Host.StartAsync();
        var alex = await host.SignIn("google-oauth2|alex");
        var sam = await host.SignIn("google-oauth2|sam");

        Assert.Equal("read", (await host.Session()).GetProperty("access").GetString());
        Assert.NotEqual(alex, sam);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, "/mcp", alex)).StatusCode);
    }

    /// <summary>An unknown account, a sign-in without Google, a missing scope or another API's token creates no session.</summary>
    [Theory]
    [InlineData("google-oauth2|stranger", "guardianeye:read", "guardianeye-mcp", "refused")]
    [InlineData("auth0|alex", "guardianeye:read", "guardianeye-mcp", "google")]
    [InlineData("google-oauth2|alex", "openid", "guardianeye-mcp", "refused")]
    [InlineData("google-oauth2|alex", "guardianeye:read", "another-api", "failed")]
    public async Task Refused_sign_ins_create_no_session(string subject, string scope, string audience, string outcome)
    {
        await using var host = await Host.StartAsync();
        var start = await host.Send(HttpMethod.Get, "/web/signin");
        var finished = await host.Finish(start, subject, scope, audience);

        Assert.Equal("/?signin=" + outcome, finished.Headers.Location!.ToString());
        Assert.DoesNotContain(WebSignIn.CookieName, host.Cookies.Keys);
    }

    /// <summary>A callback without the browser's correlation cookie is rejected.</summary>
    [Fact]
    public async Task A_forged_callback_is_rejected()
    {
        await using var host = await Host.StartAsync();
        var finished = await host.Send(HttpMethod.Get, "/web/signin-callback?code=x&state=forged");
        Assert.Equal("/?signin=failed", finished.Headers.Location!.ToString());
        Assert.DoesNotContain(WebSignIn.CookieName, host.Cookies.Keys);
    }

    /// <summary>
    /// Both sign-in routes allow each address exactly ten requests a minute, and one address using up its share leaves the others
    /// able to sign in. With sign-in not set up the callback passes through authentication, and must still be counted once.
    /// </summary>
    [Theory]
    [InlineData("/web/signin", true)]
    [InlineData("/web/signin-callback?code=x&state=forged", true)]
    [InlineData("/web/signin-callback", false)]
    public async Task Sign_in_routes_are_rate_limited_per_address(string path, bool signIn)
    {
        await using var host = await Host.StartAsync(signIn: signIn);
        var first = ("X-Forwarded-For", "203.0.113.7");
        for (var i = 0; i < 10; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await host.Send(HttpMethod.Get, path, null, first)).StatusCode);
        // Far past the old shared cap of 120 a minute: refused requests must not use up the route's backstop.
        for (var i = 0; i < 130; i++)
            Assert.Equal(HttpStatusCode.TooManyRequests, (await host.Send(HttpMethod.Get, path, null, first)).StatusCode);
        var other = await host.Send(HttpMethod.Get, path, null, ("X-Forwarded-For", "203.0.113.8"));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, other.StatusCode);
    }

    /// <summary>A host without the web application's settings serves the page and says sign-in is not set up.</summary>
    [Fact]
    public async Task Sign_in_that_is_not_set_up_says_so()
    {
        await using var host = await Host.StartAsync(signIn: false);
        Assert.False((await host.Session()).GetProperty("configured").GetBoolean());
        var start = await host.Send(HttpMethod.Get, "/web/signin");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, start.StatusCode);
        Assert.Contains("Gateway:Web:ClientId", await start.Content.ReadAsStringAsync());
    }

    /// <summary>The web app always needs the GuardianEye scopes, even while AI connectors are not held to them.</summary>
    [Theory]
    [InlineData("web-client", "openid", null)]
    [InlineData("web-client", "guardianeye:read", "read")]
    [InlineData("web-client", "guardianeye:read guardianeye:write", "write")]
    [InlineData("a-connector", "openid", "write")]
    public async Task Web_scopes_are_enforced(string client, string scope, string? expected)
    {
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new("iss", "https://idp.test/"), new("sub", "google-oauth2|alex"), new("azp", client), new("scope", scope)],
                "test"
            )
        );
        var transformed = await new HouseholdAccessClaims(Options(null)).TransformAsync(principal);
        Assert.Equal(expected, GatewayPolicy.AccessOf(transformed));
    }

    /// <summary>Only the app's own pages are valid places to return to.</summary>
    [Theory]
    [InlineData("/dashboard", "/dashboard")]
    [InlineData("/dashboard/pets?tab=due", "/dashboard/pets?tab=due")]
    [InlineData(null, "/dashboard")]
    [InlineData("https://attacker.example", "/dashboard")]
    [InlineData("//attacker.example", "/dashboard")]
    [InlineData("/dashboard/..//attacker.example", "/dashboard")]
    [InlineData("/dashboard\\attacker", "/dashboard")]
    [InlineData("/dashboard/%2e%2e/mcp", "/dashboard")]
    [InlineData("/dashboardx", "/dashboard")]
    public void Return_paths_stay_in_the_app(string? requested, string expected) =>
        Assert.Equal(expected, WebSignIn.ReturnPath(requested));

    /// <summary>Partly configured sign-in names the missing setting and never repeats the provider's message.</summary>
    [Fact]
    public void Client_secret_problems_name_the_next_step()
    {
        var configuration = new ConfigurationBuilder().Build();
        var options = Options(null);
        options.Web.ClientSecretSecretId = null;
        var missing = Assert.Throws<InvalidOperationException>(() => WebSignIn.LoadClientSecret(configuration, options));
        Assert.Contains("Gateway:Web:ClientSecretSecretId", missing.Message);

        options.Web.ClientSecretSecretId = "synthetic-id";
        var failed = Assert.Throws<InvalidOperationException>(() =>
            WebSignIn.LoadClientSecret(configuration, options, _ => throw new IOException("synthetic-leak"))
        );
        Assert.DoesNotContain("synthetic-leak", failed.Message);
        Assert.Contains("IOException", failed.Message);
        Assert.Equal("value", WebSignIn.LoadClientSecret(configuration, options, _ => "value"));

        options.Web.ClientId = null;
        Assert.Null(WebSignIn.LoadClientSecret(configuration, options));
    }

    /// <summary>Unsafe web settings stop the Gateway outside Development.</summary>
    [Fact]
    public void Unsafe_web_settings_are_refused()
    {
        var options = Options(null);
        options.Web.ClientSecret = "synthetic";
        Assert.Contains("Development", Assert.Throws<InvalidOperationException>(() => options.Validate(false)).Message);
        options.Web.ClientSecret = null;
        options.Web.AbsoluteHours = 48;
        Assert.Contains("AbsoluteHours", Assert.Throws<InvalidOperationException>(() => options.Validate(false)).Message);
        options.Web.AbsoluteHours = 8;
        options.MobileClientIds = ["web-client"];
        Assert.Contains("MobileClientIds", Assert.Throws<InvalidOperationException>(() => options.Validate(false)).Message);
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values)
            ? string.Join(",", values)
            : response.Content.Headers.TryGetValues(name, out var content)
                ? string.Join(",", content)
                : "";

    private static GatewayOptions Options(string? staticRoot) =>
        new()
        {
            PublicUrl = Public,
            Authority = "https://idp.test/",
            Web = new() { ClientId = "web-client", ClientSecretSecretId = "synthetic-id", StaticRoot = staticRoot },
            Users =
            [
                new() { Subject = "https://idp.test/|google-oauth2|alex", Name = "Alex", Access = "write" },
                new() { Subject = "https://idp.test/|google-oauth2|sam", Name = "Sam", Access = "read" },
                new() { Subject = "https://idp.test/|auth0|alex", Name = "Alex", Access = "write" },
            ],
        };

    internal sealed class Clock : TimeProvider
    {
        private TimeSpan offset;

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + offset;

        public void Advance(TimeSpan by) => offset += by;
    }

    /// <summary>A token endpoint that checks the client secret and PKCE verifier like the real one.</summary>
    internal sealed class FakeProvider : HttpMessageHandler
    {
        public readonly SecurityKey Key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "synthetic" };
        public readonly ConcurrentDictionary<string, (string Challenge, string IdToken, string AccessToken)> Codes = new();
        public string? LastAccessToken;

        public string Sign(string audience, Dictionary<string, object> claims) =>
            new JsonWebTokenHandler().CreateToken(
                new SecurityTokenDescriptor
                {
                    Issuer = "https://idp.test/",
                    Audience = audience,
                    Expires = DateTime.UtcNow.AddMinutes(10),
                    Claims = claims,
                    SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
                }
            );

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
            var code = form["code"].ToString();
            if (
                form["client_secret"] != "synthetic-secret"
                || !Codes.TryRemove(code, out var issued)
                || Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))) != issued.Challenge
            )
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(
                    new { id_token = issued.IdToken, access_token = issued.AccessToken, token_type = "Bearer", expires_in = 600 }
                ),
            };
        }
    }

    internal sealed class Host : IAsyncDisposable
    {
        private WebApplication app = null!;
        private HttpClient client = null!;
        private HttpClient? adminClient;
        private string? staticRoot;

        public readonly Dictionary<string, string> Cookies = [];
        public readonly FakeProvider Provider = new();
        public readonly Clock Clock = new();

        /// <summary>Every endpoint the test host maps, so a test can cover endpoints added later.</summary>
        public IEnumerable<RouteEndpoint> Endpoints =>
            ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>();

        public static async Task<Host> StartAsync(
            bool built = true,
            bool signIn = true,
            Action<GatewayOptions>? configure = null,
            Action<IServiceCollection>? services = null,
            Action<WebApplication>? map = null,
            string? pushKey = "synthetic-public-key"
        )
        {
            var host = new Host();
            var root = host.staticRoot = Directory.CreateTempSubdirectory("ge-web-").FullName;
            if (built)
            {
                Directory.CreateDirectory(Path.Combine(root, "assets"));
                await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "<!doctype html><title>synthetic-app</title>");
                await File.WriteAllTextAsync(Path.Combine(root, "assets", "app-abc123.js"), "export {};");
                await File.WriteAllTextAsync(Path.Combine(root, "sw.js"), "// synthetic");
                await File.WriteAllTextAsync(Path.Combine(root, "manifest.webmanifest"), "{}");
            }
            var options = Options(root);
            configure?.Invoke(options);
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls(options.Admin.Enabled ? $"http://127.0.0.1:0;{options.Admin.ListenUrl}" : "http://127.0.0.1:0");
            services?.Invoke(builder.Services);
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton<TimeProvider>(host.Clock);
            builder.Services.Configure<ForwardedHeadersOptions>(o => GatewayForwardedHeaders.Configure(o));
            builder.Services.AddSingleton<IClaimsTransformation, HouseholdAccessClaims>();
            builder.Services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = 429;
                o.AddGatewayLimits(context => GatewayRateLimit.AddressPartition(context.Connection.RemoteIpAddress));
            });
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
            builder.Services.AddWebSignIn(
                options,
                signIn ? "synthetic-secret" : null,
                o =>
                {
                    var configuration = new OpenIdConnectConfiguration
                    {
                        Issuer = "https://idp.test/",
                        AuthorizationEndpoint = "https://idp.test/authorize",
                        TokenEndpoint = "https://idp.test/oauth/token",
                        EndSessionEndpoint = "https://idp.test/logout",
                    };
                    configuration.SigningKeys.Add(host.Provider.Key);
                    o.Configuration = configuration;
                    o.BackchannelHttpHandler = host.Provider;
                }
            );
            builder.Services.AddAuthorizationBuilder().AddPolicy(
                GatewayPolicy.KnownUser,
                p => p.RequireAuthenticatedUser().RequireClaim(GatewayPolicy.AccessClaim)
            );
            var app = host.app = builder.Build();
            app.UseApiProblems();
            app.UseGatewaySecurity(options);
            app.MapWebApp(options);
            app.MapWebSignIn(options);
            app.MapWebPush(pushKey);
            app.MapAdminExplorer(options);
            app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
            app.MapPost("/mcp", (HttpContext c) =>
            {
                c.Response.Headers["Synthetic-Session-Id"] = c.User.FindFirstValue(BrowserSession.IdClaim);
                return GatewayPolicy.AccessOf(c.User)!;
            }).RequireAuthorization(GatewayPolicy.KnownUser);
            app.MapPost("/mobile/recordings", () => "phone").RequireAuthorization(GatewayPolicy.KnownUser);
            map?.Invoke(app);
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            if (options.Admin.Enabled)
                host.adminClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                {
                    BaseAddress = new Uri(options.Admin.ListenUrl!),
                };
            host.client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(address) };
            return host;
        }

        // Cookies are kept by hand: they are Secure and the test server is reached over loopback HTTP, as Funnel's proxy does.
        public Task<HttpResponseMessage> Send(HttpMethod method, string path, string? csrf = null, params (string, string)[] headers) =>
            SendTo(client, method, path, csrf, null, headers);

        /// <summary>A request with a JSON body and any headers, such as a bearer token.</summary>
        public Task<HttpResponseMessage> Request(HttpMethod method, string path, object? body, string? csrf, params (string, string)[] headers) =>
            SendTo(client, method, path, csrf, body, headers);

        /// <summary>Posts a prepared body, such as a multipart upload, with the session's cookies.</summary>
        public Task<HttpResponseMessage> Post(string path, HttpContent content, string? csrf = null) =>
            SendTo(client, HttpMethod.Post, path, csrf, content, []);

        public Task<HttpResponseMessage> Admin(HttpMethod method, string path, string? csrf = null, object? body = null, params (string, string)[] headers) =>
            SendTo(adminClient!, method, path, csrf, body, headers);

        private async Task<HttpResponseMessage> SendTo(HttpClient target, HttpMethod method, string path, string? csrf, object? body, (string, string)[] headers)
        {
            var request = new HttpRequestMessage(method, path);
            if (body is not null)
                request.Content = body as HttpContent ?? JsonContent.Create(body);
            request.Headers.Add("X-Forwarded-Proto", "https");
            if (Cookies.Count > 0)
                request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
            if (csrf is not null)
                request.Headers.Add(WebSignIn.CsrfHeader, csrf);
            foreach (var (name, value) in headers)
                request.Headers.Add(name, value);
            var response = await target.SendAsync(request);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
                foreach (var cookie in set)
                {
                    var pair = cookie.Split(';')[0].Split('=', 2);
                    if (pair[1].Length == 0)
                        Cookies.Remove(pair[0]);
                    else
                        Cookies[pair[0]] = pair[1];
                }
            return response;
        }

        public Task<HttpResponseMessage> Finish(
            HttpResponseMessage start,
            string subject,
            string scope = "guardianeye:read guardianeye:write",
            string audience = "guardianeye-mcp"
        )
        {
            var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
            var id = new Dictionary<string, object> { ["sub"] = subject, ["nonce"] = query["nonce"].ToString() };
            var access = Provider.LastAccessToken = Provider.Sign(audience, new() { ["sub"] = subject, ["scope"] = scope });
            var code = Guid.NewGuid().ToString("N");
            Provider.Codes[code] = (query["code_challenge"].ToString(), Provider.Sign("web-client", id), access);
            return Send(HttpMethod.Get, $"/web/signin-callback?code={code}&state={Uri.EscapeDataString(query["state"].ToString())}");
        }

        public async Task<string> SignIn(string subject)
        {
            Cookies.Clear();
            var start = await Send(HttpMethod.Get, "/web/signin");
            await Finish(start, subject);
            return (await Session()).GetProperty("csrfToken").GetString()!;
        }

        public async Task<JsonElement> Session() =>
            await (await Send(HttpMethod.Get, "/web/session")).Content.ReadFromJsonAsync<JsonElement>();

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            adminClient?.Dispose();
            await app.DisposeAsync();
            Directory.Delete(staticRoot!, recursive: true);
        }
    }
}
