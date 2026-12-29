using System.Globalization;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Goals;

/// <summary>What a caller supplies to create a goal.</summary>
/// <param name="Title">The goal's name.</param>
/// <param name="Target">The amount to reach each period.</param>
/// <param name="Unit">What the amount counts.</param>
/// <param name="Period">daily, weekly or monthly.</param>
/// <param name="TimeZone">An IANA time zone such as <c>America/New_York</c>.</param>
/// <param name="Days">For a daily goal, the scheduled weekdays such as <c>mon,wed,fri</c>; blank means every day.</param>
/// <param name="StartsOn">The first day as yyyy-MM-dd; blank means today.</param>
/// <param name="EndsOn">The last day as yyyy-MM-dd; blank means no end.</param>
/// <param name="Person">Whose goal it is; blank or <c>me</c> means the caller, otherwise a child the caller is guardian of.</param>
public sealed record NewGoal(
    string Title,
    decimal Target,
    string Unit,
    string Period,
    string TimeZone,
    string? Days = null,
    string? StartsOn = null,
    string? EndsOn = null,
    string? Person = null
);

/// <summary>A goal as shown to a caller.</summary>
/// <param name="Id">The goal id.</param>
/// <param name="Person">Whose goal it is.</param>
/// <param name="Title">Its name.</param>
/// <param name="Target">The amount to reach each period.</param>
/// <param name="Unit">What the amount counts.</param>
/// <param name="Period">daily, weekly or monthly.</param>
/// <param name="Days">The scheduled weekdays of a daily goal, or null when it is every day.</param>
/// <param name="TimeZone">The time zone that decides the day.</param>
/// <param name="StartsOn">The first day.</param>
/// <param name="EndsOn">The last day, if any.</param>
/// <param name="ArchivedOn">The day it was archived, if it was.</param>
/// <param name="PausedNow">Whether today falls in a pause.</param>
/// <param name="CanEdit">Whether the caller may record, correct, pause and share it.</param>
/// <param name="SharedWith">Who it is shared with; empty for a caller who cannot edit it.</param>
public sealed record GoalView(
    Guid Id,
    string Person,
    string Title,
    decimal Target,
    string Unit,
    string Period,
    string? Days,
    string TimeZone,
    DateOnly StartsOn,
    DateOnly? EndsOn,
    DateOnly? ArchivedOn,
    bool PausedNow,
    bool CanEdit,
    IReadOnlyList<string> SharedWith
);

/// <summary>A goal's progress up to a day.</summary>
/// <param name="Goal">The goal.</param>
/// <param name="AsOf">The day progress was computed up to, in the goal's time zone.</param>
/// <param name="Summary">Counts and streaks over the whole history.</param>
/// <param name="Periods">The most recent periods, oldest first.</param>
public sealed record GoalProgressReport(
    GoalView Goal,
    DateOnly AsOf,
    GoalSummary Summary,
    IReadOnlyList<GoalPeriod> Periods
);

/// <summary>A check-in as shown to a caller.</summary>
/// <param name="Id">The id used to correct it.</param>
/// <param name="Date">The day of the activity.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Note">The private note; null for a caller who cannot edit the goal.</param>
/// <param name="RecordedAt">When it was entered.</param>
/// <param name="Corrects">The earlier check-in it corrects, if any.</param>
/// <param name="Superseded">Whether a later correction replaced it.</param>
/// <param name="Removed">Whether this entry withdrew the one it corrects.</param>
/// <param name="Evidence">The source of an accepted suggestion; null when entered by hand or for a caller who cannot edit the goal.</param>
public sealed record CheckInView(
    Guid Id,
    DateOnly Date,
    decimal Amount,
    string? Note,
    DateTimeOffset RecordedAt,
    Guid? Corrects,
    bool Superseded,
    bool Removed,
    string? Evidence
);

/// <summary>
/// Goals, check-ins and sharing. A goal belongs to one person: that person and their active guardians manage it, a person it was
/// shared with may read it without notes, and nothing is implied by household membership. Reads of someone else's goals and
/// refused attempts go to the access log.
/// </summary>
/// <param name="coreFactory">Creates the core database context.</param>
/// <param name="clock">The clock that says what day it is.</param>
/// <param name="activity">Measured activity for suggestions, or null where the host has none.</param>
public sealed class GoalService(
    IDbContextFactory<CoreDbContext> coreFactory,
    TimeProvider clock,
    IGoalActivitySource? activity = null
)
{
    /// <summary>The access log domain for goals.</summary>
    public const string Domain = "goals";

    private const int MaxTitle = 200;
    private const int MaxUnit = 40;
    private const int MaxNote = 1000;
    private const decimal MaxAmount = 1_000_000_000m;
    private const int MaxHistoryYears = 5;
    private const int MaxSuggestedDays = 31;
    private const int MaxApp = 255;
    private const string AppUsage = "app-usage:";

    /// <summary>The most periods or check-ins one call returns.</summary>
    public const int MaxListed = 200;

    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    /// <summary>Creates a private goal. Creating the same goal again returns the existing one.</summary>
    /// <param name="request">The goal.</param>
    /// <returns>The goal and whether it already existed.</returns>
    /// <exception cref="ToolException">A value is invalid, the caller may not create goals for that person, or a different goal has that name.</exception>
    public async Task<(GoalView Goal, bool AlreadyExisted)> CreateAsync(NewGoal request)
    {
        var title = Text(request.Title, "title", MaxTitle);
        var unit = Text(request.Unit, "unit", MaxUnit);
        if (request.Target <= 0)
            throw new ToolException(
                $"The target {request.Target} is not more than zero. Give the amount to reach each period, such as 20 for '20 {unit}'."
            );
        CheckAmount(request.Target, "target");
        var period = request.Period?.Trim().ToLowerInvariant();
        if (period is not (Goal.Daily or Goal.Weekly or Goal.Monthly))
            throw new ToolException(
                $"'{request.Period}' is not a period. Use daily, weekly or monthly."
            );
        var weekdays = Weekdays(request.Days, period);
        var zone = request.TimeZone?.Trim() ?? "";
        var today = Today(Zone(zone));
        var startsOn = Date(request.StartsOn, "startsOn") ?? today;
        var endsOn = Date(request.EndsOn, "endsOn");
        if (startsOn < today.AddYears(-MaxHistoryYears) || startsOn > today.AddYears(1))
            throw new ToolException(
                $"startsOn {Iso(startsOn)} is more than {MaxHistoryYears} years ago or more than a year ahead. Use a date in that range."
            );
        if (endsOn < startsOn)
            throw new ToolException(
                $"endsOn {Iso(endsOn.Value)} is before startsOn {Iso(startsOn)}. Use a later end date or leave it blank."
            );

        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await CallerAsync(core);
        var owner = await OwnerAsync(core, caller, request.Person);
        var key = title.ToLowerInvariant();
        var existing = await core.Goals.SingleOrDefaultAsync(g =>
            g.OwnerPersonId == owner && g.TitleKey == key && g.ArchivedOn == null
        );
        if (existing is not null)
        {
            var same =
                existing.Target == request.Target
                && existing.Unit.Equals(unit, StringComparison.OrdinalIgnoreCase)
                && existing.Period == period
                && existing.Weekdays == weekdays
                && existing.TimeZone == zone
                && (request.StartsOn is not { Length: > 0 } || existing.StartsOn == startsOn)
                && existing.EndsOn == endsOn;
            if (!same)
                throw new ToolException(
                    $"A goal named '{existing.Title}' already exists with a different target or schedule. Archive it with set_goal_state first, or use another title."
                );
            return (await ViewAsync(core, caller.Person, existing), true);
        }

        var goal = new Goal
        {
            OwnerPersonId = owner,
            Title = title,
            TitleKey = key,
            Target = request.Target,
            Unit = unit,
            Period = period,
            Weekdays = weekdays,
            TimeZone = zone,
            StartsOn = startsOn,
            EndsOn = endsOn,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = caller.Login,
        };
        core.Goals.Add(goal);
        await core.SaveChangesAsync();
        return (await ViewAsync(core, caller.Person, goal), false);
    }

    /// <summary>Lists the goals the caller manages or that were shared with them.</summary>
    /// <param name="includeArchived">Whether to include archived goals.</param>
    /// <returns>The goals.</returns>
    public async Task<IReadOnlyList<GoalView>> ListAsync(bool includeArchived)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await CallerAsync(core);
        var me = caller.Person;
        var children = await HouseholdAccess
            .ActiveGuardianships(core)
            .Where(g => g.GuardianId == me)
            .Select(g => g.ChildId)
            .ToListAsync();
        var goals = await core
            .Goals.AsNoTracking()
            .Where(g =>
                g.OwnerPersonId == me
                || children.Contains(g.OwnerPersonId)
                || core.GoalShares.Any(s =>
                    s.GoalId == g.Id && s.GranteePersonId == me && s.RevokedAt == null
                )
            )
            .Where(g => includeArchived || g.ArchivedOn == null)
            .OrderBy(g => g.Title)
            .ToListAsync();
        var views = new List<GoalView>();
        foreach (var goal in goals)
            views.Add(await ViewAsync(core, me, goal));
        foreach (
            var others in goals.Where(g => g.OwnerPersonId != me).GroupBy(g => g.OwnerPersonId)
        )
            await LogAsync(caller, others.Key, "list_goals", "allowed", others.Count());
        return views;
    }

    /// <summary>Computes a goal's progress.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="periods">How many of the latest periods to return.</param>
    /// <param name="asOf">A past day to compute up to as yyyy-MM-dd; blank means today.</param>
    /// <returns>The report.</returns>
    /// <exception cref="ToolException">The goal is not available to the caller, or a value is invalid.</exception>
    public async Task<GoalProgressReport> ProgressAsync(Guid goalId, int periods, string? asOf)
    {
        CheckLimit(periods, "periods");
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, "get_goal_progress", edit: false);
        var today = Today(Zone(goal.TimeZone));
        var day = Date(asOf, "asOf") ?? today;
        if (day > today)
            throw new ToolException(
                $"asOf {Iso(day)} is after today ({Iso(today)} in {goal.TimeZone}). Use today or an earlier date."
            );
        var pauses = await core
            .GoalPauses.AsNoTracking()
            .Where(p => p.GoalId == goal.Id)
            .ToListAsync();
        var checkIns = await core
            .GoalCheckIns.AsNoTracking()
            .Where(c => c.GoalId == goal.Id && c.Date <= day)
            .ToListAsync();
        var all = GoalProgress.Periods(goal, pauses, checkIns, day);
        await LogReadAsync(caller, goal, "get_goal_progress", all.Count);
        return new GoalProgressReport(
            await ViewAsync(core, caller.Person, goal),
            day,
            GoalProgress.Summarize(all),
            all.TakeLast(periods).ToList()
        );
    }

    /// <summary>Records a manual check-in. An identical one already on file is returned instead of a second copy.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="amount">The amount; zero records that nothing was done.</param>
    /// <param name="date">The day as yyyy-MM-dd; blank means today in the goal's time zone.</param>
    /// <param name="note">A private note.</param>
    /// <param name="addAnother">True to record a second identical entry on purpose.</param>
    /// <returns>The check-in and whether it was already recorded.</returns>
    /// <exception cref="ToolException">The goal is not editable by the caller or is archived, or a value is invalid.</exception>
    public async Task<(CheckInView CheckIn, bool AlreadyRecorded)> CheckInAsync(
        Guid goalId,
        decimal amount,
        string? date,
        string? note,
        bool addAnother
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, "record_goal_check_in", edit: true);
        RequireNotArchived(goal);
        CheckAmount(amount, "amount");
        var text = Note(note);
        var day = CheckInDate(goal, date);
        if (!addAnother)
        {
            var same = await core
                .GoalCheckIns.AsNoTracking()
                .FirstOrDefaultAsync(c =>
                    c.GoalId == goal.Id
                    && c.Date == day
                    && c.Amount == amount
                    && c.Note == text
                    && !c.IsSuperseded
                    && !c.IsRemoval
                );
            if (same is not null)
                return (View(same, notes: true), true);
        }
        var entry = Entry(goal, caller.Login, day, amount, text);
        core.GoalCheckIns.Add(entry);
        await core.SaveChangesAsync();
        return (View(entry, notes: true), false);
    }

    /// <summary>Suggests check-ins from measured app use. It reads only: no check-in is created and no progress changes.</summary>
    /// <param name="goalId">The goal, measured in minutes or hours.</param>
    /// <param name="app">The package name of the app the person says counts toward this goal.</param>
    /// <param name="from">The first day as yyyy-MM-dd; blank means six days before <paramref name="to"/>.</param>
    /// <param name="to">The last day as yyyy-MM-dd; blank means yesterday in the goal's time zone.</param>
    /// <returns>One suggestion per finished day with measured use.</returns>
    /// <exception cref="ToolException">The goal is not editable by the caller, is archived or is not measured in time, or a value is invalid.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not read the owner's app usage.</exception>
    public async Task<IReadOnlyList<GoalSuggestion>> SuggestAsync(
        Guid goalId,
        string app,
        string? from,
        string? to
    )
    {
        const string tool = "suggest_goal_check_ins";
        await using var core = await coreFactory.CreateDbContextAsync();
        var (_, goal) = await GoalAsync(core, goalId, tool, edit: true);
        RequireNotArchived(goal);
        var today = Today(Zone(goal.TimeZone));
        var last = Date(to, "to") ?? today.AddDays(-1);
        var first = Date(from, "from") ?? last.AddDays(-6);
        if (first > last || last.DayNumber - first.DayNumber >= MaxSuggestedDays)
            throw new ToolException(
                $"The range {Iso(first)} to {Iso(last)} is not usable. Put from on or before to and ask for at most {MaxSuggestedDays} days."
            );
        return await MeasuredAsync(core, goal, app, first, last, tool);
    }

    /// <summary>
    /// Records one suggested day as a check-in because the person accepted it. The amount is read again from the source, so it
    /// cannot differ from what was measured. Accepting the same day twice adds nothing.
    /// </summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="app">The app's package name.</param>
    /// <param name="date">The day as yyyy-MM-dd.</param>
    /// <param name="addAnother">True to add it beside a check-in already on that day.</param>
    /// <returns>The check-in and whether it was already recorded.</returns>
    /// <exception cref="ToolException">The goal cannot take the check-in, nothing was measured, or the day already has one.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not read the owner's app usage.</exception>
    public async Task<(CheckInView CheckIn, bool AlreadyRecorded)> AcceptSuggestionAsync(
        Guid goalId,
        string app,
        string date,
        bool addAnother
    )
    {
        const string tool = "accept_goal_suggestion";
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, tool, edit: true);
        RequireNotArchived(goal);
        if (string.IsNullOrWhiteSpace(date))
            throw new ToolException(
                "date is blank. Give the suggested day as yyyy-MM-dd, from suggest_goal_check_ins."
            );
        var day = CheckInDate(goal, date);
        var suggestion =
            (await MeasuredAsync(core, goal, app, day, day, tool)).SingleOrDefault()
            ?? throw new ToolException(
                $"No finished day of use of '{app.Trim()}' is stored for {Iso(day)}, so there is nothing to accept. Check the day and package name with suggest_goal_check_ins, or record what the person says with record_goal_check_in."
            );
        var live = await core
            .GoalCheckIns.AsNoTracking()
            .Where(c => c.GoalId == goal.Id && c.Date == day && !c.IsSuperseded && !c.IsRemoval)
            .ToListAsync();
        if (live.FirstOrDefault(c => c.Evidence == suggestion.Evidence) is { } same)
            return (View(same, notes: true), true);
        if (live.Count > 0 && !addAnother)
            throw new ToolException(
                $"{Iso(day)} already has {live.Sum(c => c.Amount):0.####} {goal.Unit} checked in, so the suggestion was not added. Ask whether it is the same activity; set addAnother only if it is extra."
            );
        var entry = Entry(goal, caller.Login, day, suggestion.Amount, null);
        entry.Evidence = suggestion.Evidence;
        core.GoalCheckIns.Add(entry);
        await core.SaveChangesAsync();
        return (View(entry, notes: true), false);
    }

    private async Task<IReadOnlyList<GoalSuggestion>> MeasuredAsync(
        CoreDbContext core,
        Goal goal,
        string? app,
        DateOnly from,
        DateOnly to,
        string tool
    )
    {
        var package = Text(app, "app", MaxApp);
        var secondsPerUnit = goal.Unit.ToLowerInvariant() switch
        {
            "min" or "minute" or "minutes" => 60,
            "h" or "hour" or "hours" => 3600,
            _ => throw new ToolException(
                $"App usage is measured in time, but this goal counts '{goal.Unit}'. Use a goal whose unit is minutes or hours, or record what the person says with record_goal_check_in."
            ),
        };
        if (activity is null)
            throw new ToolException(
                "This server has no activity source, so it cannot suggest check-ins. Use the Sailfold Gateway, or record the check-in by hand."
            );
        var owner = await core
            .DataSubjects.Where(s => s.Id == goal.OwnerPersonId)
            .Select(s => s.DisplayName)
            .FirstAsync();
        var first = from < goal.StartsOn ? goal.StartsOn : from;
        var last = goal.EndsOn < to ? goal.EndsOn.Value : to;
        var days = await activity.AppDaysAsync(owner, package, first, last, tool);
        var recorded = await core
            .GoalCheckIns.AsNoTracking()
            .Where(c => c.GoalId == goal.Id && c.Date >= first && c.Date <= last)
            .Where(c => !c.IsSuperseded && !c.IsRemoval)
            .GroupBy(c => c.Date)
            .Select(g => new { g.Key, Amount = g.Sum(c => c.Amount) })
            .ToDictionaryAsync(g => g.Key, g => g.Amount);
        return days.Select(d => new GoalSuggestion(
                d.Date,
                Math.Floor(d.Seconds * 100m / secondsPerUnit) / 100m,
                goal.Unit,
                AppUsage + package,
                d.Devices,
                d.TimeZones,
                recorded.TryGetValue(d.Date, out var amount) ? amount : null
            ))
            .Where(s => s.Amount > 0)
            .ToList();
    }

    /// <summary>Corrects or withdraws a check-in, keeping the original in the history.</summary>
    /// <param name="checkInId">The check-in to correct.</param>
    /// <param name="amount">The corrected amount, or null to keep it.</param>
    /// <param name="date">The corrected day, or blank to keep it.</param>
    /// <param name="note">The corrected note, null to keep it, or blank to clear it.</param>
    /// <param name="remove">True to withdraw the check-in.</param>
    /// <returns>The new history entry.</returns>
    /// <exception cref="ToolException">The check-in is not editable by the caller, was already corrected, nothing changes, or a value is invalid.</exception>
    public async Task<CheckInView> CorrectAsync(
        Guid checkInId,
        decimal? amount,
        string? date,
        string? note,
        bool remove
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var original = await core.GoalCheckIns.SingleOrDefaultAsync(c => c.Id == checkInId);
        var (caller, goal) = await GoalAsync(
            core,
            original?.GoalId ?? Guid.Empty,
            "correct_goal_check_in",
            edit: true
        );
        if (original is null || original.IsRemoval)
            throw new ToolException(
                "That id is not a check-in that can be corrected. Call list_goal_check_ins for current ids."
            );
        if (original.IsSuperseded)
            throw new ToolException(
                "That check-in was already corrected. Call list_goal_check_ins and correct the current entry instead."
            );
        if (amount is { } changed)
            CheckAmount(changed, "amount");
        var day = string.IsNullOrWhiteSpace(date) ? original.Date : CheckInDate(goal, date);
        var newAmount = amount ?? original.Amount;
        var text = note is null ? original.Note : Note(note);
        if (
            !remove
            && day == original.Date
            && newAmount == original.Amount
            && text == original.Note
        )
            throw new ToolException(
                "Nothing would change. Give a different amount, date or note, or set remove to withdraw the check-in."
            );
        var entry = Entry(goal, caller.Login, day, newAmount, text);
        entry.SupersedesId = original.Id;
        entry.IsRemoval = remove;
        original.IsSuperseded = true;
        core.GoalCheckIns.Add(entry);
        await core.SaveChangesAsync();
        return View(entry, notes: true);
    }

    /// <summary>Lists a goal's check-ins, newest day first.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="from">The earliest day as yyyy-MM-dd, or blank.</param>
    /// <param name="to">The latest day as yyyy-MM-dd, or blank.</param>
    /// <param name="includeHistory">Whether to include corrected and withdrawn entries.</param>
    /// <returns>At most <see cref="MaxListed">MaxListed</see> entries.</returns>
    /// <exception cref="ToolException">The goal is not available to the caller, or a date is invalid.</exception>
    public async Task<IReadOnlyList<CheckInView>> CheckInsAsync(
        Guid goalId,
        string? from,
        string? to,
        bool includeHistory
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, "list_goal_check_ins", edit: false);
        var first = Date(from, "from") ?? DateOnly.MinValue;
        var last = Date(to, "to") ?? DateOnly.MaxValue;
        var rows = await core
            .GoalCheckIns.AsNoTracking()
            .Where(c => c.GoalId == goal.Id && c.Date >= first && c.Date <= last)
            .Where(c => includeHistory || !c.IsSuperseded && !c.IsRemoval)
            .OrderByDescending(c => c.Date)
            .ThenByDescending(c => c.RecordedAt)
            .Take(MaxListed)
            .ToListAsync();
        var edit = await CanEditAsync(core, caller.Person, goal);
        await LogReadAsync(caller, goal, "list_goal_check_ins", rows.Count);
        return rows.Select(c => View(c, edit)).ToList();
    }

    /// <summary>Pauses, resumes, archives or restores a goal. Repeating a change does nothing.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="action">pause, resume, archive or restore.</param>
    /// <param name="from">For pause, the first paused day; blank means today.</param>
    /// <param name="until">For pause, the last paused day; blank leaves it open.</param>
    /// <returns>The goal and whether anything changed.</returns>
    /// <exception cref="ToolException">The goal is not editable by the caller, or the action or a date is invalid.</exception>
    public async Task<(GoalView Goal, bool Changed)> SetStateAsync(
        Guid goalId,
        string action,
        string? from,
        string? until
    )
    {
        var wanted = action?.Trim().ToLowerInvariant();
        if (wanted is not ("pause" or "resume" or "archive" or "restore"))
            throw new ToolException(
                $"'{action}' is not an action. Use pause, resume, archive or restore."
            );
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, "set_goal_state", edit: true);
        var today = Today(Zone(goal.TimeZone));
        var changed = false;
        if (wanted == "archive")
        {
            changed = goal.ArchivedOn is null;
            goal.ArchivedOn ??= today;
        }
        else if (wanted == "restore")
        {
            if (goal.ArchivedOn is { } archived)
            {
                if (
                    await core.Goals.AnyAsync(g =>
                        g.OwnerPersonId == goal.OwnerPersonId
                        && g.TitleKey == goal.TitleKey
                        && g.ArchivedOn == null
                    )
                )
                    throw new ToolException(
                        $"Another goal named '{goal.Title}' is active. Archive that one before restoring this one."
                    );
                // The archived days become a pause, so they are not counted as missed.
                if (archived < today)
                    AddPause(core, await core.GoalPauses.Where(p => p.GoalId == goal.Id).ToListAsync(), goal, archived, today.AddDays(-1));
                goal.ArchivedOn = null;
                changed = true;
            }
        }
        else
        {
            RequireNotArchived(goal);
            var pauses = await core.GoalPauses.Where(p => p.GoalId == goal.Id).ToListAsync();
            if (wanted == "pause")
            {
                var start = Date(from, "from") ?? today;
                var end = Date(until, "until");
                if (start < goal.StartsOn || start > today.AddYears(1) || end < start)
                    throw new ToolException(
                        $"The pause from {Iso(start)} is not valid. Start it on or after {Iso(goal.StartsOn)}, at most a year ahead, and end it on or after its start."
                    );
                var covered = pauses.Any(p =>
                    p.StartsOn <= start && (p.EndsOn is null || end is not null && p.EndsOn >= end)
                );
                if (!covered)
                {
                    AddPause(core, pauses, goal, start, end);
                    changed = true;
                }
            }
            else
            {
                // Resuming ends every pause that reaches today or later; a pause not yet started ends before it begins.
                foreach (var pause in pauses.Where(p => p.EndsOn is null || p.EndsOn >= today))
                {
                    pause.EndsOn = today.AddDays(-1);
                    changed = true;
                }
            }
        }
        if (changed)
            await core.SaveChangesAsync();
        return (await ViewAsync(core, caller.Person, goal), changed);
    }

    /// <summary>Lets one other household member read one goal, without its notes.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="person">Who may read it.</param>
    /// <returns>The goal and whether it was already shared with them.</returns>
    /// <exception cref="ToolException">The goal is not editable by the caller, or the person is unknown or is its owner.</exception>
    public async Task<(GoalView Goal, bool AlreadyShared)> ShareAsync(Guid goalId, string person)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, "share_goal", edit: true);
        var grantee = await PersonAsync(core, person);
        if (grantee == goal.OwnerPersonId)
            throw new ToolException("A person already sees their own goal. Name someone else.");
        var already = await core.GoalShares.AnyAsync(s =>
            s.GoalId == goal.Id && s.GranteePersonId == grantee && s.RevokedAt == null
        );
        if (!already)
        {
            core.GoalShares.Add(
                new GoalShare
                {
                    GoalId = goal.Id,
                    GranteePersonId = grantee,
                    CreatedAt = clock.GetUtcNow(),
                    CreatedBy = caller.Person,
                }
            );
            await core.SaveChangesAsync();
        }
        return (await ViewAsync(core, caller.Person, goal), already);
    }

    /// <summary>Ends a person's read access to a goal. Those who manage the goal may do it, and so may the reader.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="person">Whose access ends; <c>me</c> removes the caller's own.</param>
    /// <returns>Whether a share was revoked.</returns>
    /// <exception cref="ToolException">The goal is not available to the caller, or they may not end that share.</exception>
    public async Task<bool> RevokeShareAsync(Guid goalId, string person)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var (caller, goal) = await GoalAsync(core, goalId, "revoke_goal_share", edit: false);
        var grantee =
            person?.Trim().Equals("me", StringComparison.OrdinalIgnoreCase) == true
                ? caller.Person
                : await PersonAsync(core, person);
        if (grantee != caller.Person && !await CanEditAsync(core, caller.Person, goal))
        {
            await LogAsync(caller, goal.OwnerPersonId, "revoke_goal_share", "denied", 0);
            throw new ToolException(
                "Only the goal's owner or their guardian can remove someone else's access. You can remove your own with person 'me'."
            );
        }
        var share = await core.GoalShares.SingleOrDefaultAsync(s =>
            s.GoalId == goal.Id && s.GranteePersonId == grantee && s.RevokedAt == null
        );
        if (share is null)
            return false;
        share.RevokedAt = clock.GetUtcNow();
        share.RevokedBy = caller.Person;
        await core.SaveChangesAsync();
        return true;
    }

    private sealed record Linked(string Login, Guid Person, string Name);

    private static async Task<Linked> CallerAsync(CoreDbContext core)
    {
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return caller.PersonId is { } me
            ? new Linked(caller.Login, me, caller.Name!)
            : throw new ToolException(
                "This login is not linked to a household person, so it has no goals. Ask the administrator to link it."
            );
    }

    private static Task<bool> CanEditAsync(CoreDbContext core, Guid caller, Goal goal) =>
        HouseholdAccess.CanManageAsync(core, caller, goal.OwnerPersonId);

    private async Task<(Linked Caller, Goal Goal)> GoalAsync(
        CoreDbContext core,
        Guid goalId,
        string tool,
        bool edit
    )
    {
        var caller = await CallerAsync(core);
        var goal = await core.Goals.SingleOrDefaultAsync(g => g.Id == goalId);
        var allowed =
            goal is not null
            && (
                await CanEditAsync(core, caller.Person, goal)
                || !edit
                    && await core.GoalShares.AnyAsync(s =>
                        s.GoalId == goalId
                        && s.GranteePersonId == caller.Person
                        && s.RevokedAt == null
                    )
            );
        if (allowed)
            return (caller, goal!);
        await LogAsync(caller, goal?.OwnerPersonId, tool, "denied", 0);
        // One message for unknown and forbidden goals, so it does not reveal that another person's goal exists.
        throw new ToolException(
            edit
                ? "No goal with that id is available for you to change. Call list_goals for your goals; a goal shared with you is read only."
                : "No goal with that id is available to you. Call list_goals for the ids you can use."
        );
    }

    private async Task<Guid> OwnerAsync(CoreDbContext core, Linked caller, string? person)
    {
        var wanted = person?.Trim();
        if (string.IsNullOrEmpty(wanted) || wanted.Equals("me", StringComparison.OrdinalIgnoreCase))
            return caller.Person;
        var id = await PersonAsync(core, wanted);
        if (await HouseholdAccess.CanManageAsync(core, caller.Person, id))
            return id;
        await LogAsync(caller, id, "create_goal", "denied", 0);
        throw new ToolException(
            "You can create goals only for yourself or a child you are guardian of. Ask that person to create it."
        );
    }

    private static async Task<Guid> PersonAsync(CoreDbContext core, string? name)
    {
        var wanted = name?.Trim() ?? "";
        var people = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .ToListAsync();
        var match = people.FirstOrDefault(s =>
            s.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase)
        );
        return match?.Id
            ?? throw new ToolException(
                $"No household person is named '{wanted}'. Use the person's full name as list_health_people shows it."
            );
    }

    private Task LogReadAsync(Linked caller, Goal goal, string tool, int count) =>
        caller.Person == goal.OwnerPersonId
            ? Task.CompletedTask
            : LogAsync(caller, goal.OwnerPersonId, tool, "allowed", count);

    private async Task LogAsync(
        Linked caller,
        Guid? subject,
        string tool,
        string outcome,
        int count
    )
    {
        await using var log = await coreFactory.CreateDbContextAsync();
        await HouseholdAccess.WriteAccessLogAsync(
            log,
            new HouseholdCaller(caller.Login, caller.Person, caller.Name),
            subject,
            Domain,
            tool,
            outcome,
            count
        );
    }

    private async Task<GoalView> ViewAsync(CoreDbContext core, Guid caller, Goal goal)
    {
        var today = Today(Zone(goal.TimeZone));
        var edit = await CanEditAsync(core, caller, goal);
        var owner = await core
            .DataSubjects.Where(s => s.Id == goal.OwnerPersonId)
            .Select(s => s.DisplayName)
            .FirstAsync();
        var paused = await core.GoalPauses.AnyAsync(p =>
            p.GoalId == goal.Id && p.StartsOn <= today && (p.EndsOn == null || p.EndsOn >= today)
        );
        var shared = edit
            ? await core
                .GoalShares.Where(s => s.GoalId == goal.Id && s.RevokedAt == null)
                .Join(core.DataSubjects, s => s.GranteePersonId, p => p.Id, (_, p) => p.DisplayName)
                .ToListAsync()
            : [];
        return new GoalView(
            goal.Id,
            owner,
            goal.Title,
            goal.Target,
            goal.Unit,
            goal.Period,
            goal.Weekdays == Goal.EveryDay
                ? null
                : string.Join(',', DayNames.Where((_, day) => (goal.Weekdays & (1 << day)) != 0)),
            goal.TimeZone,
            goal.StartsOn,
            goal.EndsOn,
            goal.ArchivedOn,
            paused,
            edit,
            shared
        );
    }

    private DateOnly Today(TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);

    private static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) && zone.HasIanaId
            ? zone
            : throw new ToolException(
                $"'{id}' is not an IANA time zone this host knows. Use a name such as America/New_York or Europe/London."
            );

    private DateOnly CheckInDate(Goal goal, string? date)
    {
        var today = Today(Zone(goal.TimeZone));
        var day = Date(date, "date") ?? today;
        if (day > today || day < goal.StartsOn || day > (goal.EndsOn ?? today))
            throw new ToolException(
                $"A check-in on {Iso(day)} is outside this goal. Use a day from {Iso(goal.StartsOn)} to {Iso(goal.EndsOn < today ? goal.EndsOn.Value : today)} ({goal.TimeZone})."
            );
        return day;
    }

    private GoalCheckIn Entry(
        Goal goal,
        string login,
        DateOnly day,
        decimal amount,
        string? note
    ) =>
        new()
        {
            GoalId = goal.Id,
            Date = day,
            Amount = amount,
            Note = note,
            RecordedAt = clock.GetUtcNow(),
            RecordedBy = login,
        };

    // A goal's pauses may not overlap (the database refuses it), so a pause that meets earlier ones becomes one range with them.
    private static void AddPause(CoreDbContext core, IEnumerable<GoalPause> pauses, Goal goal, DateOnly from, DateOnly? until)
    {
        var overlapping = pauses
            .Where(p => p.EndsOn is null || p.EndsOn >= p.StartsOn)
            .Where(p => p.StartsOn <= (until ?? DateOnly.MaxValue) && (p.EndsOn ?? DateOnly.MaxValue) >= from)
            .ToList();
        foreach (var pause in overlapping)
        {
            from = pause.StartsOn < from ? pause.StartsOn : from;
            until = until is null || pause.EndsOn is null ? null : pause.EndsOn > until ? pause.EndsOn : until;
        }
        core.GoalPauses.RemoveRange(overlapping);
        core.GoalPauses.Add(Pause(goal, from, until));
    }

    private static GoalPause Pause(Goal goal, DateOnly from, DateOnly? until) =>
        new()
        {
            GoalId = goal.Id,
            StartsOn = from,
            EndsOn = until,
        };

    private static CheckInView View(GoalCheckIn c, bool notes) =>
        new(
            c.Id,
            c.Date,
            c.Amount,
            notes ? c.Note : null,
            c.RecordedAt,
            c.SupersedesId,
            c.IsSuperseded,
            c.IsRemoval,
            notes ? c.Evidence : null
        );

    private static void RequireNotArchived(Goal goal)
    {
        if (goal.ArchivedOn is not null)
            throw new ToolException(
                "That goal is archived. Restore it with set_goal_state before adding check-ins or pauses."
            );
    }

    private static string Text(string? value, string name, int max)
    {
        var text = value?.Trim() ?? "";
        return text.Length is > 0 && text.Length <= max
            ? text
            : throw new ToolException(
                $"The {name} must be 1 to {max} characters; {text.Length} were given. Shorten it or fill it in."
            );
    }

    private static string? Note(string? value)
    {
        var text = value?.Trim();
        if (text?.Length > MaxNote)
            throw new ToolException(
                $"The note has {text.Length} characters; the most is {MaxNote}. Shorten it."
            );
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static void CheckAmount(decimal value, string name)
    {
        if (value < 0 || value > MaxAmount || decimal.Round(value, 4) != value)
            throw new ToolException(
                $"The {name} {value} is not usable. Use a number from 0 to {MaxAmount:0} with at most 4 decimal places."
            );
    }

    private static void CheckLimit(int value, string name)
    {
        if (value is < 1 or > MaxListed)
            throw new ToolException($"{name} {value} is out of range. Use 1 to {MaxListed}.");
    }

    private static int Weekdays(string? days, string period)
    {
        if (string.IsNullOrWhiteSpace(days))
            return Goal.EveryDay;
        if (period != Goal.Daily)
            throw new ToolException(
                $"days applies only to a daily goal, not a {period} one. Leave days blank, or use period daily."
            );
        var mask = 0;
        foreach (var part in days.Split(',', StringSplitOptions.TrimEntries))
        {
            var index = Array.IndexOf(DayNames, part.ToLowerInvariant());
            if (index < 0)
                throw new ToolException(
                    $"'{part}' is not a weekday. List days as sun, mon, tue, wed, thu, fri or sat, separated by commas."
                );
            mask |= 1 << index;
        }
        return mask;
    }

    private static DateOnly? Date(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return DateOnly.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date
        )
            ? date
            : throw new ToolException(
                $"{name} '{value}' is not a date. Write it as yyyy-MM-dd, such as 2026-01-31."
            );
    }

    private static string Iso(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
