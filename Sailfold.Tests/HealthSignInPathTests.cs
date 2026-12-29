using System.Net;
using System.Net.Sockets;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>
/// The host and chat sign-ins against a system that signs in on a separate host and advertises only some scopes. The server, the
/// browser and Secrets Manager are stubbed; fixtures are synthetic.
/// </summary>
public partial class HealthSystemSignInTests
{
    private const string LoginHost = "https://login.example.org";

    private static readonly string[] Advertised =
    [
        "openid",
        "patient/Patient.read",
        "patient/MedicationRequest.read",
        "offline_access",
    ];

    /// <summary>Discovery names the separate sign-in host, and every request is recorded.</summary>
    private sealed class SplitHost : HttpMessageHandler
    {
        private readonly string _patient = "pat-" + Guid.NewGuid().ToString("N");

        public List<Dictionary<string, string>> TokenRequests { get; } = [];

        public List<string> Searches { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken ct
        )
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/.well-known/smart-configuration"))
                return Json(
                    $$"""{"authorization_endpoint":"{{LoginHost}}/auth","token_endpoint":"{{LoginHost}}/token","scopes_supported":["{{string.Join("\",\"", Advertised)}}"]}"""
                );
            if (uri.AbsoluteUri == LoginHost + "/token")
            {
                TokenRequests.Add(Query("?" + await request.Content!.ReadAsStringAsync(ct)));
                return Granted(_patient);
            }
            var search = uri.AbsolutePath.Split('/')[^1];
            Searches.Add(search);
            return Json(
                search == "MedicationRequest"
                    ? """{"resourceType":"Bundle","entry":[{"resource":{"resourceType":"MedicationRequest","id":"m-PATIENT","status":"active","intent":"order","medicationCodeableConcept":{"text":"Amlodipine 5 MG"},"authoredOn":"2024-01-01"}}]}""".Replace("PATIENT", _patient)
                    : """{"resourceType":"Bundle","entry":[]}"""
            );
        }
    }

    /// <summary>Stands in for the person's browser: records the sign-in address and returns to the local callback as the portal would.</summary>
    private sealed class Browser(int port)
    {
        private Task<string>? _returned;

        public int Port => port;

        public string? Url { get; private set; }

        public void Open(string url)
        {
            Url = url;
            var state = Query(url)["state"];
            _returned = Task.Run(async () =>
            {
                using var client = new HttpClient();
                return await client.GetStringAsync(
                    $"http://localhost:{port}/callback?state={state}&code=synthetic-code"
                );
            });
        }

        public static Browser OnFreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var free = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return new Browser(free);
        }
    }

    private static HealthSystemOptions SplitHostOptions(bool publicClient) =>
        new()
        {
            ClientId = "shared-client",
            ClientSecretId = "shared-secret-id",
            RedirectUri = Redirect,
            TokenProjectId = "proj",
            Systems = new()
            {
                ["example-health"] = new HealthSystemDefinition
                {
                    Name = "Example Health",
                    FhirBase = Base,
                    ClientId = "own-client",
                    ClientSecretId = "own-secret-id",
                    PublicClient = publicClient,
                    TrustedAuthorizationHost = "login.example.org",
                },
            },
        };

    private static Task<string?> ReadSyntheticSecret(string? id, string what, CancellationToken ct) =>
        Task.FromResult<string?>("value-of-" + id);

    private HealthSystemConnector SignInConnector(MemoryStore tokens) =>
        new(fx.Get<IDbContextFactory<HealthDbContext>>(), fx.Get<HealthImporter>(), tokens);

    private static void AssertClient(Dictionary<string, string> sent, bool publicClient)
    {
        Assert.Equal("own-client", sent["client_id"]);
        Assert.Equal(
            publicClient ? null : "value-of-own-secret-id",
            sent.GetValueOrDefault("client_secret")
        );
    }

    private static void AssertAuthorizeUrl(string url, bool offlineAccess)
    {
        Assert.StartsWith(LoginHost + "/auth?", url);
        var q = Query(url);
        Assert.Equal("own-client", q["client_id"]);
        Assert.Equal(
            Advertised.Where(s => offlineAccess || s != "offline_access").Order(),
            q["scope"].Split(' ').Order()
        );
    }

    /// <summary>The saved connection keeps the system's client settings, and a later refresh uses them.</summary>
    private async Task AssertConnectionKeepsSettings(
        HealthSystemConnector connector,
        SplitHost server,
        Guid person,
        bool publicClient
    )
    {
        HealthConnection saved;
        await using (var db = fx.Health())
            saved = await db.HealthConnections.AsNoTracking().SingleAsync(c => c.SubjectId == person);
        Assert.Equal("own-client", saved.ClientId);
        Assert.Equal(publicClient, saved.PublicClient);
        Assert.Equal("login.example.org", saved.TrustedAuthorizationHost);
        Assert.Equal(publicClient ? null : "own-secret-id", saved.ClientSecretId);
        // Only what the server advertises is searched.
        Assert.Equal(["MedicationRequest"], server.Searches.Distinct());

        var results = await connector.SyncAllAsync(
            new HttpClient(server),
            "shared-client",
            null,
            default,
            (id, ct) => ReadSyntheticSecret(id, "secret", ct)
        );

        var mine = Assert.Single(results, r => r.ConnectionId == saved.Id);
        Assert.True(mine.Succeeded, mine.Message);
        var refresh = server.TokenRequests.Last();
        Assert.Equal("refresh_token", refresh["grant_type"]);
        AssertClient(refresh, publicClient);
    }

    /// <summary><c>--health-connect</c> signs in with the configured system's client, sign-in host and advertised scopes.</summary>
    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_connect_uses_the_configured_systems_settings(bool publicClient)
    {
        await using (var db = fx.Health())
            await db.HealthConnections.ExecuteDeleteAsync();
        var person = fx.NewPerson().Id;
        var provider = await NewProvider();
        var server = new SplitHost();
        var connector = SignInConnector(new MemoryStore());
        var browser = Browser.OnFreePort();

        await HealthHostSignIn.ConnectAsync(
            SplitHostOptions(publicClient),
            connector,
            new HttpClient(server),
            Base,
            null,
            ReadSyntheticSecret,
            browser.Port,
            _ => { },
            person,
            provider,
            default,
            browser.Open
        );

        AssertAuthorizeUrl(browser.Url!, offlineAccess: true);
        Assert.Equal(Redirect, Query(browser.Url!)["redirect_uri"]);
        AssertClient(Assert.Single(server.TokenRequests), publicClient);
        await AssertConnectionKeepsSettings(connector, server, person, publicClient);
    }

    /// <summary><c>--health-sync</c> signs in with the same settings and asks for no refresh token.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_one_off_sync_uses_the_configured_systems_settings(bool publicClient)
    {
        var server = new SplitHost();
        var browser = Browser.OnFreePort();

        var fetched = await HealthHostSignIn.ReadOnceAsync(
            SplitHostOptions(publicClient),
            null,
            new HttpClient(server),
            Base,
            ReadSyntheticSecret,
            browser.Port,
            _ => { },
            false,
            default,
            browser.Open
        );

        AssertAuthorizeUrl(browser.Url!, offlineAccess: false);
        AssertClient(Assert.Single(server.TokenRequests), publicClient);
        Assert.Equal(["MedicationRequest"], server.Searches.Distinct());
        Assert.NotEmpty(fetched.Resources);
    }

    /// <summary>A public client never sends a secret, even when the caller supplies one.</summary>
    [DbFact]
    public async Task A_public_client_connect_drops_a_supplied_secret()
    {
        var person = fx.NewPerson().Id;
        var provider = await NewProvider();
        var server = new SplitHost();
        var browser = Browser.OnFreePort();

        await SignInConnector(new MemoryStore()).ConnectAsync(
            new HttpClient(server),
            Base,
            "own-client",
            "must-not-be-sent",
            browser.Port,
            _ => { },
            person,
            provider,
            default,
            publicClient: true,
            trustedAuthorizationHost: "login.example.org",
            openBrowser: browser.Open
        );

        Assert.DoesNotContain("client_secret", Assert.Single(server.TokenRequests).Keys);
    }

    /// <summary>The chat sign-in, from the link to the portal's return and a later refresh, uses the same settings.</summary>
    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_chat_sign_in_uses_the_configured_systems_settings(bool publicClient)
    {
        await using (var db = fx.Health())
            await db.HealthConnections.ExecuteDeleteAsync();
        var (person, login, _) = fx.NewPerson();
        var provider = await NewProvider();
        var server = new SplitHost();
        var connector = SignInConnector(new MemoryStore());
        var web = new HealthSystemSignIn(
            SplitHostOptions(publicClient),
            new HealthSignInStore(),
            fx.Get<AccessService>(),
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            connector,
            new HttpClient(server),
            ReadSyntheticSecret,
            new HealthSyncGate("Global\\Sailfold.Tests." + Guid.NewGuid().ToString("N"))
        );
        string state;
        using (DbFixture.As(login))
            state = Query(
                (await web.StartAsync("me", provider.Name, "example-health")).Url
            )["state"];
        AssertAuthorizeUrl(web.Find(state)!.AuthorizeUrl, offlineAccess: true);

        var result = await web.CompleteAsync(state, "synthetic-code", null);

        Assert.Equal(HealthCallbackKind.Connected, result.Kind);
        AssertClient(Assert.Single(server.TokenRequests), publicClient);
        await AssertConnectionKeepsSettings(connector, server, person, publicClient);
    }
}
