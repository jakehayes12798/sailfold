using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>Shows authorized care reminder activity and manages the member's personal activity state.</summary>
[McpServerToolType]
public sealed class ActivityTools(
    IDbContextFactory<CoreDbContext> factory,
    IHttpContextAccessor http
)
{
    internal const string ListTool = "list_activity_events";
    internal const string MarkReadTool = "mark_activity_event_read";
    internal const string GetPreferencesTool = "get_activity_notification_preferences";
    internal const string SetPreferencesTool = "set_activity_notification_preferences";
    internal const string SnoozeTool = "snooze_activity_event";
    private const int MaximumEvents = 100;
    private const int MaximumSnoozeHours = 720;
    private const int MaximumDailyLimit = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record NotificationPreferences(
        bool CareReminders,
        int? QuietStart,
        int? QuietEnd,
        string TimeZone,
        int? DailyLimit
    );

    private sealed record Snooze(Guid EventId, DateTimeOffset Until);

    private async Task<PersonAccount> ResolveAccount(
        CoreDbContext db,
        MemberSession session,
        CancellationToken ct
    )
    {
        var login = AuditContext.Current.Actor;
        return await db
            .PersonAccounts.AsNoTracking()
            .SingleOrDefaultAsync(
                a =>
                    a.Id == session.AccountId && a.PersonId == session.PersonId && a.Login == login,
                ct
            )
            ?? throw new UnauthorizedAccessException(
                "The login link for this session changed. Sign in again before viewing or changing activity."
            );
    }

    /// <summary>Lists recent changes to the caller's care reminders and their household's pet reminders.</summary>
    /// <param name="limit">Maximum events to return, from 1 to 100.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The versioned activity feed in descending last-change order.</returns>
    [
        McpServerTool(Name = ListTool, ReadOnly = true),
        Description(
            "List recent care reminder activity for your own Health Lens and your household's Pets Lens in the signed-in phone or web app."
        )
    ]
    public Task<string> List(
        [Description("Return 1 to 100 events. The default is 50.")] int limit = 50,
        CancellationToken ct = default
    ) => ToolErrors.RunAsync(ListTool, async () =>
        {
            var session = MemberSession.Require(http.HttpContext);
            if (limit is < 1 or > MaximumEvents)
                throw new ToolException(
                    "The activity limit must be between 1 and 100. Choose a value in that range and retry."
                );

            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await ResolveAccount(db, session, ct);
            var receipts = db.Database.SqlQuery<Guid>(
                $"""
                SELECT receipt.event_id AS "Value" FROM notifications.activity_read_receipt receipt
                JOIN core.care_reminder current ON current.id = receipt.event_id
                WHERE receipt.account_id={account.Id} AND receipt.person_id={account.PersonId}
                  AND receipt.revision=current.updated_at
                """
            );
            var visible =
                from reminder in CareReminderVisibility.VisibleTo(db, account)
                join subject in db.DataSubjects on reminder.SubjectId equals subject.Id
                orderby reminder.UpdatedAt descending, reminder.Id descending
                select new
                {
                    id = reminder.Id,
                    type = "care-reminder",
                    lens = reminder.Domain,
                    subjectId = subject.Id,
                    subject = subject.DisplayName,
                    itemKind = reminder.ItemKind,
                    title = reminder.ItemDisplay,
                    scheduledOn = reminder.DueOn,
                    updatedAt = reminder.UpdatedAt,
                    status = reminder.Status,
                    read = receipts.Contains(reminder.Id),
                    dueDateIsManual = reminder.DueDateIsManual,
                    eventKey = reminder.EventKey,
                };

            var rows = await visible.Take(limit).ToListAsync(ct);
            var snoozes = await db
                .Database.SqlQuery<Snooze>(
                    $"""
                    SELECT event_id AS "EventId",until AS "Until" FROM notifications.activity_snooze
                    WHERE account_id={account.Id} AND person_id={account.PersonId} AND until > now()
                    """
                )
                .ToDictionaryAsync(s => s.EventId, s => s.Until, ct);
            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = 1,
                    events = rows.Select(row => new
                    {
                        row.id,
                        row.type,
                        row.lens,
                        row.subjectId,
                        row.subject,
                        row.itemKind,
                        row.title,
                        row.scheduledOn,
                        row.updatedAt,
                        row.status,
                        row.read,
                        snoozedUntil = snoozes.TryGetValue(row.id, out var until)
                            ? until
                            : (DateTimeOffset?)null,
                        evidence = Evidence(
                            row.lens,
                            row.id,
                            row.scheduledOn,
                            row.dueDateIsManual,
                            row.updatedAt,
                            row.itemKind,
                            row.eventKey
                        ),
                    }),
                },
                Json
            );
        });

    /// <summary>
    /// Builds the source reference and deterministic rule explanation for one care reminder event.
    /// </summary>
    /// <param name="lens">The Lens that recorded the reminder.</param>
    /// <param name="reminderId">The source reminder identifier.</param>
    /// <param name="scheduledOn">The recorded due date, or null when none exists.</param>
    /// <param name="dueDateIsManual">Whether a person supplied the due date.</param>
    /// <param name="updatedAt">When the reminder last changed.</param>
    /// <param name="itemKind">The event's item kind, which tells alert rules from care reminders.</param>
    /// <param name="eventKey">The source identity, read only to name an alert's source record.</param>
    /// <returns>An evidence object that never carries source payload text or internal source keys.</returns>
    internal static object Evidence(
        string lens,
        Guid reminderId,
        DateOnly? scheduledOn,
        bool dueDateIsManual,
        DateTimeOffset updatedAt,
        string itemKind = "",
        string eventKey = ""
    )
    {
        var sources = new List<object>
        {
            new
            {
                lens,
                kind = "care-reminder",
                id = reminderId,
                recordedAt = updatedAt,
            },
        };
        if (AlertRules.Source(itemKind, eventKey) is { } source)
            sources.Add(
                new
                {
                    lens,
                    kind = source.Kind,
                    id = source.Id,
                    recordedAt = updatedAt,
                }
            );
        var (rule, explanation) = itemKind switch
        {
            AlertRules.StaleSync => (
                "alert.health-sync-stale",
                "Shown because a health connection you own needs a new sign-in or has not synced for 3 days."
            ),
            AlertRules.ShareExpiring => (
                "alert.health-share-expiring",
                "Shown because a share of your health data expires within 7 days."
            ),
            _ when scheduledOn is null => (
                "care-reminder.no-due-date",
                "Shown because the household opted in to this reminder; the source record has no due date, so none is implied."
            ),
            _ => (
                "care-reminder.due-date",
                dueDateIsManual
                    ? "Shown because the household opted in and a person entered this due date. No date was inferred."
                    : "Shown because the household opted in and the source record states this due date. No date was inferred."
            ),
        };
        return new
        {
            confidence = "deterministic",
            sources,
            rule = new { id = rule, explanation },
        };
    }

    /// <summary>Holds an event's notifications for the caller until a later time, or lifts that hold.</summary>
    /// <param name="eventId">The activity event ID.</param>
    /// <param name="hours">Hours to snooze, 1 to 720, or 0 to end the snooze now.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The event and when its snooze ends.</returns>
    [
        McpServerTool(Name = SnoozeTool),
        Description(
            "Snooze one activity event's notifications for your own account for 1 to 720 hours, or send 0 to end the snooze. The event is announced again when the snooze ends."
        )
    ]
    public Task<string> SnoozeEvent(
        Guid eventId,
        int hours,
        CancellationToken ct = default
    ) => ToolErrors.RunAsync(SnoozeTool, async () =>
        {
            var session = MemberSession.Require(http.HttpContext);
            if (hours is < 0 or > MaximumSnoozeHours)
                throw new ToolException(
                    $"'{hours}' is not a snooze length. Send 1 to {MaximumSnoozeHours} hours, or 0 to end the snooze."
                );
            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await ResolveAccount(db, session, ct);
            if (
                !await CareReminderVisibility
                    .VisibleTo(db, account)
                    .AnyAsync(e => e.Id == eventId, ct)
            )
                throw ChangedEvent();
            var until = DateTimeOffset.UtcNow.AddHours(hours);
            var stored = await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO notifications.activity_snooze (account_id,person_id,event_id,until)
                VALUES ({account.Id},{account.PersonId},{eventId},{until})
                ON CONFLICT (account_id,event_id) DO UPDATE SET until=EXCLUDED.until
                WHERE activity_snooze.person_id=EXCLUDED.person_id
                """,
                ct
            );
            if (stored == 0)
                throw ChangedEvent();
            return JsonSerializer.Serialize(
                new { id = eventId, snoozedUntil = hours == 0 ? (DateTimeOffset?)null : until },
                Json
            );
        });

    /// <summary>Records a personal read receipt for an authorized activity revision.</summary>
    /// <param name="eventId">The activity event ID.</param>
    /// <param name="revision">The exact updatedAt timestamp from the feed.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The acknowledged event and revision.</returns>
    [
        McpServerTool(Name = MarkReadTool),
        Description(
            "Mark an event as read for your own account. Use its exact id and updatedAt from the latest Activity feed."
        )
    ]
    public Task<string> MarkRead(
        Guid eventId,
        DateTimeOffset revision,
        CancellationToken ct = default
    ) => ToolErrors.RunAsync(MarkReadTool, async () =>
        {
            var session = MemberSession.Require(http.HttpContext);
            if (eventId == Guid.Empty || revision == default)
                throw new ToolException(
                    "The activity ID or revision is missing. Refresh Activity and use the event's current ID and updatedAt."
                );
            revision = revision.ToUniversalTime();

            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await ResolveAccount(db, session, ct);
            if (
                !await CareReminderVisibility
                    .VisibleTo(db, account)
                    .AnyAsync(e => e.Id == eventId && e.UpdatedAt == revision, ct)
            )
                throw ChangedEvent();

            var stored = await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO notifications.activity_read_receipt (account_id,person_id,event_id,revision)
                SELECT {account.Id},{account.PersonId},event.id,event.updated_at
                FROM core.care_reminder event WHERE event.id={eventId} AND event.updated_at={revision}
                ON CONFLICT (account_id,event_id) DO UPDATE SET revision=EXCLUDED.revision
                WHERE activity_read_receipt.person_id=EXCLUDED.person_id
                    AND EXISTS (
                        SELECT 1 FROM core.care_reminder current
                        WHERE current.id=EXCLUDED.event_id AND current.updated_at=EXCLUDED.revision
                    )
                """,
                ct
            );
            if (stored == 0)
                throw ChangedEvent();
            return JsonSerializer.Serialize(
                new
                {
                    id = eventId,
                    updatedAt = revision,
                    read = true,
                },
                Json
            );
        });

    private static ToolException ChangedEvent() =>
        new(
            "This activity event changed or is no longer visible to your account. Refresh Activity and try the current event."
        );

    /// <summary>Gets the caller's saved preferences for care reminder notifications.</summary>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The saved settings or the opt-out defaults.</returns>
    [
        McpServerTool(Name = GetPreferencesTool, ReadOnly = true),
        Description("Read your own care reminder notification choices and quiet hours.")
    ]
    public Task<string> GetPreferences(CancellationToken ct = default) =>
        ToolErrors.RunAsync(GetPreferencesTool, async () =>
        {
            var session = MemberSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await ResolveAccount(db, session, ct);
            var preferences = await db
                .Database.SqlQuery<NotificationPreferences>(
                    $"""
                    SELECT care_reminders AS "CareReminders",quiet_start AS "QuietStart",quiet_end AS "QuietEnd",time_zone AS "TimeZone",daily_limit AS "DailyLimit"
                    FROM notifications.activity_preference
                    WHERE account_id={account.Id} AND person_id={account.PersonId}
                    """
                )
                .SingleOrDefaultAsync(ct);
            return JsonSerializer.Serialize(preferences ?? new(false, null, null, "UTC", null), Json);
        });

    /// <summary>Saves the caller's notification preferences for a supported care reminder category.</summary>
    /// <param name="careReminders">Whether care reminder notifications are enabled.</param>
    /// <param name="quietStart">Local minute of day when do-not-disturb starts, or null.</param>
    /// <param name="quietEnd">Local minute of day when do-not-disturb ends, or null.</param>
    /// <param name="timeZone">The system time-zone identifier used for quiet periods.</param>
    /// <param name="dailyLimit">Most notifications in 24 hours, 1 to 100; 0 removes the limit and null keeps the saved one.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The saved notification settings.</returns>
    [
        McpServerTool(Name = SetPreferencesTool),
        Description(
            "Save your own care reminder notification choices; quiet hours are two distinct local minutes of day or both null. dailyLimit caps notifications per 24 hours (1 to 100, 0 for no limit, omit to keep the saved value)."
        )
    ]
    public Task<string> SetPreferences(
        bool careReminders,
        int? quietStart = null,
        int? quietEnd = null,
        string timeZone = "UTC",
        int? dailyLimit = null,
        CancellationToken ct = default
    ) => ToolErrors.RunAsync(SetPreferencesTool, async () =>
        {
            var session = MemberSession.Require(http.HttpContext);
            if (
                (quietStart is null) != (quietEnd is null)
                || quietStart is < 0 or > 1439
                || quietEnd is < 0 or > 1439
                || (quietStart.HasValue && quietStart == quietEnd)
            )
                throw new ToolException(
                    "Quiet hours require two distinct local times. Enter a start and end between 00:00 and 23:59, or clear both."
                );
            if (dailyLimit is < 0 or > MaximumDailyLimit)
                throw new ToolException(
                    $"'{dailyLimit}' is not a daily notification limit. Send 1 to {MaximumDailyLimit}, or 0 for no limit."
                );
            if (string.IsNullOrWhiteSpace(timeZone) || timeZone.Length > 100)
                throw new ToolException(
                    "A valid time-zone identifier is required. Select your current device time zone and retry."
                );
            try
            {
                _ = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw new ToolException(
                    "The Gateway does not recognize that time zone. Refresh your device time-zone setting and try again.",
                    ex
                );
            }

            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await ResolveAccount(db, session, ct);
            var stored = await db
                .Database.SqlQuery<NotificationPreferences>(
                    $"""
                    INSERT INTO notifications.activity_preference
                        (account_id,person_id,care_reminders,quiet_start,quiet_end,time_zone,daily_limit)
                    VALUES ({account.Id},{account.PersonId},{careReminders},{quietStart},{quietEnd},{timeZone},NULLIF({dailyLimit}::integer,0))
                    ON CONFLICT (account_id) DO UPDATE SET care_reminders=EXCLUDED.care_reminders,
                        quiet_start=EXCLUDED.quiet_start, quiet_end=EXCLUDED.quiet_end, time_zone=EXCLUDED.time_zone,
                        daily_limit=CASE WHEN {dailyLimit}::integer IS NULL
                            THEN activity_preference.daily_limit ELSE EXCLUDED.daily_limit END
                    WHERE activity_preference.person_id=EXCLUDED.person_id
                    RETURNING care_reminders AS "CareReminders",quiet_start AS "QuietStart",quiet_end AS "QuietEnd",time_zone AS "TimeZone",daily_limit AS "DailyLimit"
                    """
                )
                .ToListAsync(ct);
            if (stored.Count == 0)
                throw new UnauthorizedAccessException(
                    "The login link for this session changed during the update. Sign in again and save your notification choices."
                );
            return JsonSerializer.Serialize(stored[0], Json);
        });
}
