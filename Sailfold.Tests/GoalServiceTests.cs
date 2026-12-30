using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Goals;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Goals against a real database: privacy, sharing, guardians, time zones, duplicates, corrections and state.</summary>
public sealed class GoalServiceTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // 02:00 UTC on 10 March is still 9 March in New York.
    private static readonly DateTimeOffset Start = new(2026, 3, 10, 2, 0, 0, TimeSpan.Zero);

    private GoalService Service(Clock? clock = null) =>
        new(fx.Get<IDbContextFactory<CoreDbContext>>(), clock ?? new Clock(Start));

    private static NewGoal Request(string? title = null, string zone = "America/New_York") =>
        new(
            title ?? "Synthetic reading " + Guid.NewGuid().ToString("N")[..8],
            10,
            "pages",
            "daily",
            zone
        );

    /// <summary>The goal's time zone decides today, so the same moment falls on different days.</summary>
    [DbFact]
    public async Task Today_follows_the_goal_time_zone()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);

        var (west, _) = await Service().CreateAsync(Request());
        var (utc, _) = await Service().CreateAsync(Request(zone: "Etc/UTC"));
        var (checkIn, _) = await Service().CheckInAsync(west.Id, 5, null, null, false);

        Assert.Equal(new DateOnly(2026, 3, 9), west.StartsOn);
        Assert.Equal(new DateOnly(2026, 3, 10), utc.StartsOn);
        Assert.Equal(new DateOnly(2026, 3, 9), checkIn.Date);
        var future = await Assert.ThrowsAsync<ToolException>(() =>
            Service().CheckInAsync(west.Id, 5, "2026-03-10", null, false)
        );
        Assert.Contains("outside this goal", future.Message);
    }

    /// <summary>A login linked to no person is refused the way every feature refuses it.</summary>
    [DbFact]
    public async Task Unlinked_login_is_refused_with_the_shared_message()
    {
        using var _ = DbFixture.As("synthetic-unlinked-" + Guid.NewGuid().ToString("N"));

        var refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Service().ListAsync(false)
        );

        Assert.Equal(
            "This login is not linked to a person in the household, so it has no goals. Ask the household administrator to link it.",
            refused.Message
        );
    }

    /// <summary>Each invalid value is refused with its cause.</summary>
    [DbFact]
    public async Task Invalid_values_name_the_cause()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goals = Service();

        foreach (
            var (request, cause) in new (NewGoal, string)[]
            {
                (Request() with { Title = " " }, "title"),
                (Request() with { Target = 0 }, "target"),
                (Request() with { Target = 1.00001m }, "4 decimal places"),
                (Request() with { Period = "yearly" }, "not a period"),
                (Request() with { TimeZone = "Nowhere/Town" }, "time zone"),
                (Request() with { Days = "funday" }, "not a weekday"),
                (Request() with { Period = "weekly", Days = "mon" }, "only to a daily"),
                (Request() with { StartsOn = "03/01/2026" }, "yyyy-MM-dd"),
                (Request() with { EndsOn = "2026-01-01" }, "before startsOn"),
                (Request() with { StartsOn = "1999-01-01" }, "years ago"),
            }
        )
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => goals.CreateAsync(request));
            Assert.Contains(cause, error.Message);
        }
        var (goal, _) = await goals.CreateAsync(Request());
        var negative = await Assert.ThrowsAsync<ToolException>(() =>
            goals.CheckInAsync(goal.Id, -1, null, null, false)
        );
        Assert.Contains("amount", negative.Message);
    }

    /// <summary>Creating a goal or recording a check-in twice adds nothing; a different definition under the same name is refused.</summary>
    [DbFact]
    public async Task Repeating_a_write_adds_nothing()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goals = Service();
        var request = Request();

        var (first, existed) = await goals.CreateAsync(request);
        var (again, existedAgain) = await goals.CreateAsync(
            request with
            {
                Title = request.Title.ToUpperInvariant(),
                Unit = "Pages",
            }
        );
        var (entry, _) = await goals.CheckInAsync(first.Id, 5, null, null, false);
        var (repeat, recorded) = await goals.CheckInAsync(first.Id, 5.0m, "2026-03-09", " ", false);

        Assert.False(existed);
        Assert.True(existedAgain);
        Assert.Equal(first.Id, again.Id);
        Assert.True(recorded);
        Assert.Equal(entry.Id, repeat.Id);
        await goals.CheckInAsync(first.Id, 5, null, null, addAnother: true);
        Assert.Equal(2, (await goals.CheckInsAsync(first.Id, null, null, false)).Count);
        var clash = await Assert.ThrowsAsync<ToolException>(() =>
            goals.CreateAsync(request with { Target = 99 })
        );
        Assert.Contains("already exists", clash.Message);
    }

    /// <summary>A correction changes progress and keeps the original; an entry is corrected only once.</summary>
    [DbFact]
    public async Task Corrections_keep_history()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goals = Service();
        var (goal, _) = await goals.CreateAsync(Request());
        var (entry, _) = await goals.CheckInAsync(goal.Id, 3, null, null, false);

        var corrected = await goals.CorrectAsync(entry.Id, 12, null, null, false);
        var report = await goals.ProgressAsync(goal.Id, 14, null);

        Assert.Equal(entry.Id, corrected.Corrects);
        Assert.Equal("met", Assert.Single(report.Periods).Status);
        var twice = await Assert.ThrowsAsync<ToolException>(() =>
            goals.CorrectAsync(entry.Id, 1, null, null, false)
        );
        Assert.Contains("already corrected", twice.Message);
        var unchanged = await Assert.ThrowsAsync<ToolException>(() =>
            goals.CorrectAsync(corrected.Id, null, null, null, false)
        );
        Assert.Contains("Nothing would change", unchanged.Message);

        await goals.CorrectAsync(corrected.Id, null, null, null, remove: true);

        Assert.Empty(await goals.CheckInsAsync(goal.Id, null, null, false));
        Assert.Equal(3, (await goals.CheckInsAsync(goal.Id, null, null, true)).Count);
    }

    /// <summary>A goal is invisible to other members until shared, then readable without notes, and hidden again once revoked.</summary>
    [DbFact]
    public async Task Goals_are_private_until_shared()
    {
        var owner = fx.NewPerson("Goal");
        var other = fx.NewPerson("Goal");
        var goals = Service();
        Guid id,
            entryId;
        using (DbFixture.As(owner.Login))
        {
            var (goal, _) = await goals.CreateAsync(Request());
            id = goal.Id;
            entryId = (await goals.CheckInAsync(id, 4, null, "synthetic note", false)).CheckIn.Id;
        }

        using (DbFixture.As(other.Login))
        {
            Assert.DoesNotContain(await goals.ListAsync(true), g => g.Id == id);
            var denied = await Assert.ThrowsAsync<ToolException>(() =>
                goals.ProgressAsync(id, 14, null)
            );
            var unknown = await Assert.ThrowsAsync<ToolException>(() =>
                goals.ProgressAsync(Guid.NewGuid(), 14, null)
            );
            Assert.Equal(unknown.Message, denied.Message);
            await Assert.ThrowsAsync<ToolException>(() => goals.ShareAsync(id, other.Name));
        }

        using (DbFixture.As(owner.Login))
        {
            Assert.False((await goals.ShareAsync(id, other.Name)).AlreadyShared);
            Assert.True((await goals.ShareAsync(id, other.Name)).AlreadyShared);
        }

        using (DbFixture.As(other.Login))
        {
            var seen = Assert.Single(await goals.ListAsync(false), g => g.Id == id);
            Assert.False(seen.CanEdit);
            Assert.Empty(seen.SharedWith);
            Assert.Null(Assert.Single(await goals.CheckInsAsync(id, null, null, false)).Note);
            await goals.ProgressAsync(id, 14, null);
            await Assert.ThrowsAsync<ToolException>(() =>
                goals.CheckInAsync(id, 1, null, null, false)
            );
            await Assert.ThrowsAsync<ToolException>(() =>
                goals.CorrectAsync(entryId, 1, null, null, false)
            );
            await Assert.ThrowsAsync<ToolException>(() =>
                goals.SetStateAsync(id, "archive", null, null)
            );
            Assert.True(await goals.RevokeShareAsync(id, "me"));
            await Assert.ThrowsAsync<ToolException>(() => goals.ProgressAsync(id, 14, null));
        }

        await using var core = fx.Core();
        var log = await core.AccessLog.Where(e => e.SubjectId == owner.Id).ToListAsync();
        Assert.Contains(log, e => e.Domain == "goals" && e.Outcome == "denied");
        Assert.Contains(log, e => e.Tool == "get_goal_progress" && e.Outcome == "allowed");
    }

    /// <summary>A guardian manages a child's goals; another adult cannot create goals for someone else.</summary>
    [DbFact]
    public async Task Guardians_manage_a_childs_goals_and_others_cannot()
    {
        var parent = fx.NewPerson("Goal");
        var child = fx.NewPerson("Goal");
        var other = fx.NewPerson("Goal");
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    GuardianId = parent.Id,
                    ChildId = child.Id,
                    StartsOn = new DateOnly(2020, 1, 1),
                }
            );
            await core.SaveChangesAsync();
        }
        var goals = Service();

        using (DbFixture.As(other.Login))
        {
            var refused = await Assert.ThrowsAsync<ToolException>(() =>
                goals.CreateAsync(Request() with { Person = child.Name })
            );
            Assert.Contains("only for yourself or a child", refused.Message);
        }
        using var _ = DbFixture.As(parent.Login);
        var (goal, _) = await goals.CreateAsync(Request() with { Person = child.Name });
        await goals.CheckInAsync(goal.Id, 1, null, null, false);
        Assert.Equal(child.Name, goal.Person);
        Assert.Contains(await goals.ListAsync(false), g => g.Id == goal.Id && g.CanEdit);
    }

    /// <summary>A pause that meets earlier ones is saved as one range with them, and repeating it changes nothing.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Overlapping_pauses_are_saved_as_one_range()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goals = Service();
        var (goal, _) = await goals.CreateAsync(Request(zone: "Etc/UTC"));

        await goals.SetStateAsync(goal.Id, "pause", "2026-03-10", "2026-03-12");
        Assert.True((await goals.SetStateAsync(goal.Id, "pause", "2026-03-11", "2026-03-14")).Changed);
        Assert.Equal([("2026-03-10", "2026-03-14")], await Pauses(goal.Id));

        await goals.SetStateAsync(goal.Id, "pause", "2026-03-18", "2026-03-20");
        Assert.True((await goals.SetStateAsync(goal.Id, "pause", "2026-03-13", "2026-03-19")).Changed);
        Assert.False((await goals.SetStateAsync(goal.Id, "pause", "2026-03-13", "2026-03-19")).Changed);
        Assert.Equal([("2026-03-10", "2026-03-20")], await Pauses(goal.Id));
    }

    /// <summary>Restoring a goal whose archived days meet a pause saves one range.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Restoring_over_a_pause_saves_one_range()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var clock = new Clock(Start);
        var goals = Service(clock);
        var (goal, _) = await goals.CreateAsync(Request(zone: "Etc/UTC"));
        await goals.SetStateAsync(goal.Id, "pause", "2026-03-10", "2026-03-15");
        clock.Now = Start.AddDays(1);
        await goals.SetStateAsync(goal.Id, "archive", null, null);
        clock.Now = Start.AddDays(4);

        Assert.True((await goals.SetStateAsync(goal.Id, "restore", null, null)).Changed);
        Assert.False((await goals.SetStateAsync(goal.Id, "restore", null, null)).Changed);

        Assert.Equal([("2026-03-10", "2026-03-15")], await Pauses(goal.Id));
    }

    private async Task<List<(string, string?)>> Pauses(Guid goalId)
    {
        await using var core = await fx.Get<IDbContextFactory<CoreDbContext>>().CreateDbContextAsync();
        var rows = await core.GoalPauses.AsNoTracking().Where(p => p.GoalId == goalId).OrderBy(p => p.StartsOn).ToListAsync();
        return rows.Select(p => (p.StartsOn.ToString("yyyy-MM-dd"), p.EndsOn?.ToString("yyyy-MM-dd"))).ToList();
    }

    /// <summary>Pause, resume, archive and restore are repeatable, and paused or archived days are not missed.</summary>
    [DbFact]
    public async Task Paused_and_archived_days_are_not_missed()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var clock = new Clock(Start);
        var goals = Service(clock);
        var (goal, _) = await goals.CreateAsync(Request(zone: "Etc/UTC"));

        Assert.True((await goals.SetStateAsync(goal.Id, "pause", null, null)).Changed);
        Assert.False((await goals.SetStateAsync(goal.Id, "pause", null, null)).Changed);
        clock.Now = Start.AddDays(2);
        Assert.True((await goals.SetStateAsync(goal.Id, "resume", null, null)).Changed);
        Assert.False((await goals.SetStateAsync(goal.Id, "resume", null, null)).Changed);
        Assert.True((await goals.SetStateAsync(goal.Id, "archive", null, null)).Changed);
        var archived = await Assert.ThrowsAsync<ToolException>(() =>
            goals.CheckInAsync(goal.Id, 1, null, null, false)
        );
        Assert.Contains("archived", archived.Message);
        clock.Now = Start.AddDays(4);
        Assert.True((await goals.SetStateAsync(goal.Id, "restore", null, null)).Changed);

        var report = await goals.ProgressAsync(goal.Id, 14, null);

        Assert.Equal(
            ["paused", "paused", "paused", "paused", "in_progress"],
            report.Periods.Select(p => p.Status)
        );
        var bad = await Assert.ThrowsAsync<ToolException>(() =>
            goals.SetStateAsync(goal.Id, "delete", null, null)
        );
        Assert.Contains("not an action", bad.Message);
    }
}
