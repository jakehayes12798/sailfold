using System.Reflection;
using ModelContextProtocol.Server;
using Microsoft.Extensions.Configuration;
using System.Net;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Mail;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Tests;

/// <summary>Finishes a link the way the requester's own signed-in browser does, for tests about what happens after that check.</summary>
internal static class RequesterLinkExtensions
{
    public static Task<HealthCallbackResult> CompleteAsync(this HealthSystemSignIn signIn, string? state, string? code, string? error) =>
        signIn.CompleteAsync(state, code, error, signIn.Find(state)?.CallerPersonId);

    public static Task<PlaidCallbackResult> CompleteAsync(
        this PlaidWebLink link,
        string? state,
        string? publicToken,
        string? institutionName,
        IReadOnlyList<LinkedAccountInfo?>? accounts
    ) => link.CompleteAsync(state, publicToken, institutionName, accounts, link.Find(state)?.CallerPersonId);

    public static async Task<(bool Connected, string Message)> CompleteAsync(
        this MailboxService mailboxes,
        string? state,
        string? code,
        string? error
    ) => await mailboxes.CompleteAsync(state, code, error, (await mailboxes.ConsentAsync(state))?.PersonId);
}

/// <summary>The cookie that marks which browser may finish a link when a provider returns to the Gateway.</summary>
public sealed class RequesterBindingTests
{
    private static string Issue(string flow, string state, Guid person)
    {
        var context = new DefaultHttpContext();
        RequesterSession.Bind(context, flow, state, person);
        var cookie = context.Response.Headers.SetCookie.ToString();
        foreach (var attribute in new[] { "secure", "httponly", "samesite=lax", "path=/", "max-age=600" })
            Assert.Contains(attribute, cookie, StringComparison.OrdinalIgnoreCase);
        return cookie.Split(';')[0];
    }

    private static Guid? Read(string? cookie, string flow, string? state)
    {
        var context = new DefaultHttpContext();
        if (cookie is not null)
            context.Request.Headers.Cookie = cookie;
        return RequesterSession.Bound(context, flow, state);
    }

    [Fact]
    public void A_mark_is_good_only_for_its_own_link_kind_and_person()
    {
        var person = Guid.NewGuid();
        var cookie = Issue("health", "synthetic-state", person);

        Assert.Equal(person, Read(cookie, "health", "synthetic-state"));
        Assert.Null(Read(null, "health", "synthetic-state"));
        Assert.Null(Read(cookie, "health", "another-state"));
        Assert.Null(Read(cookie, "google", "synthetic-state"));
        Assert.Null(Read(cookie, "health", null));
        Assert.Null(Read(cookie.Replace(person.ToString("N"), Guid.NewGuid().ToString("N")), "health", "synthetic-state"));
        Assert.Null(Read(cookie.Split('=')[0] + "=garbage", "health", "synthetic-state"));
    }

    [Fact]
    public void Two_links_of_one_kind_open_in_one_browser_are_both_still_good()
    {
        var person = Guid.NewGuid();
        var both = Issue("health", "first-state", person) + "; " + Issue("health", "second-state", person);

        Assert.Equal(person, Read(both, "health", "first-state"));
        Assert.Equal(person, Read(both, "health", "second-state"));
    }

    [Theory]
    [InlineData("start_plaid_link", typeof(Sailfold.Lens.Finance.Tools.FinanceTools))]
    [InlineData("start_credit_report_import", typeof(Sailfold.Lens.Finance.Tools.FinanceTools))]
    [InlineData("start_health_connection", typeof(Sailfold.Lens.Health.Tools.HealthTools))]
    [InlineData("start_mailbox_connection", typeof(MailTools))]
    public void Without_web_sign_in_a_tool_that_makes_a_link_is_refused(string tool, Type owner)
    {
        // The name is checked against the real tool, so a rename cannot silently lift the refusal.
        Assert.Contains(
            owner.GetMethods(),
            m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name == tool
        );
        Assert.Contains("Gateway:Web:ClientId", GatewayToolFilters.LinkRefusal(tool, webSignIn: false));
        Assert.Null(GatewayToolFilters.LinkRefusal(tool, webSignIn: true));
        Assert.Null(GatewayToolFilters.LinkRefusal("list_mailboxes", webSignIn: false));
    }

    [Fact]
    public void A_provider_address_on_another_host_is_reported_by_setting_name()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sailfold:Plaid:PublicUrl"] = "https://SAILFOLD.example.ts.net:8443",
                ["Sailfold:Google:RedirectUri"] = "https://other.example.ts.net/google/callback",
            })
            .Build();

        var problem = Assert.Single(RequesterSession.OtherHostProblems("https://sailfold.example.ts.net", config));

        Assert.StartsWith("Sailfold:Google:RedirectUri is on host 'other.example.ts.net'", problem);
    }
}

/// <summary>Two household members with web sign-ins, for tests that open a link in a browser over HTTP.</summary>
internal sealed record SignedInPeople(
    DbFixture Fx,
    (Guid Id, string Login, string Name) Requester,
    string RequesterSubject,
    string OtherSubject
)
{
    public static async Task<SignedInPeople> CreateAsync(DbFixture fx)
    {
        var requester = fx.NewPerson();
        var other = fx.NewPerson();
        // Web sign-in is Google only, so the accounts are linked under the logins the synthetic provider issues.
        var alex = "google-oauth2|" + Guid.NewGuid().ToString("N");
        var sam = "google-oauth2|" + Guid.NewGuid().ToString("N");
        await using var core = fx.Core();
        foreach (var (person, subject) in new[] { (requester.Id, alex), (other.Id, sam) })
            core.PersonAccounts.Add(new PersonAccount { PersonId = person, Login = "https://idp.test/|" + subject });
        await core.SaveChangesAsync();
        return new(fx, requester, alex, sam);
    }

    public Task<WebAppTests.Host> HostAsync(Action<IServiceCollection> services, Action<WebApplication> map) =>
        WebAppTests.Host.StartAsync(
            configure: o => o.Users =
            [
                new() { Subject = "https://idp.test/|" + RequesterSubject, Name = "Alex", Access = "write" },
                new() { Subject = "https://idp.test/|" + OtherSubject, Name = "Sam", Access = "write" },
            ],
            services: s =>
            {
                services(s);
                s.AddSingleton(Fx.Get<IDbContextFactory<CoreDbContext>>());
            },
            map: map
        );

    /// <summary>Signed out, signed in as someone else and posted from another site are refused; the requester goes on.</summary>
    public async Task AssertOnlyRequesterContinuesAsync(WebAppTests.Host host, string route, string state, string secret)
    {
        async Task Refused(params (string, string)[] headers)
        {
            var response = await host.Request(HttpMethod.Post, route, Form(state), null, headers);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.DoesNotContain(secret, await response.Content.ReadAsStringAsync());
        }

        var opened = await host.Send(HttpMethod.Get, route + "?state=" + state);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.DoesNotContain(secret, await opened.Content.ReadAsStringAsync());
        await Refused();
        await host.SignIn(OtherSubject);
        await Refused();
        await host.SignIn(RequesterSubject);
        await Refused(("Sec-Fetch-Site", "cross-site"));
        var allowed = await host.Post(route, Form(state));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains(secret, WebUtility.HtmlDecode(await allowed.Content.ReadAsStringAsync()));
    }

    public static FormUrlEncodedContent Form(string state) => new([new("state", state)]);
}

/// <summary>A link opened in a browser over HTTP, with real web sessions and a real database. The pages are the mailbox ones.</summary>
public sealed class RequesterLinkPageTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Public = "https://sailfold.example.ts.net";

    /// <summary>The bank page opens Plaid only for the requester's own session.</summary>
    [DbFact]
    public async Task The_bank_page_opens_only_for_the_requesters_own_session()
    {
        var people = await SignedInPeople.CreateAsync(fx);
        var plaid = fx.Get<PlaidWebLink>();
        await using var host = await people.HostAsync(
            services: services => services.AddSingleton(plaid),
            map: app => app.MapPlaidLinkPage()
        );
        string url;
        using (DbFixture.As(people.Requester.Login))
            url = (await plaid.StartAsync("me", null)).Url;
        var state = Uri.UnescapeDataString(url.Split("state=")[1]);

        await people.AssertOnlyRequesterContinuesAsync(host, "/plaid/link", state, plaid.LinkTokenFor(state)!);
    }

    /// <summary>The credit report endpoints name the recipient, read an upload and save only for the requester's own session.</summary>
    [DbFact]
    public async Task A_credit_report_is_read_only_from_the_requesters_own_session()
    {
        var people = await SignedInPeople.CreateAsync(fx);
        var flow = fx.Get<CreditReportImportFlow>();
        await using var host = await people.HostAsync(
            services: services => services.AddSingleton(flow),
            map: app => app.MapCreditReportImport()
        );
        string url;
        using (DbFixture.As(people.Requester.Login))
            url = (await flow.StartAsync("me")).Url;
        var state = url.Split("#state=")[1];
        Task<HttpResponseMessage> Recipient(params (string, string)[] headers) =>
            host.Request(HttpMethod.Post, "/finance/credit-report/recipient", SignedInPeople.Form(state), null, headers);
        async Task Refused(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain(people.Requester.Name, await response.Content.ReadAsStringAsync());
        }

        await Refused(await Recipient());
        await host.SignIn(people.OtherSubject);
        await Refused(await Recipient());
        await host.SignIn(people.RequesterSubject);
        await Refused(await Recipient(("Sec-Fetch-Site", "cross-site")));
        var allowed = await Recipient();
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains(people.Requester.Name, await allowed.Content.ReadAsStringAsync());
    }

    /// <summary>Only the requester's session is given the provider's address, and only their browser can finish.</summary>
    [DbFact]
    public async Task A_link_is_finished_only_from_the_requesters_web_session()
    {
        var people = await SignedInPeople.CreateAsync(fx);
        var (requester, alex, sam) = (people.Requester, people.RequesterSubject, people.OtherSubject);
        var secrets = new FakeSecrets();
        var mailboxes = new MailboxService(
            new GoogleMailOptions
            {
                ClientIdSecretId = "client-id",
                ClientSecretId = "client-secret",
                TokenProjectId = "test-project",
                RedirectUri = Public + "/google/callback",
            },
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            secrets,
            new GoogleOAuth(new HttpClient(new FakeGoogle())),
            new FakeGmail(),
            TimeProvider.System
        );
        await using var host = await people.HostAsync(
            services: services => services.AddSingleton(mailboxes),
            map: app => app.MapMailboxPages()
        );
        string url;
        using (DbFixture.As(requester.Login))
            url = (await mailboxes.StartAsync("m-" + Guid.NewGuid().ToString("N")[..12], shared: false)).Url;
        var state = url.Split("state=")[1];
        Task<HttpResponseMessage> Continue() =>
            host.Post("/google/connect", new FormUrlEncodedContent([new("state", state)]));

        var opened = await host.Send(HttpMethod.Get, "/google/connect?state=" + state);
        Assert.DoesNotContain("accounts.google.com", await opened.Content.ReadAsStringAsync());

        foreach (var signedInAs in new[] { null, sam })
        {
            if (signedInAs is not null)
                await host.SignIn(signedInAs);
            var refused = await Continue();
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.DoesNotContain("accounts.google.com", await refused.Content.ReadAsStringAsync());
        }

        Assert.DoesNotContain(host.Cookies.Keys, k => k.StartsWith("__Host-sailfold-link-", StringComparison.Ordinal));

        await host.SignIn(alex);
        var allowed = await Continue();
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains("accounts.google.com", await allowed.Content.ReadAsStringAsync());
        var mark = allowed.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-sailfold-link-google-", StringComparison.Ordinal));
        var (name, value) = (mark.Split('=')[0], mark.Split(';')[0].Split('=', 2)[1]);
        // A provider's return carries only the Lax mark, never the Strict session cookie.
        host.Cookies.Clear();
        host.Cookies[name] = value;
        var finished = await host.Send(HttpMethod.Get, "/google/callback?code=synthetic-code&state=" + state);
        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);
        Assert.Contains("mailbox is connected", await finished.Content.ReadAsStringAsync());
    }
}
