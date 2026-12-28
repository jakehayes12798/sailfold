using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Sailfold.Tests;

/// <summary>Every class of JSON API error is RFC 9457 Problem Details, and none repeats anything sensitive.</summary>
public sealed class ApiProblemTests
{
    private const string Secret = "synthetic-secret-value";

    /// <summary>An error with no body of its own, as authorization and routing give, gets the status's stable code.</summary>
    [Theory]
    [InlineData(400, "validation_failed", "urn:guardianeye:problem:validation-error")]
    [InlineData(401, "authentication_required", "urn:guardianeye:problem:authentication-required")]
    [InlineData(403, "access_denied", "urn:guardianeye:problem:access-denied")]
    [InlineData(404, "not_found", "urn:guardianeye:problem:not-found")]
    [InlineData(409, "conflict", "urn:guardianeye:problem:conflict")]
    [InlineData(413, "payload_too_large", "urn:guardianeye:problem:payload-too-large")]
    [InlineData(415, "unsupported_media_type", "urn:guardianeye:problem:unsupported-media-type")]
    [InlineData(418, "request_rejected", "urn:guardianeye:problem:request-rejected")]
    [InlineData(502, "internal_error", "urn:guardianeye:problem:internal-error")]
    [InlineData(503, "service_unavailable", "urn:guardianeye:problem:service-unavailable")]
    public async Task A_bare_error_status_becomes_problem_details(int status, string code, string type)
    {
        await using var api = await Api.StartAsync();

        var response = await api.Client.GetAsync($"/web/status/{status}");

        var body = await Problem(response, status, code);
        Assert.Equal(type, body.GetProperty("type").GetString());
        Assert.Equal($"/web/status/{status}", body.GetProperty("instance").GetString());
    }

    /// <summary>An endpoint's own explanation is the detail, also repeated as <c>error</c> for released apps.</summary>
    [Fact]
    public async Task An_endpoint_error_keeps_its_explanation()
    {
        await using var api = await Api.StartAsync();

        var body = await Problem(await api.Client.GetAsync("/web/refused"), 400, "https_required");

        Assert.Equal("Synthetic cause. Synthetic next step.", body.GetProperty("detail").GetString());
        Assert.Equal(body.GetProperty("detail").GetString(), body.GetProperty("error").GetString());
    }

    /// <summary>An unmatched address and a wrong method are refused without repeating the caller's text.</summary>
    [Fact]
    public async Task Routing_errors_do_not_repeat_an_unmatched_address()
    {
        await using var api = await Api.StartAsync();

        var missing = await api.Client.GetAsync($"/mobile/{Secret}");
        Assert.DoesNotContain(Secret, await missing.Content.ReadAsStringAsync());
        var body = await Problem(missing, 404, "not_found");
        Assert.StartsWith("urn:guardianeye:request:", body.GetProperty("instance").GetString());

        await Problem(await api.Client.DeleteAsync("/web/refused"), 405, "method_not_allowed");
    }

    /// <summary>A body that cannot be bound is refused without quoting it.</summary>
    [Theory]
    [InlineData("application/json", 400, "validation_failed")]
    [InlineData("text/plain", 415, "unsupported_media_type")]
    public async Task A_request_that_cannot_be_read_is_problem_details(string contentType, int status, string code)
    {
        await using var api = await Api.StartAsync();

        var response = await api.Client.PostAsync(
            "/web/bind",
            new StringContent("{" + Secret, System.Text.Encoding.UTF8, contentType)
        );

        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync());
        await Problem(response, status, code);
    }

    /// <summary>An unhandled exception gives a generic 500: no message, type name or stack trace.</summary>
    [Fact]
    public async Task An_unhandled_exception_reveals_nothing_about_itself()
    {
        await using var api = await Api.StartAsync();

        var response = await api.Client.GetAsync("/web/throws");

        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Secret, text);
        Assert.DoesNotContain(nameof(InvalidOperationException), text);
        Assert.DoesNotContain(" at ", text);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await Problem(response, 500, "internal_error");
        Assert.Contains("correlation ID", body.GetProperty("detail").GetString());
    }

    /// <summary>A rate-limited request is told what reached the limit and to wait.</summary>
    [Fact]
    public async Task A_rate_limited_request_is_problem_details()
    {
        await using var api = await Api.StartAsync();

        HttpResponseMessage response;
        var sent = 0;
        do
            response = await api.Client.GetAsync("/web/limited");
        while (response.StatusCode == HttpStatusCode.OK && ++sent < 100);

        var body = await Problem(response, 429, "rate_limited");
        Assert.Contains("Wait one minute", body.GetProperty("detail").GetString());
    }

    /// <summary>
    /// A released app accepts only <c>application/json</c> and ignores other types, so it gets the same body under that type.
    /// </summary>
    [Fact]
    public async Task A_released_app_still_reads_the_explanation()
    {
        await using var api = await Api.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/web/refused");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await api.Client.SendAsync(request);

        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Synthetic cause. Synthetic next step.", body.GetProperty("error").GetString());
        Assert.Equal("https_required", body.GetProperty("code").GetString());
    }

    /// <summary>A current client that accepts the problem type gets it, even though it also accepts plain JSON.</summary>
    [Fact]
    public async Task A_current_client_gets_the_problem_type()
    {
        await using var api = await Api.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/web/refused");
        request.Headers.Add("Accept", "application/problem+json, application/json");

        await Problem(await api.Client.SendAsync(request), 400, "https_required");
    }

    /// <summary>The correlation identifier is the Gateway's own, differs per request and is on successes too.</summary>
    [Fact]
    public async Task The_correlation_identifier_is_generated_for_each_request()
    {
        await using var api = await Api.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/web/ok");
        request.Headers.Add(ApiProblem.CorrelationHeader, "caller-chosen");

        var first = Assert.Single((await api.Client.SendAsync(request)).Headers.GetValues(ApiProblem.CorrelationHeader));
        var second = Assert.Single((await api.Client.GetAsync("/web/ok")).Headers.GetValues(ApiProblem.CorrelationHeader));

        Assert.Matches("^[0-9a-f]{32}$", first);
        Assert.NotEqual(first, second);
    }

    /// <summary>The MCP endpoint, browser pages, callbacks, webhooks and health checks keep their own replies.</summary>
    [Theory]
    [InlineData("/mcp")]
    [InlineData("/healthz")]
    [InlineData("/plaid/webhook")]
    [InlineData("/web/signin")]
    [InlineData("/web/signin-callback")]
    [InlineData("/pet-care")]
    public async Task Routes_outside_the_json_api_are_unchanged(string path)
    {
        await using var api = await Api.StartAsync();

        var response = await api.Client.GetAsync(path);

        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.Contains(ApiProblem.CorrelationHeader));
    }

    /// <summary>Every code has its own type URI and is listed in the standard clients are written against.</summary>
    [Fact]
    public void Every_error_code_is_documented()
    {
        var standard = File.ReadAllText(
            Path.Combine(TestRepository.Root(), "docs", "standards", "http-api-guidelines.md")
        );

        Assert.Equal(ProblemCodes.All.Count, ProblemCodes.All.Values.Select(v => v.Slug).Distinct().Count());
        Assert.All(ProblemCodes.All, c => Assert.Contains($"| `{c.Key}` |", standard));
    }

    /// <summary>
    /// A feature the owner has not set up answers with the whole problem shape, naming the setting and no secret.
    /// </summary>
    [Theory]
    [InlineData("/web/signout", "Gateway:Web:ClientId")]
    [InlineData("/api/v1/web/signout", "Gateway:Web:ClientId")]
    [InlineData("/web/push/subscription", "GuardianEye:WebPush:VapidKeySecretId")]
    [InlineData("/api/v1/web/push/subscription", "GuardianEye:WebPush:VapidKeySecretId")]
    public async Task A_feature_that_is_not_set_up_is_problem_details(string path, string setting)
    {
        var push = path.Contains("push", StringComparison.Ordinal);
        await using var host = await WebAppTests.Host.StartAsync(signIn: push, pushKey: null);
        var csrf = push ? await host.SignIn("google-oauth2|alex") : null;
        var cookies = host.Cookies.Values.ToList();

        var response = await host.Request(
            HttpMethod.Post,
            path,
            push ? new { endpoint = "https://fcm.googleapis.com/fcm/send/" + Secret, keys = new { p256dh = Secret, auth = Secret } } : null,
            csrf
        );

        var body = await Problem(response, 503, "not_configured");
        Assert.Contains(setting, body.GetProperty("detail").GetString());
        NothingSecret(body, [Secret, "synthetic-secret", csrf, .. cookies]);
    }

    /// <summary>A browser request without its proof answers with the whole problem shape and repeats none of the proof.</summary>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData(Secret, null, null)]
    [InlineData(null, "Origin", "https://attacker.example")]
    [InlineData(null, "Sec-Fetch-Site", "cross-site")]
    public async Task A_refused_browser_request_is_problem_details(string? sent, string? header, string? value)
    {
        await using var host = await WebAppTests.Host.StartAsync();
        var csrf = await host.SignIn("google-oauth2|alex");
        var cookies = host.Cookies.Values.ToList();
        // A cross-site request is refused even with the right token.
        var proof = header is null ? sent : csrf;

        var response = await host.Send(
            HttpMethod.Post,
            "/api/v1/web/signout",
            proof,
            header is null ? [] : [(header, value!)]
        );

        var body = await Problem(response, 403, "csrf_rejected");
        Assert.Contains("Reload the page and try again.", body.GetProperty("detail").GetString());
        NothingSecret(body, [Secret, "synthetic-secret", csrf, .. cookies]);
        Assert.True((await host.Session()).GetProperty("signedIn").GetBoolean(), "A refused sign-out keeps the session.");
    }

    private static void NothingSecret(JsonElement body, IEnumerable<string?> secrets) =>
        Assert.All(secrets.OfType<string>(), secret => Assert.DoesNotContain(secret, body.GetRawText()));

    private static async Task<JsonElement> Problem(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(ApiProblem.ContentType, response.Content.Headers.ContentType!.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(status, body.GetProperty("status").GetInt32());
        Assert.Equal(code, body.GetProperty("code").GetString());
        var (slug, title) = ProblemCodes.All[code];
        Assert.Equal("urn:guardianeye:problem:" + slug, body.GetProperty("type").GetString());
        Assert.Equal(title, body.GetProperty("title").GetString());
        Assert.NotEmpty(body.GetProperty("detail").GetString()!);
        Assert.Equal(
            Assert.Single(response.Headers.GetValues(ApiProblem.CorrelationHeader)),
            body.GetProperty("correlationId").GetString()
        );
        return body;
    }

    private sealed record Bound(string? Value);

    private sealed class Api : IAsyncDisposable
    {
        private readonly WebApplication app;

        private Api(WebApplication app)
        {
            this.app = app;
            Client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        }

        public HttpClient Client { get; }

        public static async Task<Api> StartAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = 429;
                o.OnRejected = async (context, ct) =>
                    await GatewayRateLimit.RejectedAsync(context.HttpContext, null, ct);
                o.AddGatewayLimits(_ => "synthetic-caller");
            });
            var app = builder.Build();
            app.UseApiProblems();
            app.UseRateLimiter();
            app.MapGet("/web/ok", () => "ok");
            app.MapGet("/web/status/{status:int}", (int status) => Results.StatusCode(status));
            app.MapGet(
                "/web/refused",
                () => ApiProblem.Result(400, "Synthetic cause. Synthetic next step.", ProblemCodes.HttpsRequired)
            );
            app.MapGet("/web/throws", IResult () => throw new InvalidOperationException(Secret));
            app.MapPost("/web/bind", (Bound bound) => bound.Value);
            app.MapGet("/web/limited", () => "ok").RequireRateLimiting(WebSignIn.SignInLimit);
            foreach (var path in new[] { "/mcp", "/healthz", "/plaid/webhook", "/web/signin", "/web/signin-callback", "/pet-care" })
                app.MapGet(path, () => Results.StatusCode(401));
            await app.StartAsync();
            return new Api(app);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
        }
    }
}
