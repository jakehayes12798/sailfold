using System.Globalization;
using Sailfold.Data;

namespace Sailfold.Lens.Goals;

/// <summary>How one period of a goal turned out.</summary>
public static class PeriodStatus
{
    /// <summary>The target was reached.</summary>
    public const string Met = "met";

    /// <summary>Something was recorded, but less than the target.</summary>
    public const string BelowTarget = "below_target";

    /// <summary>Nothing was recorded, so it is not known whether the activity happened.</summary>
    public const string NoData = "no_data";

    /// <summary>The period has not finished.</summary>
    public const string InProgress = "in_progress";

    /// <summary>The goal was paused for the whole period.</summary>
    public const string Paused = "paused";

    /// <summary>The goal was active for only part of the period and the target was not reached; it is not counted against anyone.</summary>
    public const string Partial = "partial";

    /// <summary>Activity was recorded on a day the goal is not scheduled; it is not counted either way.</summary>
    public const string Unscheduled = "unscheduled";
}

/// <summary>One day, week or month of a goal.</summary>
/// <param name="From">The first day of the period.</param>
/// <param name="To">The last day of the period.</param>
/// <param name="Status">One of the <see cref="PeriodStatus">PeriodStatus</see> values.</param>
/// <param name="Total">The sum of the current check-ins dated in the period.</param>
/// <param name="CheckIns">How many current check-ins the period has.</param>
/// <param name="Explanation">Why the period has this status, including what is missing.</param>
public sealed record GoalPeriod(
    DateOnly From,
    DateOnly To,
    string Status,
    decimal Total,
    int CheckIns,
    string Explanation
);

/// <summary>The counts over a goal's whole history.</summary>
/// <param name="Met">Periods that reached the target.</param>
/// <param name="BelowTarget">Finished periods with less than the target recorded.</param>
/// <param name="NoData">Finished periods with nothing recorded.</param>
/// <param name="NotCounted">Paused, partial and unscheduled periods, which count neither way.</param>
/// <param name="CurrentStreak">Met periods in a row up to now; uncounted and unfinished periods do not break it.</param>
/// <param name="LongestStreak">The longest run of met periods.</param>
public sealed record GoalSummary(
    int Met,
    int BelowTarget,
    int NoData,
    int NotCounted,
    int CurrentStreak,
    int LongestStreak
);

/// <summary>
/// Works out progress from the goal, its pauses and its current check-ins. It reads no clock and no database, so the same
/// inputs always give the same result.
/// </summary>
public static class GoalProgress
{
    /// <summary>Computes every period from the goal's start up to a day.</summary>
    /// <param name="goal">The goal definition.</param>
    /// <param name="pauses">Its pauses.</param>
    /// <param name="checkIns">Its check-ins; superseded and removal rows are ignored.</param>
    /// <param name="asOf">The day, in the goal's time zone, to compute up to. It counts as unfinished.</param>
    /// <returns>The periods, oldest first. A day the schedule skips and that has no check-in is left out.</returns>
    public static IReadOnlyList<GoalPeriod> Periods(
        Goal goal,
        IReadOnlyCollection<GoalPause> pauses,
        IEnumerable<GoalCheckIn> checkIns,
        DateOnly asOf
    )
    {
        var current = checkIns
            .Where(c => !c.IsSuperseded && !c.IsRemoval)
            .ToLookup(c => Bucket(goal.Period, c.Date).From);
        // The last day that can be active: the goal's end, the day before archiving, or the day asked about.
        var last = asOf;
        if (goal.EndsOn is { } ends && ends < last)
            last = ends;
        if (goal.ArchivedOn is { } archived && archived.AddDays(-1) < last)
            last = archived.AddDays(-1);

        var periods = new List<GoalPeriod>();
        for (
            var (from, to) = Bucket(goal.Period, goal.StartsOn);
            from <= last;
            (from, to) = Bucket(goal.Period, to.AddDays(1))
        )
        {
            var entries = current[from].ToList();
            var total = entries.Sum(c => c.Amount);
            var (days, active, paused, scheduled) = (0, 0, 0, 0);
            for (var day = from; day <= to; day = day.AddDays(1))
            {
                days++;
                if ((goal.Weekdays & (1 << (int)day.DayOfWeek)) == 0)
                    continue;
                scheduled++;
                if (pauses.Any(p => p.StartsOn <= day && (p.EndsOn is null || day <= p.EndsOn)))
                    paused++;
                else if (
                    day >= goal.StartsOn
                    && (goal.EndsOn is null || day <= goal.EndsOn)
                    && (goal.ArchivedOn is null || day < goal.ArchivedOn)
                )
                    active++;
            }

            var recorded = $"{Number(total)} of {Number(goal.Target)} {goal.Unit} recorded";
            string status,
                why;
            if (scheduled == 0)
            {
                if (entries.Count == 0)
                    continue;
                (status, why) = (
                    PeriodStatus.Unscheduled,
                    $"Not a scheduled day. {Number(total)} {goal.Unit} recorded."
                );
            }
            else if (entries.Count > 0 && total >= goal.Target)
                (status, why) = (PeriodStatus.Met, recorded + ".");
            else if (active == 0 && paused > 0)
                (status, why) = (PeriodStatus.Paused, "Paused.");
            else if (to >= asOf && last == asOf)
                (status, why) = (
                    PeriodStatus.InProgress,
                    entries.Count == 0
                        ? "Not finished. Nothing recorded yet."
                        : $"Not finished. {recorded} so far."
                );
            else if (active < scheduled || scheduled < days && goal.Period != Goal.Daily)
                (status, why) = (
                    PeriodStatus.Partial,
                    $"The goal was active for only part of this period, so it is not counted. {recorded}."
                );
            else if (entries.Count == 0)
                (status, why) = (
                    PeriodStatus.NoData,
                    "No check-in, so it is not known whether this happened. Add one if it did."
                );
            else
                (status, why) = (PeriodStatus.BelowTarget, recorded + ".");
            periods.Add(new GoalPeriod(from, to, status, total, entries.Count, why));
        }
        return periods;
    }

    /// <summary>Counts the periods and streaks.</summary>
    /// <param name="periods">The periods, oldest first.</param>
    /// <returns>The summary.</returns>
    public static GoalSummary Summarize(IReadOnlyList<GoalPeriod> periods)
    {
        var (met, below, noData, skipped, run, longest) = (0, 0, 0, 0, 0, 0);
        foreach (var period in periods)
        {
            switch (period.Status)
            {
                case PeriodStatus.Met:
                    met++;
                    longest = Math.Max(longest, ++run);
                    break;
                case PeriodStatus.BelowTarget:
                    below++;
                    run = 0;
                    break;
                case PeriodStatus.NoData:
                    noData++;
                    run = 0;
                    break;
                case PeriodStatus.InProgress:
                    break;
                default:
                    skipped++;
                    break;
            }
        }
        return new GoalSummary(met, below, noData, skipped, run, longest);
    }

    /// <summary>Finds the period that holds a day. Weeks run Monday to Sunday.</summary>
    /// <param name="period">daily, weekly or monthly.</param>
    /// <param name="day">The day.</param>
    /// <returns>The first and last day of the period.</returns>
    public static (DateOnly From, DateOnly To) Bucket(string period, DateOnly day)
    {
        switch (period)
        {
            case Goal.Weekly:
                var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
                return (monday, monday.AddDays(6));
            case Goal.Monthly:
                var first = new DateOnly(day.Year, day.Month, 1);
                return (first, first.AddMonths(1).AddDays(-1));
            default:
                return (day, day);
        }
    }

    private static string Number(decimal value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);
}
