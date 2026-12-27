using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Gateway;

/// <summary>What one pass of the push dispatch worker covered.</summary>
/// <param name="Events">Events handed to the dispatcher.</param>
/// <param name="Sent">Messages the provider accepted.</param>
/// <param name="QuietHours">Deliveries held for a later pass because the recipient is in quiet hours.</param>
/// <param name="Failed">Devices the provider could not take, and events that could not be dispatched at all.</param>
internal sealed record PushSweepResult(int Events, int Sent, int QuietHours, int Failed);

/// <summary>
/// Periodically offers recently changed or newly unsnoozed care reminders to <see cref="PushDispatcher">PushDispatcher</see>.
/// Polling covers every writer of the reminder table, including the Lenses' own processes, and it delivers events held
/// by quiet hours on the first pass after they end. The delivery ledger keeps repeated passes from notifying twice.
/// Every database read goes through the context factory, whose connection interceptor sets the household id that
/// row-level security requires.
/// </summary>
internal sealed class PushDispatchWorker(
    IDbContextFactory<CoreDbContext> factory,
    PushDispatcher dispatcher,
    TimeProvider time,
    ILogger<PushDispatchWorker> logger
) : PeriodicWorker(time, logger, PushDispatchWorker.Interval)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long after its last change an event is still announced. It is longer than the longest possible quiet window,
    /// and it stops a newly enrolled phone from receiving the household's whole reminder history.
    /// </summary>
    internal static readonly TimeSpan Lookback = TimeSpan.FromHours(48);

    internal async Task<PushSweepResult> SweepAsync(CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();
        var since = now - Lookback;
        List<Guid> events;
        await using (var db = await factory.CreateDbContextAsync(cancellationToken))
        {
            // With nobody able to receive a push there is nothing to claim, so skip the per-event queries.
            var signedInAfter = (now - PushDispatcher.BrowserSignInLifetime).ToUniversalTime();
            var reachable = await db
                .Database.SqlQuery<bool>(
                    $"""
                    SELECT EXISTS (
                        SELECT 1 FROM core.push_registration r
                        LEFT JOIN core.mobile_session s ON s."Id" = r."SessionId"
                        JOIN core.activity_notification_preference p ON p."AccountId" = r."AccountId"
                        WHERE r."PermissionGranted" AND p."CareReminders"
                          AND (CASE WHEN r."Provider"={PushDispatcher.WebPush} THEN r."SignedInAt" > {signedInAfter}
                               ELSE s."Id" IS NOT NULL AND s."RevokedAt" IS NULL END)
                    ) AS "Value"
                    """
                )
                .SingleAsync(cancellationToken);
            if (!reachable)
                return new(0, 0, 0, 0);
            events = await db
                .CareReminders.AsNoTracking()
                .Where(r => r.Status == CareReminder.Active && r.UpdatedAt >= since)
                .OrderBy(r => r.UpdatedAt)
                .Select(r => r.Id)
                .ToListAsync(cancellationToken);
            // A snooze that just ended brings its event back, however long ago the event changed.
            var woken = await db
                .Database.SqlQuery<Guid>(
                    $"""
                    SELECT DISTINCT e."Id" AS "Value" FROM core.activity_snooze z
                    JOIN core.care_reminder e ON e."Id" = z."EventId"
                    WHERE e."Status" = {CareReminder.Active} AND z."Until" >= {since} AND z."Until" <= {now}
                    """
                )
                .ToListAsync(cancellationToken);
            events = [.. events.Union(woken)];
        }

        int sent = 0,
            quiet = 0,
            failed = 0;
        foreach (var eventId in events)
        {
            try
            {
                var result = await dispatcher.DispatchAsync(eventId, now, cancellationToken);
                sent += result.Sent;
                quiet += result.QuietHours;
                failed += result.Failed;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // One unreadable event must not block the others. Provider errors never reach here, so no token can.
                failed++;
                logger.LogError(
                    ex,
                    "Push dispatch of care reminder {EventId} failed. Check the database connection and the Gateway role's grants on core.push_delivery and core.push_registration; it is retried on the next pass.",
                    eventId
                );
            }
        }
        return new(events.Count, sent, quiet, failed);
    }

    /// <inheritdoc />
    protected override string FailureHelp =>
        "Nothing was dispatched. Check the database connection and that the core migrations, including ActivitySnooze, are applied.";

    /// <inheritdoc />
    protected override async Task RunPassAsync(CancellationToken cancellationToken)
    {
        var result = await SweepAsync(cancellationToken);
        if (result.Sent > 0 || result.Failed > 0)
            logger.LogInformation(
                "Push dispatch pass: {Events} events, {Sent} sent, {QuietHours} held for quiet hours, {Failed} failed.",
                result.Events,
                result.Sent,
                result.QuietHours,
                result.Failed
            );
    }
}
