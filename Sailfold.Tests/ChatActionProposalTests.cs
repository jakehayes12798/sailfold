using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Coordination;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Media.Services;

namespace Sailfold.Tests;

/// <summary>Exercises chat and app approval against PostgreSQL with a scripted local model and synthetic records.</summary>
public sealed class ChatActionProposalTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed class App(
        DefaultHttpContext browser, IDbContextFactory<CoreDbContext> factory, TimeProvider clock,
        ChatActionProposals adapters)
    {
        private readonly HttpContextAccessor http = new() { HttpContext = browser };

        internal ConfirmedActionTools Tools
        {
            get
            {
                http.HttpContext = browser;
                return new(factory, http, clock, NullLogger<ConfirmedActionTools>.Instance, chatActions: adapters);
            }
        }

        internal async Task<LocalChatAnswer> Ask(string action, object details)
        {
            try
            {
                return await LocalChatTests.Ask(
                    new LocalChatTests.FakeModel().Calls((LocalChat.ProposeAction, new { action, details })),
                    browser, "Prepare this change for my review.",
                    tools: (services, server) =>
                    {
                        services.AddSingleton(factory);
                        services.AddSingleton(clock);
                        services.AddSingleton(adapters);
                        server.WithTools<ConfirmedActionTools>();
                    });
            }
            finally
            {
                http.HttpContext = browser;
            }
        }

        internal async Task<LocalChatProposal> Review(string action, object details) =>
            Assert.IsType<LocalChatProposal>((await Ask(action, details)).Proposal);

        internal Task<string> Confirm(LocalChatProposal review) =>
            Tools.Confirm(review.ProposalId, review.Hash, review.IdempotencyKey, default);

        internal Task<string> Decline(LocalChatProposal review) => Tools.Deny(review.ProposalId, default);
    }

    private async Task<App> SignIn(Guid person, string login, TimeProvider clock)
    {
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        await using var db = fx.Core();
        var account = await db.PersonAccounts.SingleAsync(row => row.PersonId == person);
        var subject = login.Split('|', 2);
        var browser = LocalChatTests.Member("write", subject[0], subject[1]);
        browser.Features.Set(new BrowserSession(account.Id, person, Guid.NewGuid()));
        return new App(browser, factory, clock, new ChatActionProposals(
            new GoalService(factory, clock), new CommitmentService(factory, clock), new MediaService(factory, clock)));
    }

    private static TestClock Clock() => new(new DateTimeOffset(2030, 5, 1, 12, 0, 0, TimeSpan.Zero));

    private static void Outcome(string expected, string receipt)
    {
        using var json = JsonDocument.Parse(receipt);
        Assert.Equal(expected, json.RootElement.GetProperty("outcome").GetString());
    }

    /// <summary>Goal review binds the selected goal, its dates and its state to a single explicit approval.</summary>
    [DbFact]
    public async Task A_goal_pause_waits_for_approval_and_a_changed_goal_requires_a_new_review()
    {
        var owner = fx.NewPerson();
        using var identity = DbFixture.As(owner.Login);
        var clock = Clock();
        var goals = new GoalService(fx.Get<IDbContextFactory<CoreDbContext>>(), clock);
        var (goal, _) = await goals.CreateAsync(new NewGoal("Synthetic reading", 10, "pages", "daily", "Etc/UTC"));
        var app = await SignIn(owner.Id, owner.Login, clock);
        var details = new { goalId = goal.Id, state = "pause", from = "2030-05-02", until = "2030-05-04" };
        var pending = await app.Review(ChatActionProposals.GoalState, details);
        Assert.Contains("Synthetic reading", pending.Effect);
        Assert.Contains("2030-05-02 through 2030-05-04", pending.Effect);
        await using var db = fx.Core();
        Assert.False(await db.GoalPauses.AnyAsync(row => row.GoalId == goal.Id));
        var approvals = await Task.WhenAll(app.Confirm(pending), app.Confirm(pending));
        Outcome("applied", approvals[0]);
        Assert.Equal(approvals[0], approvals[1]);
        var pause = await db.GoalPauses.SingleAsync(row => row.GoalId == goal.Id);
        Assert.Equal(new DateOnly(2030, 5, 4), pause.EndsOn);

        var archive = new { goalId = goal.Id, state = "archive" };
        var stale = await app.Review(ChatActionProposals.GoalState, archive);
        await goals.SetStateAsync(goal.Id, "resume", null, null);
        Outcome("resource-changed", await app.Confirm(stale));
        Assert.Null((await db.Goals.AsNoTracking().SingleAsync(row => row.Id == goal.Id)).ArchivedOn);
        Outcome("applied", await app.Confirm(await app.Review(ChatActionProposals.GoalState, archive)));
        var restore = await app.Review(ChatActionProposals.GoalState, new { goalId = goal.Id, state = "restore" });
        Assert.Contains("Remove its archive status", restore.Effect);
        Outcome("applied", await app.Confirm(restore));
    }

    /// <summary>Only the owner gets a commitment review, and a decline records no status change.</summary>
    [DbFact]
    public async Task A_commitment_decline_leaves_it_open_and_reapproval_records_one_status_event()
    {
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var clock = Clock();
        var commitments = new CommitmentService(fx.Get<IDbContextFactory<CoreDbContext>>(), clock);
        using var identity = DbFixture.As(owner.Login);
        var item = (await commitments.AddAsync("Synthetic chore", null, null, "household", [])).Commitment;
        var details = new { commitmentId = item.Id, status = "done" };
        var app = await SignIn(owner.Id, owner.Login, clock);
        var pending = await app.Review(ChatActionProposals.CommitmentStatus, details);
        Assert.Contains("Synthetic chore", pending.Effect);
        Assert.Contains("from open to done", pending.Effect);
        using (DbFixture.As(other.Login))
        {
            var otherApp = await SignIn(other.Id, other.Login, clock);
            Assert.Null((await otherApp.Ask(ChatActionProposals.CommitmentStatus, details)).Proposal);
            await Assert.ThrowsAsync<McpException>(() => otherApp.Confirm(pending));
        }
        await app.Decline(pending);
        Outcome("denied", await app.Confirm(pending));
        Assert.Equal("open", (await commitments.ListAsync()).Single(row => row.Id == item.Id).Status);

        var stale = await app.Review(ChatActionProposals.CommitmentStatus, details);
        await commitments.SetStatusAsync(item.Id, "done");
        await commitments.SetStatusAsync(item.Id, "open");
        Outcome("resource-changed", await app.Confirm(stale));
        var review = await app.Review(ChatActionProposals.CommitmentStatus, details);
        var receipt = await app.Confirm(review);
        Outcome("applied", receipt);
        Assert.Equal(receipt, await app.Confirm(review));
        var updated = await commitments.GetAsync(item.Id);
        Assert.Equal("done", updated.Commitment.Status);
        Assert.Equal(4, updated.History.Count);
    }

    /// <summary>Reopening is refused, at review and at approval, when the same commitment is already open again.</summary>
    [DbFact]
    public async Task Reopening_a_commitment_that_has_an_open_twin_changes_nothing()
    {
        var owner = fx.NewPerson();
        var clock = Clock();
        var commitments = new CommitmentService(fx.Get<IDbContextFactory<CoreDbContext>>(), clock);
        using var identity = DbFixture.As(owner.Login);
        var app = await SignIn(owner.Id, owner.Login, clock);
        var closed = (await commitments.AddAsync("Synthetic repeat")).Commitment;
        await commitments.SetStatusAsync(closed.Id, "done");
        var details = new { commitmentId = closed.Id, status = "open" };
        var stale = await app.Review(ChatActionProposals.CommitmentStatus, details);
        Assert.True((await commitments.AddAsync("Synthetic repeat")).Created);

        Outcome("resource-changed", await app.Confirm(stale));
        var refused = await app.Ask(ChatActionProposals.CommitmentStatus, details);
        Assert.Null(refused.Proposal);
        Assert.Contains("already has an open commitment with that title and due date", refused.Answer);
        Assert.Equal("done", (await commitments.GetAsync(closed.Id)).Commitment.Status);
    }

    /// <summary>A goal change is reviewed and approved only by the goal's owner, not by another member or a guardian.</summary>
    [DbFact]
    public async Task Another_member_cannot_review_or_confirm_a_goal_change()
    {
        var guardian = fx.NewPerson();
        var child = fx.NewPerson();
        var other = fx.NewPerson();
        fx.AddGuardianship(guardian.Id, child.Id);
        var clock = Clock();
        var goals = new GoalService(fx.Get<IDbContextFactory<CoreDbContext>>(), clock);
        using var identity = DbFixture.As(child.Login);
        var (goal, _) = await goals.CreateAsync(new NewGoal("Synthetic practice", 5, "minutes", "daily", "Etc/UTC"));
        var app = await SignIn(child.Id, child.Login, clock);
        var details = new { goalId = goal.Id, state = "archive" };
        var pending = await app.Review(ChatActionProposals.GoalState, details);
        foreach (var someone in new[] { guardian, other })
        {
            using var theirs = DbFixture.As(someone.Login);
            var theirApp = await SignIn(someone.Id, someone.Login, clock);
            Assert.Null((await theirApp.Ask(ChatActionProposals.GoalState, details)).Proposal);
            await Assert.ThrowsAsync<McpException>(() => theirApp.Confirm(pending));
        }
        await using var db = fx.Core();
        Assert.Null((await db.Goals.AsNoTracking().SingleAsync(row => row.Id == goal.Id)).ArchivedOn);
    }

    /// <summary>Shared-list review distinguishes a new title, a filled-in year and an unchanged entry.</summary>
    [DbFact]
    public async Task An_added_title_is_shared_once_and_an_unreviewed_list_change_stops_approval()
    {
        var owner = fx.NewPerson();
        var clock = Clock();
        using var identity = DbFixture.As(owner.Login);
        var media = new MediaService(fx.Get<IDbContextFactory<CoreDbContext>>(), clock);
        var app = await SignIn(owner.Id, owner.Login, clock);
        const string title = "Synthetic Feature";
        var details = new { title, kind = "movie" };
        var pending = await app.Review(ChatActionProposals.WatchListAdd, details);
        Assert.Contains("Add “Synthetic Feature” (movie, release year unspecified)", pending.Effect);
        Assert.Contains("shared household watch list", pending.Effect);
        Assert.DoesNotContain(await media.WatchListAsync(), row => row.Title == title);
        Outcome("applied", await app.Confirm(pending));

        var withYear = new { title, kind = "movie", year = 2021 };
        var enrich = await app.Review(ChatActionProposals.WatchListAdd, withYear);
        Assert.Contains("from unspecified to 2021", enrich.Effect);
        Outcome("applied", await app.Confirm(enrich));
        Assert.Equal(2021, Assert.Single(await media.WatchListAsync(), row => row.Title == title).Year);
        Outcome("unchanged", await app.Confirm(await app.Review(ChatActionProposals.WatchListAdd, withYear)));

        const string changed = "Synthetic Series";
        var stale = await app.Review(ChatActionProposals.WatchListAdd, new { title = changed, kind = "show", year = 2020 });
        await media.AddToWatchListAsync(changed, "show", null);
        Outcome("resource-changed", await app.Confirm(stale));
        Assert.Null(Assert.Single(await media.WatchListAsync(), row => row.Title == changed).Year);
    }

    /// <summary>Malformed or unsupported details never produce a proposal with approval fields.</summary>
    [DbFact]
    public async Task Unknown_fields_and_bad_values_leave_no_pending_proposal()
    {
        var owner = fx.NewPerson();
        using var identity = DbFixture.As(owner.Login);
        var app = await SignIn(owner.Id, owner.Login, Clock());
        foreach (var (action, fields, hint) in new (string, object, string)[]
        {
            (ChatActionProposals.GoalState, new { state = "archive" }, "Use goalId"),
            (ChatActionProposals.CommitmentStatus, new { commitmentId = Guid.NewGuid(), status = "remove" }, "Retry with done, cancelled, or open"),
            (ChatActionProposals.WatchListAdd, new { title = "Synthetic", kind = "show", year = 3 }, "1870 to 2200"),
            (ChatActionProposals.WatchListAdd, new { title = "Synthetic", kind = "show", owner = Guid.NewGuid() }, "unknown field"),
        })
        {
            var failure = await app.Ask(action, fields);
            Assert.Null(failure.Proposal);
            Assert.Contains(hint, failure.Answer);
        }
        await using var db = fx.Core();
        Assert.False(await db.ConfirmedActionProposals.AnyAsync(row => row.PersonId == owner.Id));
    }

    /// <summary>A typed proposal cannot be applied with different proof fields or after its deadline.</summary>
    [DbFact]
    public async Task A_watch_list_proposal_expires_and_discards_its_review_payload()
    {
        var owner = fx.NewPerson();
        using var identity = DbFixture.As(owner.Login);
        var clock = Clock();
        var app = await SignIn(owner.Id, owner.Login, clock);
        const string title = "Synthetic Archive";
        var pending = await app.Review(ChatActionProposals.WatchListAdd, new { title, kind = "movie" });
        await Assert.ThrowsAsync<McpException>(() => app.Tools.Confirm(
            pending.ProposalId, pending.Hash, Guid.NewGuid(), default));
        clock.Now = pending.ExpiresAt;
        var receipt = await app.Confirm(pending);
        Outcome("expired", receipt);
        Assert.Equal(receipt, await app.Confirm(pending));
        await using var db = fx.Core();
        Assert.False(await db.WatchList.AnyAsync(row => row.Title == title));
        Assert.Null((await db.ConfirmedActionProposals.SingleAsync(row => row.Id == pending.ProposalId)).ReviewPayload);
    }
}
