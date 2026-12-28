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
        Assert.Null(Read("__Host-sailfold-link-health=garbage", "health", "synthetic-state"));
    }
}

/// <summary>A link opened in a browser over HTTP, with real web sessions and a real database. The pages are the mailbox ones.</summary>
public sealed class RequesterLinkPageTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Public = "https://sailfold.example.ts.net";

    /// <summary>Only the requester's session is given the provider's address, and only their browser can finish.</summary>
    [DbFact]
    public async Task A_link_is_finished_only_from_the_requesters_web_session()
    {
        var requester = fx.NewPerson();
        var other = fx.NewPerson();
        // Web sign-in is Google only, so the accounts are linked under the logins the synthetic provider issues.
        var alex = "google-oauth2|" + Guid.NewGuid().ToString("N");
        var sam = "google-oauth2|" + Guid.NewGuid().ToString("N");
        await using (var core = fx.Core())
        {
            foreach (var (person, subject) in new[] { (requester.Id, alex), (other.Id, sam) })
                core.PersonAccounts.Add(new PersonAccount { PersonId = person, Login = "https://idp.test/|" + subject });
            await core.SaveChangesAsync();
        }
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
        await using var host = await WebAppTests.Host.StartAsync(
            configure: o => o.Users =
            [
                new() { Subject = "https://idp.test/|" + alex, Name = "Alex", Access = "write" },
                new() { Subject = "https://idp.test/|" + sam, Name = "Sam", Access = "write" },
            ],
            services: s =>
            {
                s.AddSingleton(mailboxes);
                s.AddSingleton(fx.Get<IDbContextFactory<CoreDbContext>>());
            },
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
        var mark = allowed.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-sailfold-link-google=", StringComparison.Ordinal));
        var (name, value) = (mark.Split('=')[0], mark.Split(';')[0].Split('=', 2)[1]);
        // A provider's return carries only the Lax mark, never the Strict session cookie.
        host.Cookies.Clear();
        host.Cookies[name] = value;
        var finished = await host.Send(HttpMethod.Get, "/google/callback?code=synthetic-code&state=" + state);
        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);
        Assert.Contains("mailbox is connected", await finished.Content.ReadAsStringAsync());
    }
}
