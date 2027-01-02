using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Sailfold.Core.Import;
using Sailfold.Core.Logging;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Sailfold.Tests;

/// <summary>Who may call the event tools, the guide's samples and the log redaction. No database.</summary>
public sealed class InboundWebhookPolicyTests
{
    /// <summary>Both tools only read, so read accounts may call them and no write is cataloged.</summary>
    [Theory]
    [InlineData("list_webhook_events")]
    [InlineData("get_webhook_setup")]
    public void Event_tools_are_reads(string tool)
    {
        Assert.True(GatewayPolicy.Allows("read", tool));
        Assert.False(GatewayPolicy.Allows(null, tool));
        Assert.Null(GatewayMutationPolicy.Classify(tool));
    }

    /// <summary>The setup guide names a placeholder, never a token, and has a sample of each accepted type.</summary>
    [Fact]
    public void The_guide_has_a_sample_of_each_type_and_no_secret()
    {
        var guide = InboundEventTools.Setup("https://gateway.example.test/", new(true, DateTimeOffset.UnixEpoch, true));

        Assert.Equal("https://gateway.example.test/api/webhooks/inbound/{token}", guide.AddressTemplate);
        Assert.Equal(guide.AddressTemplate, WebhookTokenRedactor.Redact(guide.AddressTemplate));
        foreach (var type in InboundWebhookStore.EventTypes)
            Assert.Single(guide.Samples, sample => sample.Contains($"\"type\":\"{type}\""));
    }

    /// <summary>A token is removed from a path in any log property.</summary>
    [Theory]
    [InlineData("/api/webhooks/inbound/abc-DEF_123", "/api/webhooks/inbound/[token]")]
    [InlineData("POST https://h.example.test/api/webhooks/inbound/abc?x=1", "POST https://h.example.test/api/webhooks/inbound/[token]?x=1")]
    [InlineData("/api/webhooks/inbound/{token}", "/api/webhooks/inbound/{token}")]
    public void Tokens_are_redacted(string text, string expected) => Assert.Equal(expected, WebhookTokenRedactor.Redact(text));
}

/// <summary>The inbound webhook against a real database.</summary>
public sealed class InboundWebhookTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly byte[] DocumentKey = RandomNumberGenerator.GetBytes(32);

    private readonly TestClock _clock = new(new DateTimeOffset(2026, 1, 31, 12, 0, 0, TimeSpan.Zero));

    private InboundWebhookStore Store(bool encrypted = true) =>
        new(fx.Get<IDbContextFactory<CoreDbContext>>(), new DocumentFiles(encrypted ? DocumentKey : null), _clock);

    private async Task<(string Login, InboundWebhookCredentials Credentials)> SetUpAsync(bool encrypted = true)
    {
        await using (var core = fx.Core())
        {
            await core.InboundEvents.ExecuteDeleteAsync();
            await core.InboundWebhooks.ExecuteDeleteAsync();
        }
        var person = fx.NewPerson("Svc");
        using var scope = DbFixture.As(person.Login);
        return (person.Login, (await Store(encrypted).IssueAsync(false))!);
    }

    private static byte[] Event(string id = "d-1", string type = "media.added", string title = "Added: Sample Film") =>
        Encoding.UTF8.GetBytes($$"""{"id":"{{id}}","type":"{{type}}","title":"{{title}}"}""");

    private DeliveryProof Signed(InboundWebhookCredentials credentials, byte[] body, TimeSpan offset = default)
    {
        var timestamp = (_clock.GetUtcNow() + offset).ToUnixTimeSeconds().ToString();
        return new(null, timestamp, InboundWebhookStore.Sign(credentials.SigningSecret!, timestamp, body));
    }

    private async Task<int> CountAsync()
    {
        await using var core = fx.Core();
        return await core.InboundEvents.CountAsync();
    }

    /// <summary>The secret header and the signature each get an event in, and only hashes and a sealed key are stored.</summary>
    [DbFact]
    public async Task Both_proofs_are_accepted_and_secrets_are_not_stored_readably()
    {
        var (login, credentials) = await SetUpAsync();

        var header = await Store().DeliverAsync(credentials.Token, new(credentials.SecretHeader, null, null), Event("a"));
        var body = Event("b", "system.alert");
        var signed = await Store().DeliverAsync(credentials.Token, Signed(credentials, body), body);

        Assert.Equal(DeliveryStatus.Accepted, header.Status);
        Assert.Equal(DeliveryStatus.Accepted, signed.Status);
        using var scope = DbFixture.As(login);
        Assert.Equal(["media.added", "system.alert"], (await Store().ListAsync(10)).Select(e => e.Type).Order());
        await using var core = fx.Core();
        var row = await core.InboundWebhooks.SingleAsync();
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(credentials.Token)), row.TokenHash);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(credentials.SecretHeader)), row.SecretHash);
        Assert.DoesNotContain(credentials.SigningSecret!, Encoding.UTF8.GetString(row.SealedSigningKey!));
    }

    /// <summary>A missing, wrong or stale proof is refused with its cause, and nothing is added.</summary>
    [DbFact]
    public async Task Each_bad_proof_is_refused_with_its_cause()
    {
        var (_, credentials) = await SetUpAsync();
        var body = Event();
        var good = Signed(credentials, body);
        async Task Refused(DeliveryProof proof, string cause, byte[]? sent = null)
        {
            var result = await Store().DeliverAsync(credentials.Token, proof, sent ?? body);
            Assert.Equal(DeliveryStatus.Unauthorized, result.Status);
            Assert.Contains(cause, result.Message);
            Assert.DoesNotContain(credentials.SecretHeader, result.Message);
            Assert.DoesNotContain(credentials.SigningSecret!, result.Message);
        }

        await Refused(new(null, null, null), "carries no proof");
        await Refused(new("wrong", null, null), "X-Webhook-Secret header is wrong");
        await Refused(good with { Timestamp = null }, "X-Webhook-Timestamp header is missing");
        await Refused(good with { Timestamp = "soon" }, "not a whole number");
        await Refused(Signed(credentials, body, TimeSpan.FromMinutes(-6)), "360 seconds");
        await Refused(Signed(credentials, body, TimeSpan.FromMinutes(6)), "360 seconds");
        await Refused(good with { Signature = "sha256=00" }, "does not match");
        await Refused(good, "does not match", Event(title: "Changed after signing"));
        // A wrong signature is not rescued by a right secret header.
        await Refused(new(credentials.SecretHeader, good.Timestamp, "sha256=00"), "does not match");

        var unknown = await Store().DeliverAsync("no-such-token", new(credentials.SecretHeader, null, null), body);
        Assert.Equal(DeliveryStatus.UnknownAddress, unknown.Status);
        Assert.Equal(0, await CountAsync());
    }

    /// <summary>Without a document key no signing secret is issued, and a signed delivery says what to send instead.</summary>
    [DbFact]
    public async Task Without_a_document_key_only_the_secret_header_works()
    {
        var (_, credentials) = await SetUpAsync(encrypted: false);
        Assert.Null(credentials.SigningSecret);

        var signed = await Store(false).DeliverAsync(credentials.Token, new(null, "1", "sha256=00"), Event());
        Assert.Contains("no signing secret", signed.Message);
        var header = await Store(false).DeliverAsync(credentials.Token, new(credentials.SecretHeader, null, null), Event());
        Assert.Equal(DeliveryStatus.Accepted, header.Status);
    }

    /// <summary>Each unusable body names what is wrong with it.</summary>
    [DbTheory]
    [InlineData("not json", "not valid JSON")]
    [InlineData("[]", "not a JSON object")]
    [InlineData("""{"id":"1","title":"x"}""", "type field is missing")]
    [InlineData("""{"id":"1","type":"door.opened","title":"x"}""", "'door.opened' is not accepted")]
    [InlineData("""{"type":"media.added","title":"x"}""", "id field is missing")]
    [InlineData("""{"id":"1","type":"media.added"}""", "title field is missing")]
    [InlineData("""{"id":7,"type":"media.added","title":"x"}""", "id field must be a string")]
    [InlineData("""{"id":"1","type":"media.added","title":"a\nb"}""", "no line breaks")]
    [InlineData("""{"id":"1","type":"media.added","title":"x","occurredAt":"2026-01-31 10:00"}""", "occurredAt")]
    [InlineData("""{"id":"1","type":"media.added","title":"x","url":"javascript:alert(1)"}""", "url field is not a full http")]
    [InlineData("""{"id":"1","type":"media.added","title":"x","url":"https://user:pass@apps.example.test/"}""", "url field")]
    [InlineData("""{"id":"1","type":"media.added","title":"x","detail":5}""", "detail field must be a string")]
    [InlineData("""{"id":"1","type":"media.added","title":"x","occurredAt":"2026-01-31"}""", "occurredAt")]
    [InlineData("""{"id":"1","type":"media.added","title":"\ud800"}""", "not valid Unicode")]
    public async Task Unusable_bodies_are_refused(string body, string cause)
    {
        var (_, credentials) = await SetUpAsync();

        var result = await Store().DeliverAsync(credentials.Token, new(credentials.SecretHeader, null, null), Encoding.UTF8.GetBytes(body));

        Assert.Equal(DeliveryStatus.Invalid, result.Status);
        Assert.Contains(cause, result.Message);
        Assert.Equal(0, await CountAsync());
    }

    /// <summary>The delivery route carries its limit: the request after 120 in a minute from one address gets 429.</summary>
    [DbFact]
    public async Task Deliveries_are_rate_limited()
    {
        var statuses = await StatusesAsync(121, _ => "one-sender", HttpMethod.Post, InboundWebhookStore.Path + "unknown");

        Assert.Equal(HttpStatusCode.NotFound, statuses[119]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[120]);
    }

    /// <summary>Senders who each stay under their own limit still meet the route's limit of 600 a minute.</summary>
    [DbFact]
    public async Task Deliveries_from_many_senders_meet_the_backstop()
    {
        var statuses = await StatusesAsync(601, i => $"sender-{i}", HttpMethod.Post, InboundWebhookStore.Path + "unknown");

        Assert.All(statuses.Take(600), status => Assert.Equal(HttpStatusCode.NotFound, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[600]);
    }

    /// <summary>The setup routes allow 30 requests a minute to one caller and 120 to all of them.</summary>
    [DbTheory]
    [InlineData("GET", false, 30)]
    [InlineData("POST", false, 30)]
    [InlineData("GET", true, 120)]
    public async Task Setup_routes_are_rate_limited(string method, bool manyCallers, int allowed)
    {
        var statuses = await StatusesAsync(
            allowed + 1, i => manyCallers ? $"caller-{i}" : "one-caller", new HttpMethod(method), "/api/v1/webhooks/inbound");

        // Nobody is signed in here, so a request inside the limit is refused by the route itself.
        Assert.All(statuses.Take(allowed), status => Assert.Equal(HttpStatusCode.Forbidden, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[allowed]);
    }

    // The mapped routes behind the Gateway's limits, with the caller each request is counted against chosen by the test.
    private async Task<List<HttpStatusCode>> StatusesAsync(int count, Func<int, string> caller, HttpMethod method, string path)
    {
        var sent = 0;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthorization(o => o.AddPolicy(GatewayPolicy.KnownUser, p => p.RequireAssertion(_ => true)));
        builder.Services.AddAuthentication();
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddGatewayLimits(_ => caller(sent));
        });
        builder.Services.AddSingleton(Store());
        await using var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();
        app.MapInboundWebhooks(new GatewayOptions { PublicUrl = "https://gateway.example.test" });
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var statuses = new List<HttpStatusCode>();
        for (; sent < count; sent++)
        {
            using var request = new HttpRequestMessage(method, path);
            if (method == HttpMethod.Post)
                request.Content = path.StartsWith(InboundWebhookStore.Path, StringComparison.Ordinal)
                    ? new ByteArrayContent(Event())
                    : JsonContent.Create(new { replace = false });
            using var response = await client.SendAsync(request);
            statuses.Add(response.StatusCode);
        }
        await app.StopAsync();
        return statuses;
    }

    /// <summary>A field over its length limit is refused by name.</summary>
    [DbTheory]
    [InlineData("id", 201)]
    [InlineData("title", 201)]
    [InlineData("detail", 1001)]
    [InlineData("url", 501)]
    [InlineData("type", 41)]
    [InlineData("occurredAt", 41)]
    public async Task Over_long_fields_are_refused(string field, int length)
    {
        var (_, credentials) = await SetUpAsync();
        var values = new Dictionary<string, string> { ["id"] = "1", ["type"] = "media.added", ["title"] = "x" };
        values[field] = field == "url" ? "https://a.example.test/".PadRight(length, 'a') : new string('a', length);

        var result = await Store().DeliverAsync(
            credentials.Token, new(credentials.SecretHeader, null, null), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(values));

        Assert.Equal(DeliveryStatus.Invalid, result.Status);
        Assert.Contains($"{field} field", result.Message);
        Assert.Equal(0, await CountAsync());
    }

    /// <summary>Fields map to the stored event, extra fields are ignored and the time is kept as the sender gave it.</summary>
    [DbFact]
    public async Task A_payload_maps_to_the_event()
    {
        var (login, credentials) = await SetUpAsync();
        const string Body = """
            {"id":"m-1","type":"recipe.planned","title":" Sample Soup ","detail":"Serves 4","url":"https://apps.example.test/r/1",
             "occurredAt":"2026-01-30T18:30:00-05:00","extra":{"ignored":true}}
            """;

        await Store().DeliverAsync(credentials.Token, new(credentials.SecretHeader, null, null), Encoding.UTF8.GetBytes(Body));

        using var scope = DbFixture.As(login);
        var stored = Assert.Single(await Store().ListAsync(10));
        Assert.Equal(("recipe.planned", "Sample Soup", "Serves 4", "https://apps.example.test/r/1"), (stored.Type, stored.Title, stored.Detail, stored.Url));
        Assert.Equal(new DateTimeOffset(2026, 1, 30, 23, 30, 0, TimeSpan.Zero), stored.OccurredAt);
        Assert.Equal(_clock.GetUtcNow(), stored.ReceivedAt);
    }

    /// <summary>A replayed delivery, signed or not, adds nothing.</summary>
    [DbFact]
    public async Task A_replay_adds_nothing()
    {
        var (_, credentials) = await SetUpAsync();
        var body = Event();
        var proof = Signed(credentials, body);

        await Store().DeliverAsync(credentials.Token, proof, body);
        var replayed = await Store().DeliverAsync(credentials.Token, proof, body);
        var resent = await Store().DeliverAsync(credentials.Token, new(credentials.SecretHeader, null, null), Event(title: "Other"));

        Assert.Equal(DeliveryStatus.Duplicate, replayed.Status);
        Assert.Equal(DeliveryStatus.Duplicate, resent.Status);
        Assert.Equal(1, await CountAsync());
    }

    /// <summary>A listing returns at most 100 events, and asking for more is refused with the range.</summary>
    [DbFact]
    public async Task A_listing_stops_at_the_upper_limit()
    {
        var (login, _) = await SetUpAsync();
        await using (var core = fx.Core())
        {
            core.InboundEvents.AddRange(Enumerable.Range(0, InboundWebhookStore.MaxListed + 1).Select(i => new InboundEvent
            {
                DeliveryId = $"listed-{i}",
                Type = "media.added",
                Title = "Added: Sample Film",
                OccurredAt = _clock.GetUtcNow(),
                ReceivedAt = _clock.GetUtcNow(),
            }));
            await core.SaveChangesAsync();
        }
        using var scope = DbFixture.As(login);

        Assert.Equal(InboundWebhookStore.MaxListed, (await Store().ListAsync(InboundWebhookStore.MaxListed)).Count);
        var refused = await Assert.ThrowsAsync<ToolException>(() => Store().ListAsync(InboundWebhookStore.MaxListed + 1));
        Assert.Contains("between 1 and 100; 101 was given", refused.Message);
    }

    /// <summary>When two members issue the first values at once, one is told so and the other's values keep working.</summary>
    [DbFact]
    public async Task An_address_issued_at_the_same_time_is_refused()
    {
        var (login, _) = await SetUpAsync();
        await using (var core = fx.Core())
            await core.InboundWebhooks.ExecuteDeleteAsync();
        using var scope = DbFixture.As(login);
        InboundWebhookCredentials? winner = null;
        var racing = new InboundWebhookStore(
            fx.CoreAfter(async () => winner = await Store().IssueAsync(false)), new DocumentFiles(DocumentKey), _clock);

        var refused = await Assert.ThrowsAsync<ToolException>(() => racing.IssueAsync(false));

        Assert.Contains("issued a webhook address at the same time", refused.Message);
        Assert.Contains("Reload the setup screen", refused.Message);
        Assert.Equal(
            DeliveryStatus.Accepted,
            (await Store().DeliverAsync(winner!.Token, new(winner.SecretHeader, null, null), Event())).Status);
        await using var after = fx.Core();
        Assert.Equal(1, await after.InboundWebhooks.CountAsync());
    }

    /// <summary>When the same delivery arrives twice at once, the second to save is a duplicate and adds nothing.</summary>
    [DbFact]
    public async Task A_delivery_saved_at_the_same_time_is_a_duplicate()
    {
        var (_, credentials) = await SetUpAsync();
        var proof = new DeliveryProof(credentials.SecretHeader, null, null);
        DeliveryResult? first = null;
        var racing = new InboundWebhookStore(
            fx.CoreAfter(async () => first = await Store().DeliverAsync(credentials.Token, proof, Event())),
            new DocumentFiles(DocumentKey),
            _clock);

        var second = await racing.DeliverAsync(credentials.Token, proof, Event());

        Assert.Equal(DeliveryStatus.Accepted, first!.Status);
        Assert.Equal(DeliveryStatus.Duplicate, second.Status);
        Assert.Contains("already received", second.Message);
        Assert.Equal(1, await CountAsync());
    }

    /// <summary>Issuing again changes nothing unless replacement is asked for, and replacing stops the old values.</summary>
    [DbFact]
    public async Task Rotation_needs_replace_and_stops_the_old_values()
    {
        var (login, old) = await SetUpAsync();
        using var scope = DbFixture.As(login);

        Assert.Null(await Store().IssueAsync(false));
        Assert.Equal(DeliveryStatus.Accepted, (await Store().DeliverAsync(old.Token, new(old.SecretHeader, null, null), Event("a"))).Status);
        var next = (await Store().IssueAsync(true))!;

        Assert.Equal(DeliveryStatus.UnknownAddress, (await Store().DeliverAsync(old.Token, new(old.SecretHeader, null, null), Event("b"))).Status);
        Assert.Equal(DeliveryStatus.Unauthorized, (await Store().DeliverAsync(next.Token, new(old.SecretHeader, null, null), Event("b"))).Status);
        Assert.Equal(1, await CountAsync());
    }

    /// <summary>A login with no person in the household can neither read events nor issue an address.</summary>
    [DbFact]
    public async Task A_login_outside_the_household_is_refused()
    {
        await SetUpAsync();
        using var scope = DbFixture.As("stranger@example.test");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Store().ListAsync(10));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Store().IssueAsync(true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Store().StatusAsync());
        await Assert.ThrowsAsync<ToolException>(() => Store().ListAsync(0));
    }

    private sealed class Sink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }

    /// <summary>Over HTTP each outcome has its status, and no log line, however detailed, holds a token, a secret or a value the sender put in the body.</summary>
    [DbFact]
    public async Task Over_http_statuses_are_right_and_logs_hold_no_token()
    {
        var (_, credentials) = await SetUpAsync();
        var sink = new Sink();
        var logger = SerilogSetup.Protect(new LoggerConfiguration().MinimumLevel.Verbose()).WriteTo.Sink(sink).CreateLogger();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Host.UseSerilog(logger, dispose: true);
        builder.Services.AddAuthorization(o => o.AddPolicy(GatewayPolicy.KnownUser, p => p.RequireAuthenticatedUser()));
        builder.Services.AddAuthentication();
        builder.Services.AddSingleton(Store());
        await using var app = builder.Build();
        app.MapInboundWebhooks(new GatewayOptions { PublicUrl = "https://gateway.example.test" });
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        async Task<HttpStatusCode> Post(string token, byte[] body, string? secret)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, InboundWebhookStore.Path + token) { Content = new ByteArrayContent(body) };
            if (secret is not null)
                request.Headers.Add(InboundWebhookStore.SecretHeader, secret);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await Post(credentials.Token, Event(), credentials.SecretHeader));
        Assert.Equal(HttpStatusCode.OK, await Post(credentials.Token, Event(), credentials.SecretHeader));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(credentials.Token, Event(), "wrong"));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(credentials.Token, Event(type: "Synthetic-Private-Diagnosis"), credentials.SecretHeader));
        Assert.Equal(HttpStatusCode.NotFound, await Post("unknown-token-value", Event(), credentials.SecretHeader));
        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            await Post(credentials.Token, new byte[InboundWebhookStore.MaxBody + 1], credentials.SecretHeader));
        // A body sent without a length meets the same limit.
        using (var chunked = new HttpRequestMessage(HttpMethod.Post, InboundWebhookStore.Path + credentials.Token)
        {
            Content = new StreamContent(new MemoryStream(new byte[InboundWebhookStore.MaxBody + 1])),
        })
        {
            chunked.Headers.TransferEncodingChunked = true;
            using var response = await client.SendAsync(chunked);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Contains("larger than", await response.Content.ReadAsStringAsync());
        }
        await app.StopAsync();

        Assert.Equal(1, await CountAsync());
        var written = string.Join('\n', sink.Events.Select(e =>
            e.RenderMessage() + " " + string.Join(' ', e.Properties.Values) + " " + e.Exception));
        Assert.Contains("/api/webhooks/inbound/[token]", written);
        Assert.DoesNotContain(credentials.Token, written);
        Assert.DoesNotContain("unknown-token-value", written);
        Assert.DoesNotContain(credentials.SecretHeader, written);
        Assert.DoesNotContain(credentials.SigningSecret!, written);
        // The sender is told which value was refused, but the log keeps only the category.
        Assert.Contains("Webhook delivery refused with 400 (Invalid)", written);
        Assert.DoesNotContain("Synthetic-Private-Diagnosis", written);
    }
}

/// <summary>Who may issue or replace the address over HTTP, through the Gateway's real sign-in, CSRF and session checks.</summary>
public sealed class InboundWebhookAccessTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Route = "/api/v1/webhooks/inbound";

    private const string Issuer = "https://idp.test/";

    private const string Audience = "guardianeye-mcp";

    private static readonly SecurityKey TokenKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "synthetic-bearer" };

    internal sealed record Member(string Subject, string Login);

    // A person of this household whose login the Gateway also knows, with the given access.
    internal static Member NewMember(DbFixture fx)
    {
        var subject = "google-oauth2|svc-" + Guid.NewGuid().ToString("N")[..8];
        var member = new Member(subject, $"{Issuer}|{subject}");
        using var core = fx.Core();
        var person = new DataSubject { Kind = DataSubjectKind.Person, DisplayName = "Svc-" + subject[^8..] };
        core.DataSubjects.Add(person);
        core.PersonAccounts.Add(new PersonAccount { Login = member.Login, PersonId = person.Id });
        core.SaveChanges();
        return member;
    }

    private async Task<WebAppTests.Host> StartAsync(Member writer, Member reader)
    {
        await using (var core = fx.Core())
        {
            await core.InboundEvents.ExecuteDeleteAsync();
            await core.InboundWebhooks.ExecuteDeleteAsync();
        }
        GatewayOptions options = null!;
        return await WebAppTests.Host.StartAsync(
            configure: o =>
            {
                options = o;
                o.MobileClientIds = ["synthetic-phone"];
                o.MobileSessionClaim = "synthetic_sid";
                o.Users.Add(new() { Subject = writer.Login, Name = "Writer", Access = "write" });
                o.Users.Add(new() { Subject = reader.Login, Name = "Reader", Access = "read" });
            },
            services: services =>
            {
                services.AddSingleton(fx.Get<IDbContextFactory<CoreDbContext>>());
                services.AddSingleton(sp => new InboundWebhookStore(
                    sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
                    new DocumentFiles(null),
                    TimeProvider.System));
                TrustPhoneTokens(services);
            },
            map: app =>
            {
                app.UseMemberSessions(options);
                app.MapInboundWebhooks(options);
            });
    }

    /// <summary>Makes the host accept the tokens <see cref="Bearer">Bearer</see> signs.</summary>
    internal static void TrustPhoneTokens(IServiceCollection services) =>
        services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters.ValidIssuer = Issuer;
            o.TokenValidationParameters.ValidAudience = Audience;
            o.TokenValidationParameters.IssuerSigningKey = TokenKey;
        });

    internal static (string, string) Bearer(Member member, string client, string? session = "session-1", string scope = "guardianeye:read guardianeye:write")
    {
        var claims = new Dictionary<string, object> { ["sub"] = member.Subject, ["azp"] = client, ["scope"] = scope };
        if (session is not null)
            claims["synthetic_sid"] = session;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTime.UtcNow.AddMinutes(10),
            Claims = claims,
            SigningCredentials = new SigningCredentials(TokenKey, SecurityAlgorithms.RsaSha256),
        });
        return ("Authorization", "Bearer " + token);
    }

    private static async Task<HttpStatusCode> Issue(WebAppTests.Host host, bool replace, string? csrf, params (string, string)[] headers) =>
        (await host.Request(HttpMethod.Post, Route, new { replace }, csrf, headers)).StatusCode;

    private async Task<string?> StoredAsync()
    {
        await using var core = fx.Core();
        var row = await core.InboundWebhooks.AsNoTracking().SingleOrDefaultAsync();
        return row is null ? null : Convert.ToHexString(row.TokenHash);
    }

    /// <summary>A member signed in to the web or phone app with write access issues and replaces the values.</summary>
    [DbFact]
    public async Task A_current_member_session_issues_and_replaces()
    {
        var (writer, reader) = (NewMember(fx), NewMember(fx));
        await using var host = await StartAsync(writer, reader);

        var csrf = await host.SignIn(writer.Subject);
        Assert.Equal(HttpStatusCode.OK, await Issue(host, false, csrf));
        var first = await StoredAsync();
        Assert.NotNull(first);
        Assert.Equal(HttpStatusCode.Conflict, await Issue(host, false, csrf));
        Assert.Equal(first, await StoredAsync());

        host.Cookies.Clear();
        Assert.Equal(HttpStatusCode.OK, await Issue(host, true, null, Bearer(writer, "synthetic-phone")));
        Assert.NotEqual(first, await StoredAsync());
    }

    /// <summary>No other caller can issue the first values or replace existing ones.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Other_callers_cannot_issue_or_replace(bool issued)
    {
        var (writer, reader) = (NewMember(fx), NewMember(fx));
        await using var host = await StartAsync(writer, reader);
        if (issued)
            Assert.Equal(HttpStatusCode.OK, await Issue(host, false, null, Bearer(writer, "synthetic-phone")));
        var before = await StoredAsync();
        async Task Refused(HttpStatusCode expected, string? csrf, params (string, string)[] headers) =>
            Assert.Equal(expected, await Issue(host, issued, csrf, headers));

        await Refused(HttpStatusCode.Unauthorized, null);
        // An AI connector's token, even with write access.
        await Refused(HttpStatusCode.Forbidden, null, Bearer(writer, "synthetic-connector"));
        // Phones: a read-only member, a token without the write scope, no session claim and a revoked session.
        await Refused(HttpStatusCode.Forbidden, null, Bearer(reader, "synthetic-phone", "session-reader"));
        await Refused(HttpStatusCode.Forbidden, null, Bearer(writer, "synthetic-phone", "session-scope", "guardianeye:read"));
        await Refused(HttpStatusCode.Unauthorized, null, Bearer(writer, "synthetic-phone", session: null));
        var revoked = Bearer(writer, "synthetic-phone", "session-revoked");
        Assert.Equal(HttpStatusCode.OK, (await host.Request(HttpMethod.Get, Route, null, null, revoked)).StatusCode);
        await using (var core = fx.Core())
            await core.Database.ExecuteSqlAsync(
                $"""UPDATE mobile.session SET revoked_at=now() WHERE account_id IN (SELECT id FROM core.person_account WHERE login={writer.Login})""");
        await Refused(HttpStatusCode.Unauthorized, null, revoked);

        // Browsers: no CSRF proof, a wrong one, another site's request, and a read-only member with a right one.
        var csrf = await host.SignIn(writer.Subject);
        await Refused(HttpStatusCode.Forbidden, null);
        await Refused(HttpStatusCode.Forbidden, "not-the-token");
        await Refused(HttpStatusCode.Forbidden, csrf, ("Origin", "https://other.example.test"));
        await Refused(HttpStatusCode.Forbidden, csrf, ("Sec-Fetch-Site", "cross-site"));
        var readerCsrf = await host.SignIn(reader.Subject);
        await Refused(HttpStatusCode.Forbidden, readerCsrf);

        Assert.Equal(before, await StoredAsync());
    }
}
