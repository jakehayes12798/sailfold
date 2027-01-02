using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Health.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>
/// What a signed-in browser may use: the activity and approval tools (#485) and reminder checks (#497), under the same rules as a
/// phone.
/// </summary>
public sealed class BrowserSessionTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static DefaultHttpContext Browser(Guid account, Guid person)
    {
        var context = new DefaultHttpContext();
        context.Features.Set(new BrowserSession(account, person, Guid.NewGuid()));
        return context;
    }

    private static ClaimsPrincipal Principal(string login, string? id)
    {
        var parts = login.Split('|', 2);
        var identity = new ClaimsIdentity([new Claim("iss", parts[0]), new Claim("sub", parts[1])], "test");
        if (id is not null)
            identity.AddClaim(new Claim(BrowserSession.IdClaim, id));
        return new ClaimsPrincipal(identity);
    }

    private ConfirmedActionTools Actions(IHttpContextAccessor http) =>
        new(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            http,
            TimeProvider.System,
            NullLogger<ConfirmedActionTools>.Instance
        );

    private static string[] Names(Type type) =>
        [.. type.GetMethods().Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name).OfType<string>()];

    /// <summary>
    /// A browser gets the activity, approval and reminder monitor tools, none that need a phone, and no direct way around an approval.
    /// </summary>
    [Fact]
    public void A_browser_gets_member_tools_but_no_phone_tools()
    {
        var browser = Browser(Guid.NewGuid(), Guid.NewGuid());
        Assert.All(
            Names(typeof(ActivityTools)).Concat(Names(typeof(ConfirmedActionTools))).Concat(Names(typeof(MonitorTools))),
            name => Assert.True(SessionToolFilter.Available(browser, name), name)
        );
        Assert.All(
            Names(typeof(MobileDevices))
                .Concat(Names(typeof(PushTools)))
                .Concat(Names(typeof(HostedPetAskTools))),
            name => Assert.False(SessionToolFilter.Available(browser, name), name)
        );
        foreach (var tool in new[] { "revoke_health_share", "disconnect_bank_connection", "delete_credit_report", "delete_health_data", "disconnect_health_connection" })
        {
            Assert.False(ConfirmedActionTools.DirectCallAllowed(browser, tool), tool);
            Assert.True(ConfirmedActionTools.DirectCallAllowed(new DefaultHttpContext(), tool), tool);
        }
    }

    /// <summary>A web session is the linked person's, and nobody's when the login is linked to no one.</summary>
    [DbFact]
    public async Task A_web_session_is_linked_only_through_the_persons_login()
    {
        var person = fx.NewPerson();
        var id = Guid.NewGuid();
        await using var db = fx.Core();

        var session = await BrowserSession.CheckAsync(db, Principal(person.Login, id.ToString()), default);

        Assert.Equal((person.Id, id), (session!.PersonId, session.Id));
        Assert.Null(await BrowserSession.CheckAsync(db, Principal(person.Login, null), default));
        Assert.Null(
            await BrowserSession.CheckAsync(db, Principal("https://test.example/|test|nobody", id.ToString()), default)
        );
    }

    /// <summary>An AI connector's bearer token has no member session: it is not offered the monitor and the tools refuse it.</summary>
    [DbFact]
    public async Task An_assistant_cannot_list_or_call_the_reminder_monitor()
    {
        var person = fx.NewPerson();
        var assistant = new DefaultHttpContext();
        var monitor = Monitor(new HttpContextAccessor { HttpContext = assistant });
        using var scope = DbFixture.As(person.Login);

        Assert.All(Names(typeof(MonitorTools)), name => Assert.False(SessionToolFilter.Available(assistant, name), name));
        await Assert.ThrowsAsync<McpException>(() => monitor.Inspect(default));
        await Assert.ThrowsAsync<McpException>(() => monitor.Change("daily", Guid.Empty, default));
        await Assert.ThrowsAsync<McpException>(() => monitor.Check(default));
    }

    /// <summary>
    /// A schedule approved in a browser is the member's on their phone too, records who approved it and when, pauses through
    /// prepare and confirm, and stays invisible to another member.
    /// </summary>
    [DbFact]
    public async Task A_browser_approves_runs_and_pauses_the_members_own_checks()
    {
        var person = fx.NewPerson();
        var other = fx.NewPerson();
        await using var db = fx.Core();
        var account = (await db.PersonAccounts.SingleAsync(a => a.PersonId == person.Id)).Id;
        var otherAccount = (await db.PersonAccounts.SingleAsync(a => a.PersonId == other.Id)).Id;
        var browser = Browser(account, person.Id);
        var session = browser.Features.Get<BrowserSession>()!;
        var phone = new DefaultHttpContext();
        phone.Features.Set(new MobileSession(account, person.Id, Guid.NewGuid()));
        // Every HttpContextAccessor shares one ambient context, so switch callers on a single accessor.
        var http = new HttpContextAccessor { HttpContext = browser };
        var monitor = Monitor(http);
        var actions = Actions(http);
        Guid approved;

        using (DbFixture.As(person.Login))
        {
            var proposed = Version(await monitor.Change("daily", Guid.Empty, default));
            Assert.Equal("[]", await monitor.Check(default));
            approved = Version(await monitor.Change("approve", proposed, default));
            Assert.Contains("\"due\":0", await monitor.Check(default));
            http.HttpContext = phone;
            Assert.Contains("\"state\":\"active\"", await monitor.Inspect(default));
            http.HttpContext = browser;

            var recorded = await db
                .Database.SqlQuery<Decision>(
                    $"""SELECT person_id AS "PersonId",account_id AS "AccountId",session_id AS "SessionId",created_at AS "At" FROM mobile.monitor_event WHERE version={approved}"""
                )
                .SingleAsync();
            Assert.Equal((person.Id, account, session.Id), (recorded.PersonId, recorded.AccountId, recorded.SessionId));
            Assert.InRange(recorded.At, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));

            using var listed = JsonDocument.Parse(await actions.List());
            Assert.Contains(
                listed.RootElement.EnumerateArray(),
                entry => entry.GetProperty("action").GetString() == "pause_personal_reminder_monitor"
            );
            using var proposal = JsonDocument.Parse(await actions.Prepare("pause_personal_reminder_monitor", default));
            var receipt = await actions.Confirm(
                proposal.RootElement.GetProperty("proposalId").GetGuid(),
                proposal.RootElement.GetProperty("hash").GetString()!,
                proposal.RootElement.GetProperty("idempotencyKey").GetGuid(),
                default
            );
            Assert.Contains("\"outcome\":\"applied\"", receipt);
            http.HttpContext = phone;
            Assert.Contains("\"state\":\"paused\"", await monitor.Inspect(default));
        }

        using (DbFixture.As(other.Login))
        {
            http.HttpContext = Browser(otherAccount, other.Id);
            Assert.Contains("\"state\":\"off\"", await monitor.Inspect(default));
            await Assert.ThrowsAsync<McpException>(() => monitor.Change("approve", approved, default));
            // A session naming this member's account under another login is refused outright.
            http.HttpContext = browser;
            await Assert.ThrowsAsync<McpException>(() => monitor.Inspect(default));
            await Assert.ThrowsAsync<McpException>(() => monitor.Change("emergency", Guid.Empty, default));
        }
    }

    private sealed record Decision(Guid PersonId, Guid AccountId, Guid SessionId, DateTimeOffset At);

    /// <summary>Chat stores a reminder pause for this session, and explicit app approval applies it once.</summary>
    [DbFact]
    public async Task Chat_pause_waits_for_its_members_explicit_confirmation()
    {
        var person = fx.NewPerson();
        var other = fx.NewPerson();
        await using var db = fx.Core();
        var account = (await db.PersonAccounts.SingleAsync(a => a.PersonId == person.Id)).Id;
        var otherAccount = (await db.PersonAccounts.SingleAsync(a => a.PersonId == other.Id)).Id;
        var login = person.Login.Split('|', 2);
        var browser = LocalChatTests.Member("write", login[0], login[1]);
        browser.Features.Set(new BrowserSession(account, person.Id, Guid.NewGuid()));
        var http = new HttpContextAccessor { HttpContext = browser };
        var monitor = Monitor(http);
        var actions = Actions(http);
        using var audit = DbFixture.As(person.Login);
        var schedule = Version(await monitor.Change("daily", Guid.Empty, default));
        await monitor.Change("approve", schedule, default);

        Task<LocalChatAnswer> AskPause() => LocalChatTests.Ask(
            new LocalChatTests.FakeModel().Calls((LocalChat.ProposeAction, new { action = ConfirmedActionTools.Pause })),
            browser, "Pause my reminders.", tools: (services, server) =>
            {
                services.AddSingleton(fx.Get<IDbContextFactory<CoreDbContext>>());
                services.AddSingleton(TimeProvider.System);
                server.WithTools<ConfirmedActionTools>();
            });

        var pending = Assert.IsType<LocalChatProposal>((await AskPause()).Proposal);
        // The synthetic chat installs its own accessor; restore this test's signed-in request afterwards.
        http.HttpContext = browser;
        Assert.Contains("\"state\":\"active\"", await monitor.Inspect(default));
        http.HttpContext = Browser(otherAccount, other.Id);
        using (DbFixture.As(other.Login))
            await Assert.ThrowsAsync<McpException>(() => actions.Confirm(
                pending.ProposalId, pending.Hash, pending.IdempotencyKey, default));
        http.HttpContext = browser;
        var changedProof = new string(pending.Hash[0] == 'a' ? 'b' : 'a', 64);
        await Assert.ThrowsAsync<McpException>(() => actions.Confirm(
            pending.ProposalId, changedProof, pending.IdempotencyKey, default));

        await actions.Deny(pending.ProposalId, default);
        Assert.Contains("\"outcome\":\"denied\"", await actions.Confirm(
            pending.ProposalId, pending.Hash, pending.IdempotencyKey, default));
        Assert.Contains("\"state\":\"active\"", await monitor.Inspect(default));

        var approved = Assert.IsType<LocalChatProposal>((await AskPause()).Proposal);
        http.HttpContext = browser;
        var receipt = await actions.Confirm(approved.ProposalId, approved.Hash, approved.IdempotencyKey, default);
        Assert.Contains("\"outcome\":\"applied\"", receipt);
        Assert.Equal(receipt, await actions.Confirm(approved.ProposalId, approved.Hash, approved.IdempotencyKey, default));
        Assert.Contains("\"state\":\"paused\"", await monitor.Inspect(default));
    }

    private MonitorTools Monitor(IHttpContextAccessor http) =>
        new(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            http,
            fx.Get<HealthTools>(),
            TimeProvider.System
        );

    private static Guid Version(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("version").GetGuid();

    /// <summary>The feed works for a browser, and a session naming another member's account is refused.</summary>
    [DbFact]
    public async Task A_browser_reads_activity_only_as_its_own_login()
    {
        var person = fx.NewPerson();
        var other = fx.NewPerson();
        await using var db = fx.Core();
        var account = (await db.PersonAccounts.SingleAsync(a => a.PersonId == person.Id)).Id;
        var tool = new ActivityTools(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            new HttpContextAccessor { HttpContext = Browser(account, person.Id) }
        );

        using (DbFixture.As(person.Login))
        {
            using var feed = JsonDocument.Parse(await tool.List());
            Assert.Equal(1, feed.RootElement.GetProperty("schemaVersion").GetInt32());
        }
        using (DbFixture.As(other.Login))
        {
            var refused = await Assert.ThrowsAsync<McpException>(() => tool.List());
            Assert.Contains("login link", refused.Message);
        }
    }
}
