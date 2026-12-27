using System.Buffers.Text;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Sailfold.Tests;

/// <summary>Web Push: the message coding and signature against their standards, and what the Gateway will post to.</summary>
public sealed class WebPushTests
{
    // RFC 8291 section 5 and appendix A: published example values, not secrets of this system.
    private const string Plain = "When I grow up, I want to be a watermelon";
    private const string SenderPublic =
        "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string SenderPrivate = "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw";
    private const string BrowserPublic =
        "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string AuthSecret = "BTBZMqHH6r4Tts7J_aSIgg";
    private const string Salt = "DGv6ra1nlYgDCS1FRnbzlw";
    private const string Expected =
        "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN";

    private static byte[] Bytes(string value) => Base64Url.DecodeFromChars(value);

    private static (VapidKey Key, ECDsa Signer) NewVapid()
    {
        var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = signer.ExportPkcs8PrivateKeyPem();
        var key = VapidKey.Load(
            Configuration(Guid.NewGuid().ToString()),
            _ => pem
        )!;
        return (key, signer);
    }

    private static IConfiguration Configuration(string? secretId) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?> { [VapidKey.SettingPath] = secretId }
            )
            .Build();

    /// <summary>The encryption reproduces the standard's example byte for byte.</summary>
    [Fact]
    public void Encryption_matches_the_rfc_8291_example()
    {
        var point = Bytes(SenderPublic);
        using var sender = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = Bytes(SenderPrivate),
                Q = new ECPoint { X = point[1..33], Y = point[33..] },
            }
        );

        var body = WebPushEncryption.Encrypt(
            Encoding.UTF8.GetBytes(Plain),
            Bytes(BrowserPublic),
            Bytes(AuthSecret),
            sender,
            Bytes(Salt)
        );

        Assert.Equal(Expected, Base64Url.EncodeToString(body));
    }

    /// <summary>The VAPID header carries an ES256 token for the push service's origin that the public key verifies.</summary>
    [Fact]
    public void Vapid_header_is_signed_for_the_push_service_origin()
    {
        var (vapid, signer) = NewVapid();
        var now = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var header = vapid.Authorization(
            new Uri("https://fcm.googleapis.com/fcm/send/synthetic"),
            "https://guardianeye.example.ts.net",
            now
        );

        var parts = header.Split(", ");
        Assert.Equal($"k={vapid.PublicKey}", parts[1]);
        var token = parts[0]["t=".Length..].Split('.');
        Assert.True(
            signer.VerifyData(
                Encoding.ASCII.GetBytes($"{token[0]}.{token[1]}"),
                Bytes(token[2]),
                HashAlgorithmName.SHA256
            )
        );
        Assert.Equal("ES256", JsonDocument.Parse(Bytes(token[0])).RootElement.GetProperty("alg").GetString());
        var claims = JsonDocument.Parse(Bytes(token[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.Equal("https://guardianeye.example.ts.net", claims.GetProperty("sub").GetString());
        Assert.InRange(claims.GetProperty("exp").GetInt64() - now.ToUnixTimeSeconds(), 1, 86400);
    }

    /// <summary>A missing setting turns browser push off; a bad one names the fix without repeating the secret.</summary>
    [Fact]
    public void Vapid_key_loading_names_the_setting_and_never_the_key()
    {
        Assert.Null(VapidKey.Load(Configuration(null), _ => throw new InvalidOperationException()));
        var badId = Assert.Throws<InvalidOperationException>(() =>
            VapidKey.Load(Configuration("not-an-id"), _ => null)
        );
        Assert.Contains(VapidKey.SettingPath, badId.Message);

        using var wrongCurve = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        foreach (var secret in new[] { "synthetic-not-a-key", wrongCurve.ExportPkcs8PrivateKeyPem(), null })
        {
            var error = Assert.Throws<InvalidOperationException>(() =>
                VapidKey.Load(Configuration(Guid.NewGuid().ToString()), _ => secret)
            );
            Assert.Contains("docs/notifications.md", error.Message);
            if (secret is not null)
                Assert.DoesNotContain(secret, error.Message);
        }
    }

    /// <summary>Only https addresses of the browser vendors' push services are posted to.</summary>
    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://wns2-ch1p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc", false)]
    [InlineData("https://user@fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://fcm.googleapis.com.attacker.example/abc", false)]
    [InlineData("https://attackerpush.apple.com/abc", false)]
    [InlineData("https://127.0.0.1/abc", false)]
    [InlineData("https://localhost/abc", false)]
    [InlineData("not a url", false)]
    [InlineData(null, false)]
    public void Endpoints_are_limited_to_push_services(string? endpoint, bool accepted) =>
        Assert.Equal(accepted, WebPushProvider.Endpoint(endpoint) is not null);

    private sealed class Service(HttpStatusCode status) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, byte[] Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken ct
        )
        {
            Requests.Add((request, await request.Content!.ReadAsByteArrayAsync(ct)));
            return new HttpResponseMessage(status);
        }
    }

    private static PushMessage Message(string endpoint = "https://fcm.googleapis.com/fcm/send/synthetic") =>
        new(
            PushDispatcher.WebPush,
            endpoint,
            "Care reminder",
            "Synthetic private label",
            "/activity/health/00000000-0000-0000-0000-000000000001",
            "00000000000000000000000000000001",
            BrowserPublic,
            AuthSecret
        );

    /// <summary>The request is encrypted and signed, and each push service answer maps to a ledger outcome.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Created, PushSendOutcome.Accepted)]
    [InlineData(HttpStatusCode.Gone, PushSendOutcome.TokenInvalid)]
    [InlineData(HttpStatusCode.NotFound, PushSendOutcome.TokenInvalid)]
    [InlineData(HttpStatusCode.Forbidden, PushSendOutcome.TransientFailure)]
    [InlineData(HttpStatusCode.TooManyRequests, PushSendOutcome.TransientFailure)]
    public async Task Provider_maps_push_service_answers(HttpStatusCode status, PushSendOutcome expected)
    {
        var (vapid, _) = NewVapid();
        var service = new Service(status);
        var provider = new WebPushProvider(
            new HttpClient(service),
            vapid,
            "https://guardianeye.example.ts.net",
            TimeProvider.System,
            NullLogger<WebPushProvider>.Instance
        );

        Assert.Equal(expected, await provider.SendAsync(Message(), default));

        var (request, body) = Assert.Single(service.Requests);
        Assert.Equal("vapid", request.Headers.Authorization!.Scheme);
        Assert.Equal("aes128gcm", Assert.Single(request.Content!.Headers.ContentEncoding));
        Assert.Equal("3600", Assert.Single(request.Headers.GetValues("TTL")));
        Assert.DoesNotContain("Synthetic private label", Encoding.UTF8.GetString(body));
    }

    /// <summary>An address outside the push services is never posted to, and each sender takes only its own devices.</summary>
    [Fact]
    public async Task Provider_refuses_other_addresses_and_providers()
    {
        var (vapid, _) = NewVapid();
        var service = new Service(HttpStatusCode.Created);
        var web = new WebPushProvider(
            new HttpClient(service),
            vapid,
            "https://guardianeye.example.ts.net",
            TimeProvider.System,
            NullLogger<WebPushProvider>.Instance
        );
        var both = new PushProviders([web]);

        Assert.Equal(PushSendOutcome.TokenInvalid, await both.SendAsync(Message("https://attacker.example/x"), default));
        Assert.False(both.Handles("fcm"));
        Assert.Equal(PushSendOutcome.TransientFailure, await both.SendAsync(Message() with { Provider = "fcm" }, default));
        Assert.Empty(service.Requests);
    }
}

/// <summary>Browser enrollment and dispatch: one per revision, sign-out, the 30-day limit and shared browsers.</summary>
public sealed class WebPushDispatchTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateTimeOffset Noon = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class Sender : IPushProvider
    {
        public List<PushMessage> Sent { get; } = [];
        public PushSendOutcome Outcome { get; set; } = PushSendOutcome.Accepted;

        public bool Handles(string provider) => provider == PushDispatcher.WebPush;

        public Task<PushSendOutcome> SendAsync(PushMessage message, CancellationToken ct)
        {
            if (Outcome == PushSendOutcome.Accepted)
                Sent.Add(message);
            return Task.FromResult(Outcome);
        }
    }

    private sealed record Member(Guid Id, string Login, BrowserSession Session);

    private static WebPushSubscription Browser(bool enable = true, string? endpoint = null) =>
        new(
            endpoint ?? $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}",
            new WebPushKeys("synthetic-p256dh", "synthetic-auth"),
            enable
        );

    private async Task<BrowserSession> SignIn(string login)
    {
        var parts = login.Split('|', 2);
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new("iss", parts[0]), new("sub", parts[1]), new(BrowserSession.IdClaim, Guid.NewGuid().ToString())],
                "test"
            )
        );
        await using var db = fx.Core();
        return (await BrowserSession.CheckAsync(db, principal, default))!;
    }

    private async Task<Member> NewMember()
    {
        var person = fx.NewPerson();
        var session = await SignIn(person.Login);
        await using var db = fx.Core();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO core.activity_notification_preference ("AccountId","PersonId","HouseholdId","CareReminders","TimeZone")
            VALUES ({session.AccountId},{session.PersonId},{fx.HouseholdId},true,'UTC')
            """
        );
        return new(person.Id, person.Login, session);
    }

    private async Task<bool?> Save(BrowserSession session, WebPushSubscription subscription, DateTimeOffset now)
    {
        await using var db = fx.Core();
        return await WebPushEndpoints.SaveAsync(db, session, subscription, now, default);
    }

    private async Task<Guid> Reminder(Guid personId) =>
        (
            await fx.Get<CareReminderService>()
                .EnsureAsync(
                    new(
                        fx.HouseholdId,
                        personId,
                        "health",
                        $"synthetic-web-push-{Guid.NewGuid():N}",
                        "review",
                        "Synthetic checkup",
                        new DateOnly(2030, 1, 2)
                    )
                )
        ).Id;

    private PushDispatcher Dispatcher(Sender sender, Func<string, bool>? allowed = null) =>
        new(fx.Get<IDbContextFactory<CoreDbContext>>(), sender, allowed);

    /// <summary>An enrolled browser gets one notification per revision, after its web session is gone too.</summary>
    [DbFact]
    public async Task A_browser_is_notified_once_per_revision()
    {
        var member = await NewMember();
        var browser = Browser();
        Assert.True(await Save(member.Session, browser, Noon.AddDays(-2)));
        Assert.True(await Save(member.Session, browser, Noon.AddDays(-2)));
        var reminder = await Reminder(member.Id);
        var sender = new Sender();
        var dispatcher = Dispatcher(sender);

        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder, Noon)).Sent);
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder, Noon)).Duplicates);
        var sent = Assert.Single(sender.Sent);
        Assert.Equal(browser.Endpoint, sent.Token);
        Assert.Equal("synthetic-p256dh", sent.P256dh);
        Assert.Equal($"/activity/health/{reminder}", sent.DeepLink);

        await Task.Delay(20);
        await fx.Get<CareReminderService>().SetDueDateAsync("health", reminder, new DateOnly(2031, 3, 4));
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder, Noon)).Sent);
    }

    /// <summary>Delivery stops 30 days after the last sign-in and resumes when the member signs in there again.</summary>
    [DbFact]
    public async Task Delivery_stops_thirty_days_after_the_last_sign_in()
    {
        var member = await NewMember();
        var browser = Browser();
        await Save(member.Session, browser, Noon - PushDispatcher.BrowserSignInLifetime - TimeSpan.FromMinutes(1));
        var reminder = await Reminder(member.Id);
        var sender = new Sender();
        var dispatcher = Dispatcher(sender);

        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder, Noon)).NoDevice);
        Assert.True(await Save(await SignIn(member.Login), browser with { Enable = false }, Noon));
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder, Noon)).Sent);
    }

    /// <summary>A login no longer in Gateway:Users, a dead subscription and a signed-out browser receive nothing.</summary>
    [DbFact]
    public async Task Revocation_dead_subscriptions_and_sign_out_stop_delivery()
    {
        var member = await NewMember();
        var browser = Browser();
        await Save(member.Session, browser, Noon);
        var sender = new Sender();

        Assert.Equal(1, (await Dispatcher(sender, _ => false).DispatchAsync(await Reminder(member.Id), Noon)).NoDevice);

        sender.Outcome = PushSendOutcome.TokenInvalid;
        await Dispatcher(sender).DispatchAsync(await Reminder(member.Id), Noon);
        sender.Outcome = PushSendOutcome.Accepted;
        // The dead row is gone, so a sign-in does not revive it.
        Assert.False(await Save(member.Session, browser with { Enable = false }, Noon));

        var session = await SignIn(member.Login);
        await Save(session, Browser(), Noon);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity([new(BrowserSession.IdClaim, session.Id.ToString())], "test")
            ),
            RequestServices = fx.Services!,
        };
        await WebPushEndpoints.ForgetSessionAsync(context);
        Assert.Equal(1, (await Dispatcher(sender).DispatchAsync(await Reminder(member.Id), Noon)).NoDevice);
        Assert.Empty(sender.Sent);
    }

    /// <summary>A second member signing in on a shared browser takes its subscription from the first.</summary>
    [DbFact]
    public async Task A_second_account_in_one_browser_ends_the_first_ones_delivery()
    {
        var first = await NewMember();
        var second = await NewMember();
        var browser = Browser();
        await Save(first.Session, browser, Noon);

        // Without the browser's keys the address alone removes nothing and cannot be taken over.
        var guessed = browser with { Keys = new("other-p256dh", "other-auth") };
        Assert.Null(await Save(second.Session, guessed, Noon));
        // The second member's sign-in, without choosing notifications, ends the first one's on this browser.
        Assert.False(await Save(second.Session, browser with { Enable = false }, Noon));

        var sender = new Sender();
        var dispatcher = Dispatcher(sender);
        Assert.Equal(1, (await dispatcher.DispatchAsync(await Reminder(first.Id), Noon)).NoDevice);

        Assert.True(await Save(second.Session, browser, Noon));
        Assert.Equal(1, (await dispatcher.DispatchAsync(await Reminder(second.Id), Noon)).Sent);
    }
}
