using Sailfold.Core;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Coordination;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Who may see and change household commitments, against a real database with synthetic people.</summary>
public class CommitmentTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateOnly Today = new(2030, 6, 15);

    private CommitmentService Service() =>
        new(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            new FixedClock(new DateTimeOffset(2030, 6, 15, 12, 0, 0, TimeSpan.Zero))
        );

    private void MakeGuardian(Guid guardian, Guid child)
    {
        using var core = fx.Core();
        core.Guardianships.Add(
            new Guardianship
            {
                GuardianId = guardian,
                ChildId = child,
                StartsOn = TimeProvider.System.Today(),
            }
        );
        core.SaveChanges();
    }

    private async Task<CommitmentView> AddAsync(
        string login,
        string title,
        string? visibility = null,
        DateOnly? dueOn = null,
        params string[] sharedWith
    )
    {
        using var _ = DbFixture.As(login);
        return (await Service().AddAsync(title, null, dueOn, visibility, sharedWith)).Commitment;
    }

    private async Task<CommitmentView?> SeenByAsync(string login, Guid id)
    {
        using var _ = DbFixture.As(login);
        return (await Service().ListAsync(includeClosed: true)).SingleOrDefault(c => c.Id == id);
    }

    /// <summary>A commitment becomes overdue when the household's day, not the UTC day, passes its due date.</summary>
    [DbFact]
    public async Task A_commitment_is_overdue_from_the_households_next_day()
    {
        var owner = fx.NewPerson();
        var added = await AddAsync(owner.Login, "Synthetic dated errand", dueOn: Today);
        using var _ = DbFixture.As(owner.Login);

        async Task<CommitmentView> AtAsync(string utc) =>
            (
                await new CommitmentService(
                    fx.Get<IDbContextFactory<CoreDbContext>>(),
                    new HouseholdTestClock(utc, 5)
                ).ListAsync()
            ).Single(c => c.Id == added.Id);

        Assert.False((await AtAsync("2030-06-15T18:00:00Z")).Overdue);
        // Still 15 June in UTC, already 16 June for the household.
        Assert.Equal(1, (await AtAsync("2030-06-15T20:00:00Z")).DaysOverdue);
    }

    [DbFact]
    public async Task A_private_commitment_is_seen_by_its_owner_only()
    {
        var owner = fx.NewPerson();
        var other = fx.NewPerson();

        var added = await AddAsync(owner.Login, "Synthetic private errand");

        Assert.Equal(CommitmentVisibility.Private, added.Visibility);
        Assert.Equal(owner.Name, added.Owner);
        Assert.True((await SeenByAsync(owner.Login, added.Id))!.CanChange);
        Assert.Null(await SeenByAsync(other.Login, added.Id));
        using var _ = DbFixture.As(other.Login);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Service().GetAsync(added.Id)
        );
        var missing = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Service().GetAsync(Guid.NewGuid())
        );
        // Existing but hidden reads the same as missing, so ids reveal nothing.
        Assert.Equal(missing.Message, denied.Message);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Service().SetStatusAsync(added.Id, "done")
        );
    }

    [DbFact]
    public async Task A_selected_share_reaches_only_the_named_people_to_read_until_it_is_removed()
    {
        var owner = fx.NewPerson();
        var chosen = fx.NewPerson();
        var other = fx.NewPerson();

        var added = await AddAsync(
            owner.Login,
            "Synthetic shared errand",
            "selected",
            null,
            chosen.Name
        );

        var view = await SeenByAsync(chosen.Login, added.Id);
        Assert.NotNull(view);
        Assert.False(view.CanChange);
        Assert.Null(view.SharedWith);
        Assert.Null(await SeenByAsync(other.Login, added.Id));

        using (DbFixture.As(chosen.Login))
        {
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().SetStatusAsync(added.Id, "done")
            );
            Assert.Contains("owner", denied.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().SetVisibilityAsync(added.Id, "household")
            );
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().UpdateAsync(added.Id, title: "Synthetic takeover")
            );
        }

        using (DbFixture.As(owner.Login))
            await Service().SetVisibilityAsync(added.Id, "private");
        Assert.Null(await SeenByAsync(chosen.Login, added.Id));
    }

    [DbFact]
    public async Task A_household_commitment_is_readable_by_members_but_not_by_an_unlinked_login()
    {
        var owner = fx.NewPerson();
        var member = fx.NewPerson();

        var added = await AddAsync(owner.Login, "Synthetic household chore", "household");

        var view = await SeenByAsync(member.Login, added.Id);
        Assert.NotNull(view);
        Assert.False(view.CanChange);
        using var _ = DbFixture.As("https://test.example/|test|unlinked");
        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Service().ListAsync()
        );
        Assert.Contains("not linked", error.Message);
    }

    [DbFact]
    public async Task A_guardian_manages_a_childs_commitments_and_others_cannot_add_for_someone_else()
    {
        var guardian = fx.NewPerson();
        var child = fx.NewPerson("Child");
        var other = fx.NewPerson();
        MakeGuardian(guardian.Id, child.Id);

        Guid id;
        using (DbFixture.As(guardian.Login))
        {
            var added = await Service().AddAsync("Synthetic child chore", child.Name);
            id = added.Commitment.Id;
            Assert.Equal(child.Name, added.Commitment.Owner);
        }
        Assert.True((await SeenByAsync(child.Login, id))!.CanChange);
        Assert.Null(await SeenByAsync(other.Login, id));
        using (DbFixture.As(other.Login))
        {
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().AddAsync("Synthetic unwanted chore", child.Name)
            );
            Assert.Contains("guardian", error.Message);
        }
        // Guardianship does not run the other way.
        var parents = await AddAsync(guardian.Login, "Synthetic guardian errand");
        Assert.Null(await SeenByAsync(child.Login, parents.Id));
    }

    [DbFact]
    public async Task Status_changes_are_kept_in_history_with_who_made_them_and_repeats_add_nothing()
    {
        var owner = fx.NewPerson();
        var added = await AddAsync(owner.Login, "Synthetic history chore");

        using var _ = DbFixture.As(owner.Login);
        var service = Service();
        await service.SetStatusAsync(added.Id, "done");
        await service.SetStatusAsync(added.Id, "done");
        var illegal = await Assert.ThrowsAsync<ToolException>(() =>
            service.SetStatusAsync(added.Id, "cancelled")
        );
        Assert.Contains("reopen", illegal.Message);
        Assert.DoesNotContain(await service.ListAsync(), c => c.Id == added.Id);
        await service.SetStatusAsync(added.Id, "open");
        await service.UpdateAsync(added.Id, dueOn: Today);
        await service.UpdateAsync(added.Id, dueOn: Today);
        await service.SetVisibilityAsync(added.Id, "private");
        await service.SetStatusAsync(added.Id, "cancelled");

        var detail = await service.GetAsync(added.Id);

        Assert.Equal(
            ["created", "completed", "reopened", "updated", "cancelled"],
            detail.History.Select(h => h.Action)
        );
        Assert.All(detail.History, h => Assert.Equal(owner.Name, h.By));
    }

    [DbFact]
    public async Task The_history_cannot_be_rewritten()
    {
        var owner = fx.NewPerson();
        var added = await AddAsync(owner.Login, "Synthetic immutable chore");

        using var core = fx.Core();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            core.CommitmentEvents.Where(e => e.CommitmentId == added.Id).ExecuteDeleteAsync()
        );

        Assert.Contains("append-only", error.MessageText);
    }

    [DbFact]
    public async Task Adding_the_same_open_commitment_again_changes_nothing()
    {
        var owner = fx.NewPerson();
        var first = await AddAsync(owner.Login, "Synthetic filter change");

        using var _ = DbFixture.As(owner.Login);
        var again = await Service().AddAsync("  synthetic FILTER-change ", visibility: "household");

        Assert.False(again.Created);
        Assert.Equal(first.Id, again.Commitment.Id);
        Assert.Equal(CommitmentVisibility.Private, again.Commitment.Visibility);

        var dated = await Service().AddAsync("Synthetic filter change", dueOn: Today);
        Assert.True(dated.Created);
        var clash = await Assert.ThrowsAsync<ToolException>(() =>
            Service().UpdateAsync(dated.Commitment.Id, clearDueDate: true)
        );
        Assert.Contains("already has an open commitment", clash.Message);
    }

    [DbFact]
    public async Task Overdue_is_marked_and_the_window_keeps_overdue_and_due_soon_only()
    {
        var owner = fx.NewPerson();
        var late = await AddAsync(owner.Login, "Synthetic late", null, Today.AddDays(-3));
        var due = await AddAsync(owner.Login, "Synthetic today", null, Today);
        var far = await AddAsync(owner.Login, "Synthetic far", null, Today.AddDays(40));
        var undated = await AddAsync(owner.Login, "Synthetic someday");

        using var _ = DbFixture.As(owner.Login);
        var all = (await Service().ListAsync()).Where(c => c.Owner == owner.Name).ToList();
        var soon = (await Service().ListAsync(dueWithinDays: 7))
            .Where(c => c.Owner == owner.Name)
            .ToList();

        Assert.Equal([late.Id, due.Id, far.Id, undated.Id], all.Select(c => c.Id));
        Assert.Equal([late.Id, due.Id], soon.Select(c => c.Id));
        Assert.True(soon[0].Overdue);
        Assert.Equal(3, soon[0].DaysOverdue);
        Assert.False(soon[1].Overdue);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Service().ListAsync(dueWithinDays: -1)
        );
    }

    [DbFact]
    public async Task Invalid_input_is_rejected_with_the_cause_and_next_step()
    {
        var owner = fx.NewPerson();
        using var _ = DbFixture.As(owner.Login);
        var service = Service();

        async Task Rejected(string expected, Func<Task> call) =>
            Assert.Contains(expected, (await Assert.ThrowsAsync<ToolException>(call)).Message);

        await Rejected("title", () => service.AddAsync("  "));
        await Rejected("201 characters", () => service.AddAsync(new string('a', 201)));
        await Rejected("not supported", () => service.AddAsync("Synthetic", visibility: "public"));
        await Rejected("No person", () =>
            service.AddAsync("Synthetic", visibility: "selected", sharedWith: ["Nobody-Here"])
        );
        await Rejected("at least one person", () =>
            service.AddAsync("Synthetic", visibility: "selected", sharedWith: [owner.Name])
        );
        await Rejected("only used with selected", () =>
            service.AddAsync("Synthetic", sharedWith: [owner.Name])
        );
        await Rejected("Nothing to change", () => service.UpdateAsync(Guid.NewGuid()));
        await Rejected("only one", () =>
            service.UpdateAsync(Guid.NewGuid(), dueOn: Today, clearDueDate: true)
        );
        await Rejected("not supported", () => service.SetStatusAsync(Guid.NewGuid(), "later"));
    }

    [DbFact]
    public async Task Access_to_another_persons_commitment_is_logged_without_its_title()
    {
        var owner = fx.NewPerson();
        var reader = fx.NewPerson();
        var stranger = fx.NewPerson();
        var added = await AddAsync(
            owner.Login,
            "Synthetic logged chore",
            "selected",
            null,
            reader.Name
        );
        await SeenByAsync(reader.Login, added.Id);
        using (DbFixture.As(stranger.Login))
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().GetAsync(added.Id)
            );

        using var core = fx.Core();
        var log = await core
            .AccessLog.Where(a =>
                a.Domain == CommitmentService.Domain
                && (a.CallerPersonId == reader.Id || a.CallerPersonId == stranger.Id)
            )
            .ToListAsync();

        Assert.Contains(log, a =>
            a.CallerPersonId == reader.Id && a.SubjectId == owner.Id && a.Outcome == "allowed"
        );
        Assert.Contains(log, a => a.CallerPersonId == stranger.Id && a.Outcome == "denied");
        Assert.DoesNotContain("Synthetic logged chore", JsonSerializer.Serialize(log));
    }

    [DbFact]
    public async Task The_tools_return_json_and_keep_the_caller_facing_message()
    {
        var owner = fx.NewPerson();
        using var _ = DbFixture.As(owner.Login);
        var tools = new CommitmentTools(Service());

        var added = JsonDocument.Parse(await tools.AddCommitment("Synthetic tool chore"));
        var error = await Assert.ThrowsAnyAsync<Exception>(() => tools.AddCommitment(""));

        Assert.True(added.RootElement.GetProperty("created").GetBoolean());
        Assert.Contains("title", error.Message);
    }

    [Fact]
    public void Read_accounts_get_the_read_tools_only()
    {
        Assert.True(GatewayPolicy.Allows("read", "list_commitments"));
        Assert.True(GatewayPolicy.Allows("read", "get_commitment"));
        Assert.False(GatewayPolicy.Allows("read", "add_commitment"));
        Assert.False(GatewayPolicy.Allows(null, "list_commitments"));
        Assert.Equal(
            GatewayMutationKind.Disclosure,
            GatewayMutationPolicy.Classify("set_commitment_visibility")
        );
    }

    [Fact]
    public void Installer_lets_the_service_only_append_to_commitment_history()
    {
        var root = TestRepository.Root();
        var roleSql = File.ReadAllText(Path.Combine(root, "scripts", "sql", "gateway-role.sql"));

        Assert.Contains("'commitments.event',", roleSql, StringComparison.Ordinal);
    }
}
