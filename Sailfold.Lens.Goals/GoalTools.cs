using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Goals;

/// <summary>Tools for personal goals and habits.</summary>
/// <param name="goals">Goals and their access rules.</param>
[McpServerToolType]
public sealed class GoalTools(GoalService goals)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Creates a private goal.</summary>
    /// <param name="title">The name.</param>
    /// <param name="target">The amount per period.</param>
    /// <param name="unit">What it counts.</param>
    /// <param name="period">daily, weekly or monthly.</param>
    /// <param name="timeZone">IANA time zone.</param>
    /// <param name="days">Scheduled weekdays.</param>
    /// <param name="startsOn">First day.</param>
    /// <param name="endsOn">Last day.</param>
    /// <param name="person">Whose goal.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "create_goal", ReadOnly = false)]
    [Description(
        "Creates a private goal or habit with a measurable target per day, week (Monday to Sunday) or month. Ask for the person's time zone (IANA, such as America/New_York) rather than guessing. Only create a goal the person asked for; never infer one from their other records. days (daily only) is like 'mon,wed,fri'. startsOn and endsOn are yyyy-MM-dd. person is blank for the caller, or a child they are guardian of."
    )]
    public Task<string> CreateGoal(
        string title,
        decimal target,
        string unit,
        string period,
        string timeZone,
        string? days = null,
        string? startsOn = null,
        string? endsOn = null,
        string? person = null
    ) => ToolErrors.RunAsync("create_goal", async () =>
        {
            var (goal, existed) = await goals.CreateAsync(
                new NewGoal(title, target, unit, period, timeZone, days, startsOn, endsOn, person)
            );
            return JsonSerializer.Serialize(new { goal, alreadyExisted = existed }, Json);
        });

    /// <summary>Lists goals.</summary>
    /// <param name="includeArchived">Include archived goals.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "list_goals", ReadOnly = true)]
    [Description(
        "Lists your goals, your children's goals and goals others shared with you. canEdit is false for a shared goal."
    )]
    public Task<string> ListGoals(bool includeArchived = false) =>
        ToolErrors.RunAsync("list_goals", async () =>
            JsonSerializer.Serialize(await goals.ListAsync(includeArchived), Json)
        );

    /// <summary>Returns progress.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="periods">Latest periods to return.</param>
    /// <param name="asOf">A past day.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "get_goal_progress", ReadOnly = true)]
    [Description(
        "Progress of one goal: each recent period with its status and explanation, plus counts and streaks over its whole history. no_data means nothing was recorded, not that the person did not do it; say so, and do not use shaming language. paused, partial and unscheduled periods are not counted. asOf is an optional past day, yyyy-MM-dd."
    )]
    public Task<string> GetGoalProgress(Guid goalId, int periods = 14, string? asOf = null) =>
        ToolErrors.RunAsync("get_goal_progress", async () =>
            JsonSerializer.Serialize(await goals.ProgressAsync(goalId, periods, asOf), Json)
        );

    /// <summary>Records a check-in.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="date">The day.</param>
    /// <param name="note">A note.</param>
    /// <param name="addAnother">Record an identical second entry.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "record_goal_check_in", ReadOnly = false)]
    [Description(
        "Records what the person says they did, in the goal's unit; 0 records that nothing was done. date is yyyy-MM-dd and defaults to today in the goal's time zone. An identical entry is not added twice unless addAnother is true. Never record one from other data without the person saying so."
    )]
    public Task<string> RecordGoalCheckIn(
        Guid goalId,
        decimal amount,
        string? date = null,
        string? note = null,
        bool addAnother = false
    ) => ToolErrors.RunAsync("record_goal_check_in", async () =>
        {
            var (checkIn, existed) = await goals.CheckInAsync(
                goalId,
                amount,
                date,
                note,
                addAnother
            );
            return JsonSerializer.Serialize(new { checkIn, alreadyRecorded = existed }, Json);
        });

    /// <summary>Suggests check-ins from measured app use.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="app">The app's package name.</param>
    /// <param name="from">First day.</param>
    /// <param name="to">Last day.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "suggest_goal_check_ins", ReadOnly = true)]
    [Description(
        "Suggests check-ins for a goal measured in minutes or hours from the stored phone usage of one app. It records nothing and marks nothing complete. Use it only for an app the person says counts toward this goal; never pick one from their usage. app is the package name, as get_app_usage shows it. from and to are yyyy-MM-dd, at most 31 days, by default the 7 days up to yesterday. Days still in progress are left out, and time on two devices at once is counted twice. Show the suggestions and ask before accepting any."
    )]
    public Task<string> SuggestGoalCheckIns(
        Guid goalId,
        string app,
        string? from = null,
        string? to = null
    ) =>
        ToolErrors.RunAsync("suggest_goal_check_ins", async () =>
            JsonSerializer.Serialize(await goals.SuggestAsync(goalId, app, from, to), Json)
        );

    /// <summary>Records an accepted suggestion.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="app">The app's package name.</param>
    /// <param name="date">The suggested day.</param>
    /// <param name="addAnother">Add beside an existing check-in.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "accept_goal_suggestion", ReadOnly = false)]
    [Description(
        "Records one day from suggest_goal_check_ins as a check-in, keeping its source. Call it only after the person accepts that day. The amount is read again from the stored usage. A day that already has a check-in is refused unless addAnother is true."
    )]
    public Task<string> AcceptGoalSuggestion(
        Guid goalId,
        string app,
        string date,
        bool addAnother = false
    ) => ToolErrors.RunAsync("accept_goal_suggestion", async () =>
        {
            var (checkIn, existed) = await goals.AcceptSuggestionAsync(goalId, app, date, addAnother);
            return JsonSerializer.Serialize(new { checkIn, alreadyRecorded = existed }, Json);
        });

    /// <summary>Lists check-ins.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="from">Earliest day.</param>
    /// <param name="to">Latest day.</param>
    /// <param name="includeHistory">Include corrected entries.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "list_goal_check_ins", ReadOnly = true)]
    [Description(
        "Lists a goal's check-ins, newest first, at most 200. from and to are yyyy-MM-dd. includeHistory also returns corrected and withdrawn entries. Notes are shown only to the owner and guardians."
    )]
    public Task<string> ListGoalCheckIns(
        Guid goalId,
        string? from = null,
        string? to = null,
        bool includeHistory = false
    ) =>
        ToolErrors.RunAsync("list_goal_check_ins", async () =>
            JsonSerializer.Serialize(
                await goals.CheckInsAsync(goalId, from, to, includeHistory),
                Json
            )
        );

    /// <summary>Corrects a check-in.</summary>
    /// <param name="checkInId">The check-in.</param>
    /// <param name="amount">New amount.</param>
    /// <param name="date">New day.</param>
    /// <param name="note">New note.</param>
    /// <param name="remove">Withdraw it.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "correct_goal_check_in", ReadOnly = false)]
    [Description(
        "Corrects the amount, date or note of a check-in, or withdraws it with remove=true. The original stays in the history. checkInId comes from list_goal_check_ins."
    )]
    public Task<string> CorrectGoalCheckIn(
        Guid checkInId,
        decimal? amount = null,
        string? date = null,
        string? note = null,
        bool remove = false
    ) =>
        ToolErrors.RunAsync("correct_goal_check_in", async () =>
            JsonSerializer.Serialize(
                await goals.CorrectAsync(checkInId, amount, date, note, remove),
                Json
            )
        );

    /// <summary>Changes a goal's state.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="action">pause, resume, archive or restore.</param>
    /// <param name="from">First paused day.</param>
    /// <param name="until">Last paused day.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "set_goal_state", ReadOnly = false)]
    [Description(
        "pause, resume, archive or restore a goal. Paused and archived days are never counted as missed. For pause, from and until are optional yyyy-MM-dd days. A goal's target and schedule cannot be edited: archive it and create a new one."
    )]
    public Task<string> SetGoalState(
        Guid goalId,
        string action,
        string? from = null,
        string? until = null
    ) => ToolErrors.RunAsync("set_goal_state", async () =>
        {
            var (goal, changed) = await goals.SetStateAsync(goalId, action, from, until);
            return JsonSerializer.Serialize(new { goal, changed }, Json);
        });

    /// <summary>Shares a goal.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="person">Who may read it.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "share_goal", ReadOnly = false)]
    [Description(
        "Lets one household person read one goal: its definition, progress and check-in amounts, never its notes. Confirm the goal and the person first."
    )]
    public Task<string> ShareGoal(Guid goalId, string person) =>
        ToolErrors.RunAsync("share_goal", async () =>
        {
            var (goal, already) = await goals.ShareAsync(goalId, person);
            return JsonSerializer.Serialize(new { goal, alreadyShared = already }, Json);
        });

    /// <summary>Ends a share.</summary>
    /// <param name="goalId">The goal.</param>
    /// <param name="person">Whose access ends.</param>
    /// <returns>JSON.</returns>
    [McpServerTool(Name = "revoke_goal_share", ReadOnly = false, Destructive = true)]
    [Description(
        "Ends a person's access to one shared goal. A reader can remove their own access with person 'me'."
    )]
    public Task<string> RevokeGoalShare(Guid goalId, string person) =>
        ToolErrors.RunAsync("revoke_goal_share", async () =>
            JsonSerializer.Serialize(
                new { revoked = await goals.RevokeShareAsync(goalId, person) },
                Json
            )
        );
}
