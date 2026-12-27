using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Wellness;
using Sailfold.Lens.Wellness.Models;
using Sailfold.Lens.Wellness.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Check-ins suggested from stored app usage: nothing is recorded or completed until the person accepts a day.</summary>
public sealed class GoalSuggestionTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string App = "com.example.reader";

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
    }

    private GoalService Service() =>
        new(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            new Clock(),
            new AppUsageGoalSource(
                new UsageService(
                    fx.Get<IDbContextFactory<WellnessDbContext>>(),
                    fx.Get<IDbContextFactory<CoreDbContext>>()
                )
            )
        );

    private async Task<GoalView> GoalAsync(string unit = "minutes") =>
        (
            await Service()
                .CreateAsync(
                    new NewGoal(
                        "Synthetic reading " + Guid.NewGuid().ToString("N")[..8],
                        30,
                        unit,
                        "daily",
                        "Etc/UTC",
                        StartsOn: "2026-03-01"
                    )
                )
        ).Goal;

    private async Task UsageAsync(Guid person, int day, int seconds, bool complete = true)
    {
        await using var db = await fx.Get<IDbContextFactory<WellnessDbContext>>().CreateDbContextAsync();
        var at = new DateTimeOffset(2026, 3, day, 0, 0, 0, TimeSpan.Zero);
        var device = new UsageDevice
        {
            Id = Guid.NewGuid(),
            HouseholdId = fx.HouseholdId,
            SubjectId = person,
            Access = "granted",
            TimeZone = "Etc/UTC",
            LastCollectedAt = at,
            LastSyncedAt = at,
        };
        db.Devices.Add(device);
        db.Days.Add(
            new UsageDay
            {
                DeviceId = device.Id,
                Date = new DateOnly(2026, 3, day),
                HouseholdId = fx.HouseholdId,
                SubjectId = person,
                StartsAt = at,
                EndsAt = at.AddDays(1),
                TimeZone = "Etc/UTC",
                Complete = complete,
                TotalSeconds = seconds,
                CollectedAt = at,
                Apps =
                [
                    new AppUsage
                    {
                        DeviceId = device.Id,
                        Date = new DateOnly(2026, 3, day),
                        Package = App,
                        HouseholdId = fx.HouseholdId,
                        SubjectId = person,
                        Seconds = seconds,
                    },
                ],
            }
        );
        await db.SaveChangesAsync();
    }

    /// <summary>Usage well past the target is only suggested: no check-in appears and no period becomes met.</summary>
    [DbFact]
    public async Task A_suggestion_never_records_or_completes_anything()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goal = await GoalAsync();
        await UsageAsync(owner.Id, 8, 5400);
        await UsageAsync(owner.Id, 9, 90);
        await UsageAsync(owner.Id, 10, 5400, complete: false);

        for (var i = 0; i < 2; i++)
        {
            var suggestions = await Service().SuggestAsync(goal.Id, App, null, "2026-03-10");
            Assert.Equal(
                [(new DateOnly(2026, 3, 8), 90m), (new DateOnly(2026, 3, 9), 1.5m)],
                suggestions.Select(s => (s.Date, s.Amount))
            );
            Assert.All(suggestions, s => Assert.Null(s.AlreadyRecorded));
        }

        Assert.Empty(await Service().CheckInsAsync(goal.Id, null, null, true));
        var progress = await Service().ProgressAsync(goal.Id, 14, null);
        Assert.Equal(0, progress.Summary.Met);
    }

    /// <summary>Accepting records that day alone with its source; accepting again adds nothing.</summary>
    [DbFact]
    public async Task Accepting_records_one_day_once_with_its_source()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goal = await GoalAsync();
        await UsageAsync(owner.Id, 8, 2400);
        await UsageAsync(owner.Id, 9, 2400);

        var (first, existed) = await Service().AcceptSuggestionAsync(goal.Id, App, "2026-03-08", false);
        var (second, repeated) = await Service().AcceptSuggestionAsync(goal.Id, App, "2026-03-08", true);

        Assert.False(existed);
        Assert.True(repeated);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(40m, first.Amount);
        Assert.Equal("app-usage:" + App, first.Evidence);
        var only = Assert.Single(await Service().CheckInsAsync(goal.Id, null, null, true));
        Assert.Equal(new DateOnly(2026, 3, 8), only.Date);
        Assert.Equal(1, (await Service().ProgressAsync(goal.Id, 14, null)).Summary.Met);
    }

    /// <summary>A day already entered by hand is not duplicated unless the person says it is extra.</summary>
    [DbFact]
    public async Task A_hand_entered_day_is_not_duplicated()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var goal = await GoalAsync();
        await UsageAsync(owner.Id, 9, 2400);
        await Service().CheckInAsync(goal.Id, 40, "2026-03-09", null, false);

        var suggestion = Assert.Single(await Service().SuggestAsync(goal.Id, App, null, null));
        var refused = await Assert.ThrowsAsync<ToolException>(() =>
            Service().AcceptSuggestionAsync(goal.Id, App, "2026-03-09", false)
        );

        Assert.Equal(40m, suggestion.AlreadyRecorded);
        Assert.Contains("addAnother", refused.Message);
        Assert.Single(await Service().CheckInsAsync(goal.Id, null, null, true));
    }

    /// <summary>A goal that does not count time, a day without use and a too-long range are refused with the cause.</summary>
    [DbFact]
    public async Task Unusable_requests_name_the_cause()
    {
        var owner = fx.NewPerson("Goal");
        using var _ = DbFixture.As(owner.Login);
        var pages = await GoalAsync("pages");
        var goal = await GoalAsync("hours");

        var unit = await Assert.ThrowsAsync<ToolException>(() =>
            Service().SuggestAsync(pages.Id, App, null, null)
        );
        var nothing = await Assert.ThrowsAsync<ToolException>(() =>
            Service().AcceptSuggestionAsync(goal.Id, App, "2026-03-09", false)
        );
        var range = await Assert.ThrowsAsync<ToolException>(() =>
            Service().SuggestAsync(goal.Id, App, "2026-01-01", "2026-03-09")
        );

        Assert.Contains("minutes or hours", unit.Message);
        Assert.Contains("nothing to accept", nothing.Message);
        Assert.Contains("at most 31 days", range.Message);
    }

    /// <summary>A person the goal is shared with can neither see suggestions nor accept one, and does not see the source.</summary>
    [DbFact]
    public async Task A_shared_reader_cannot_suggest_accept_or_see_the_source()
    {
        var owner = fx.NewPerson("Goal");
        var reader = fx.NewPerson("Goal");
        GoalView goal;
        using (DbFixture.As(owner.Login))
        {
            goal = await GoalAsync();
            await UsageAsync(owner.Id, 9, 2400);
            await Service().AcceptSuggestionAsync(goal.Id, App, "2026-03-09", false);
            await Service().ShareAsync(goal.Id, reader.Name);
        }

        using var _ = DbFixture.As(reader.Login);

        await Assert.ThrowsAsync<ToolException>(() => Service().SuggestAsync(goal.Id, App, null, null));
        await Assert.ThrowsAsync<ToolException>(() =>
            Service().AcceptSuggestionAsync(goal.Id, App, "2026-03-09", false)
        );
        Assert.Null(Assert.Single(await Service().CheckInsAsync(goal.Id, null, null, false)).Evidence);
    }
}
