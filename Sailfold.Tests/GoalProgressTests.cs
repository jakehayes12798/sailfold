using Sailfold.Data;
using Sailfold.Lens.Goals;

namespace Sailfold.Tests;

/// <summary>The progress calculation: missed periods, pauses, corrections, partial periods and streaks. No database, synthetic data.</summary>
public sealed class GoalProgressTests
{
    // 2026-03-02 is a Monday.
    private static readonly DateOnly Monday = new(2026, 3, 2);

    private static Goal NewGoal(string period = Goal.Daily, decimal target = 10) =>
        new()
        {
            Target = target,
            Unit = "pages",
            Period = period,
            StartsOn = Monday,
        };

    private static GoalCheckIn On(int day, decimal amount) =>
        new() { Date = Monday.AddDays(day), Amount = amount };

    private static IReadOnlyList<string> Statuses(
        Goal goal,
        int asOfDay,
        IReadOnlyCollection<GoalPause>? pauses = null,
        params GoalCheckIn[] checkIns
    ) =>
        GoalProgress
            .Periods(goal, pauses ?? [], checkIns, Monday.AddDays(asOfDay))
            .Select(p => p.Status)
            .ToList();

    /// <summary>A day without a check-in is no data, a day with too little is below target, and today is unfinished.</summary>
    [Fact]
    public void Missing_low_met_and_unfinished_days_are_told_apart()
    {
        var statuses = Statuses(NewGoal(), 3, null, On(0, 4), On(0, 6), On(2, 0));

        Assert.Equal(["met", "no_data", "below_target", "in_progress"], statuses);
    }

    /// <summary>The missing-data explanation says it is unknown, not that the activity did not happen.</summary>
    [Fact]
    public void No_data_is_explained()
    {
        var period = GoalProgress.Periods(NewGoal(), [], [], Monday.AddDays(1))[0];

        Assert.Contains("not known whether this happened", period.Explanation);
    }

    /// <summary>Superseded and withdrawn rows do not count.</summary>
    [Fact]
    public void Corrected_and_withdrawn_check_ins_are_ignored()
    {
        var wrong = On(0, 100);
        wrong.IsSuperseded = true;
        var removal = On(0, 100);
        removal.IsRemoval = true;

        var period = GoalProgress.Periods(NewGoal(), [], [wrong, removal, On(0, 3)], Monday)[0];

        Assert.Equal(3, period.Total);
        Assert.Equal(1, period.CheckIns);
    }

    /// <summary>Paused days are not missed and do not break a streak.</summary>
    [Fact]
    public void Pauses_keep_the_streak()
    {
        GoalPause[] pauses = [new() { StartsOn = Monday.AddDays(1), EndsOn = Monday.AddDays(2) }];

        var periods = GoalProgress.Periods(
            NewGoal(),
            pauses,
            [On(0, 10), On(3, 10)],
            Monday.AddDays(4)
        );
        var summary = GoalProgress.Summarize(periods);

        Assert.Equal(
            ["met", "paused", "paused", "met", "in_progress"],
            periods.Select(p => p.Status)
        );
        Assert.Equal(2, summary.CurrentStreak);
        Assert.Equal(2, summary.NotCounted);
        Assert.Equal(0, summary.NoData);
    }

    /// <summary>A missed period ends the current streak but keeps the longest one.</summary>
    [Fact]
    public void A_missed_day_resets_the_current_streak()
    {
        var summary = GoalProgress.Summarize(
            GoalProgress.Periods(
                NewGoal(),
                [],
                [On(0, 10), On(1, 10), On(3, 10)],
                Monday.AddDays(3)
            )
        );

        Assert.Equal((1, 2, 1), (summary.CurrentStreak, summary.LongestStreak, summary.NoData));
    }

    /// <summary>Only scheduled weekdays count; activity on another day is shown but not counted.</summary>
    [Fact]
    public void Unscheduled_days_are_not_counted()
    {
        var goal = NewGoal();
        goal.Weekdays = 1 << (int)DayOfWeek.Monday;

        var statuses = Statuses(goal, 7, null, On(1, 10));

        Assert.Equal(["no_data", "unscheduled", "in_progress"], statuses);
    }

    /// <summary>A week runs Monday to Sunday; a partly paused or partly started week is not counted against the person.</summary>
    [Fact]
    public void Partial_weeks_are_not_counted_unless_met()
    {
        var goal = NewGoal(Goal.Weekly);
        goal.StartsOn = Monday.AddDays(2);
        GoalPause[] pauses = [new() { StartsOn = Monday.AddDays(8), EndsOn = Monday.AddDays(8) }];

        var periods = GoalProgress.Periods(goal, pauses, [On(2, 3)], Monday.AddDays(21));

        Assert.Equal(Monday, periods[0].From);
        Assert.Equal(Monday.AddDays(6), periods[0].To);
        Assert.Equal(
            ["partial", "partial", "no_data", "in_progress"],
            periods.Select(p => p.Status)
        );
    }

    /// <summary>Months use calendar boundaries and a finished month below target is reported as such.</summary>
    [Fact]
    public void Months_follow_the_calendar()
    {
        var goal = NewGoal(Goal.Monthly);
        goal.StartsOn = new DateOnly(2026, 2, 1);

        var periods = GoalProgress.Periods(
            goal,
            [],
            [new() { Date = new DateOnly(2026, 2, 28), Amount = 5 }],
            new DateOnly(2026, 3, 1)
        );

        Assert.Equal(new DateOnly(2026, 2, 28), periods[0].To);
        Assert.Equal(["below_target", "in_progress"], periods.Select(p => p.Status));
    }

    /// <summary>Nothing is produced from the archive day on, and the last day before the end is judged as finished.</summary>
    [Fact]
    public void Archiving_and_ending_stop_the_history()
    {
        var archived = NewGoal();
        archived.ArchivedOn = Monday.AddDays(2);
        var ended = NewGoal();
        ended.EndsOn = Monday;

        Assert.Equal(["no_data", "no_data"], Statuses(archived, 5));
        Assert.Equal(["no_data"], Statuses(ended, 5));
    }
}
