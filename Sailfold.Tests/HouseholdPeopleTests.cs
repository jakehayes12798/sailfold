using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>The household's people, defined in core. Fixtures are synthetic names.</summary>
public class HouseholdPeopleTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static string Unique(string p) => p + "-" + Guid.NewGuid().ToString("N")[..8];

    [DbFact]
    public async Task Renaming_keeps_the_person_their_login_and_their_records()
    {
        var who = fx.NewPerson();
        var newName = Unique("Renamed");
        await using var core = fx.Core();

        var renamed = await new HouseholdPeople(core).RenamePersonAsync(who.Name, newName);

        Assert.Equal(who.Id, renamed.Id);
        await using var check = fx.Core();
        Assert.Equal(
            newName,
            (await check.DataSubjects.AsNoTracking().SingleAsync(s => s.Id == who.Id)).DisplayName
        );
        Assert.Equal(
            who.Id,
            (
                await check.PersonAccounts.AsNoTracking().SingleAsync(a => a.Login == who.Login)
            ).PersonId
        );
    }

    [DbFact]
    public async Task Renaming_to_another_persons_name_or_from_an_unknown_name_is_refused()
    {
        var a = fx.NewPerson();
        var b = fx.NewPerson();
        await using var core = fx.Core();
        var people = new HouseholdPeople(core);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            people.RenamePersonAsync(a.Name, b.Name)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            people.RenamePersonAsync(Unique("Nobody"), Unique("X"))
        );
        await Assert.ThrowsAsync<ArgumentException>(() => people.RenamePersonAsync(a.Name, "   "));
        await using var check = fx.Core();
        Assert.Equal(
            a.Name,
            (await check.DataSubjects.AsNoTracking().SingleAsync(s => s.Id == a.Id)).DisplayName
        );
    }

    [DbFact]
    public async Task Adding_a_person_twice_adds_them_once()
    {
        var name = Unique("New");
        await using var core = fx.Core();
        var people = new HouseholdPeople(core);

        Assert.NotNull(await people.AddPersonAsync(name));
        Assert.Null(await people.AddPersonAsync(name));
        await using var check = fx.Core();
        Assert.Equal(
            1,
            await check.DataSubjects.CountAsync(s =>
                s.Kind == DataSubjectKind.Person && s.DisplayName == name
            )
        );
    }

    [DbFact]
    public async Task A_login_links_to_one_person_only_and_a_guardianship_records_the_pair()
    {
        var parent = fx.NewPerson();
        var child = fx.NewPerson();
        var login = "https://test.example/|test|" + Guid.NewGuid().ToString("N")[..8];
        await using var core = fx.Core();
        var people = new HouseholdPeople(core);

        await people.LinkAccountAsync(login, parent.Name);
        await people.LinkAccountAsync(login, parent.Name); // the same link again is harmless
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            people.LinkAccountAsync(login, child.Name)
        );
        var (g, c) = await people.AddGuardianAsync(parent.Name, child.Name);

        Assert.Equal((parent.Id, child.Id), (g.Id, c.Id));
        await using var check = fx.Core();
        Assert.Equal(1, await check.PersonAccounts.CountAsync(a => a.Login == login));
        Assert.Equal(
            1,
            await check.Guardianships.CountAsync(x =>
                x.GuardianId == parent.Id && x.ChildId == child.Id
            )
        );
    }

    /// <summary>Onboarding the same login and name twice adds one person and one login link.</summary>
    [DbFact]
    public async Task Onboarding_adds_the_person_and_login_once()
    {
        var name = Unique("New");
        var login = "https://test.example/|" + Unique("login");
        await using var core = fx.Core();
        var people = new HouseholdPeople(core);

        var first = await people.OnboardMemberAsync(login, name);
        var again = await people.OnboardMemberAsync(login, name);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal(1, await core.DataSubjects.CountAsync(s => s.DisplayName == name));
        Assert.Equal(1, await core.PersonAccounts.CountAsync(a => a.Login == login));
    }

    /// <summary>A new login under a name already in the household is refused until it is confirmed with the exact stored name.</summary>
    [DbFact]
    public async Task Onboarding_under_an_existing_name_needs_confirmation()
    {
        var existing = fx.NewPerson();
        var login = "https://test.example/|" + Unique("login");
        await using var core = fx.Core();
        var people = new HouseholdPeople(core);

        foreach (var name in new[] { existing.Name, existing.Name.ToUpperInvariant() })
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                people.OnboardMemberAsync(login, name)
            );
            Assert.Contains("--link-existing-person", refused.Message);
        }
        // Lower case always differs: the name starts with "P-", while the random part may be all digits.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            people.OnboardMemberAsync(login, existing.Name.ToLowerInvariant(), linkExisting: true)
        );
        Assert.False(await core.PersonAccounts.AnyAsync(a => a.Login == login));

        var linked = await people.OnboardMemberAsync(login, existing.Name, linkExisting: true);

        Assert.Equal(existing.Id, linked.Id);
        Assert.Equal(2, await core.PersonAccounts.CountAsync(a => a.PersonId == existing.Id));
    }

    /// <summary>A login linked to another person is refused and no new person is stored.</summary>
    [DbFact]
    public async Task Onboarding_a_login_that_belongs_to_someone_else_is_refused_and_adds_nobody()
    {
        var existing = fx.NewPerson();
        var name = Unique("Other");
        await using var core = fx.Core();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new HouseholdPeople(core).OnboardMemberAsync(existing.Login, name, linkExisting: true)
        );

        Assert.False(await core.DataSubjects.AnyAsync(s => s.DisplayName == name));
    }

    /// <summary>Removing a member ends their logins, grants and goal shares, keeps the person, and does nothing when repeated.</summary>
    [DbFact]
    public async Task Removing_a_member_drops_their_logins_and_shares_and_keeps_the_person()
    {
        var leaving = fx.NewPerson();
        var other = fx.NewPerson();
        var third = fx.NewPerson();
        var goal = new Goal
        {
            OwnerPersonId = leaving.Id,
            Title = "Synthetic goal",
            TitleKey = "synthetic goal",
            Target = 1,
            Unit = "pages",
            TimeZone = "UTC",
            StartsOn = new DateOnly(2026, 1, 1),
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = leaving.Login,
        };
        await using var core = fx.Core();
        core.Goals.Add(goal);
        core.GoalShares.Add(
            new GoalShare
            {
                GoalId = goal.Id,
                GranteePersonId = other.Id,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = leaving.Id,
            }
        );
        AccessGrant Grant(Guid subject, Guid grantee) =>
            new() { SubjectId = subject, GranteeId = grantee, Domain = "health" };
        var given = Grant(other.Id, leaving.Id);
        var received = Grant(leaving.Id, other.Id);
        var unrelated = Grant(other.Id, third.Id);
        core.AccessGrants.AddRange(given, received, unrelated);
        await core.SaveChangesAsync();
        using var admin = DbFixture.As("local");

        var people = new HouseholdPeople(core);
        var removed = await people.RemoveMemberAsync(leaving.Name);
        var again = await people.RemoveMemberAsync(leaving.Name);

        Assert.Equal((1, 2, 1), removed);
        Assert.Equal((0, 0, 0), again);
        await using var check = fx.Core();
        Assert.True(await check.DataSubjects.AnyAsync(s => s.Id == leaving.Id));
        Assert.False(await check.PersonAccounts.AnyAsync(a => a.PersonId == leaving.Id));
        Assert.Null((await check.AccessGrants.SingleAsync(g => g.Id == unrelated.Id)).RevokedAt);
        Assert.NotNull((await check.GoalShares.SingleAsync(s => s.GoalId == goal.Id)).RevokedAt);
        Assert.Equal(
            2,
            await check.GrantEvents.CountAsync(e =>
                e.Action == "revoked" && (e.GrantId == given.Id || e.GrantId == received.Id)
            )
        );
    }
}
