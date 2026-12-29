using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>A notification ready for a push provider. It exists only after the recipient was authorized for the event.</summary>
/// <param name="Provider">The provider the device token belongs to, <c>fcm</c>, <c>apns</c> or <c>webpush</c>.</param>
/// <param name="Token">The device token issued by the provider; for Web Push, the subscription's endpoint URL.</param>
/// <param name="Title">The notification title.</param>
/// <param name="Body">The notification body, which may carry private labels.</param>
/// <param name="DeepLink">An in-app path to the authorized destination.</param>
/// <param name="CollapseKey">A key that lets the OS replace an earlier notification for the same event.</param>
/// <param name="P256dh">The browser subscription's public key, base64url; Web Push only.</param>
/// <param name="Auth">The browser subscription's authentication secret, base64url; Web Push only.</param>
/// <param name="PublicBody">Text with no private label that providers show instead of the generic reminder text.</param>
public sealed record PushMessage(
    string Provider,
    string Token,
    string Title,
    string Body,
    string DeepLink,
    string CollapseKey,
    string? P256dh = null,
    string? Auth = null,
    string? PublicBody = null
);

/// <summary>How a push provider answered one send.</summary>
public enum PushSendOutcome
{
    /// <summary>The provider accepted the message.</summary>
    Accepted,

    /// <summary>The provider says the token is unregistered or invalid and must not be used again.</summary>
    TokenInvalid,

    /// <summary>The provider could not take the message now; a later attempt may succeed.</summary>
    TransientFailure,
}

/// <summary>Sends one notification through a platform provider such as FCM.</summary>
public interface IPushProvider
{
    /// <summary>Tells whether this host can send to devices of a provider. Devices it cannot send to are not claimed.</summary>
    /// <param name="provider">The provider name of a registration.</param>
    /// <returns>True when <see cref="SendAsync">SendAsync</see> can take a message for it.</returns>
    bool Handles(string provider) => true;

    /// <summary>Sends a message.</summary>
    /// <param name="message">The authorized message.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The provider's answer.</returns>
    Task<PushSendOutcome> SendAsync(PushMessage message, CancellationToken cancellationToken);
}

/// <summary>What one dispatch of an event did, by recipient and device.</summary>
/// <param name="Sent">Messages the provider accepted.</param>
/// <param name="Duplicates">Devices already notified for this event revision.</param>
/// <param name="QuietHours">Recipients held back because they are in their quiet hours; dispatch again later.</param>
/// <param name="NotAuthorized">Recipients who may not see the event; no payload was created for them.</param>
/// <param name="OptedOut">Recipients with care reminder notifications off.</param>
/// <param name="NoDevice">Recipients with no enrolled device that has notification permission.</param>
/// <param name="Failed">Devices the provider could not take; they stay eligible for a retry.</param>
/// <param name="Stale">The event is no longer active, so nothing was sent.</param>
/// <param name="Snoozed">Recipients who snoozed the event; dispatch again after the snooze ends.</param>
/// <param name="Capped">Recipients at their daily limit; dispatch again later.</param>
public sealed record PushDispatchResult(
    int Sent,
    int Duplicates,
    int QuietHours,
    int NotAuthorized,
    int OptedOut,
    int NoDevice,
    int Failed,
    bool Stale,
    int Snoozed = 0,
    int Capped = 0
);

/// <summary>Delivers care reminder events to enrolled devices, authorizing each recipient before any payload exists.</summary>
/// <param name="factory">The core database.</param>
/// <param name="provider">Sends the messages.</param>
/// <param name="browserAllowed">Tells whether a login may still receive on its browsers; null allows every linked login.</param>
public sealed class PushDispatcher(
    IDbContextFactory<CoreDbContext> factory,
    IPushProvider provider,
    Func<string, bool>? browserAllowed = null
)
{
    /// <summary>The provider name of an Android (Firebase Cloud Messaging) registration.</summary>
    public const string Fcm = "fcm";

    /// <summary>The provider name of a browser (Web Push) registration.</summary>
    public const string WebPush = "webpush";

    /// <summary>How long a browser keeps receiving after its member last signed in there.</summary>
    public static readonly TimeSpan BrowserSignInLifetime = TimeSpan.FromDays(30);

    private sealed record Preference(
        bool CareReminders,
        int? QuietStart,
        int? QuietEnd,
        string TimeZone,
        int? DailyLimit
    );

    /// <summary>Tells whether a local time falls in a quiet window that may span midnight.</summary>
    /// <param name="start">The start minute of the local day, 0 to 1439, or null.</param>
    /// <param name="end">The end minute of the local day, 0 to 1439, or null.</param>
    /// <param name="timeZone">The time-zone identifier of the recipient.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>True when quiet hours are set and the recipient's local time is inside them.</returns>
    public static bool InQuietHours(int? start, int? end, string timeZone, DateTimeOffset now)
    {
        if (start is null || end is null)
            return false;
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // An unreadable zone must not cause a night-time notification, so treat it as quiet.
            return true;
        }
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var minute = local.Hour * 60 + local.Minute;
        return start < end ? minute >= start && minute < end : minute >= start || minute < end;
    }

    /// <summary>Notifies each authorized, opted-in household member's devices once per event revision.</summary>
    /// <param name="eventId">The care reminder event to announce.</param>
    /// <param name="now">The current instant, used for quiet hours.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Counts of what was sent or withheld and why.</returns>
    public async Task<PushDispatchResult> DispatchAsync(
        Guid eventId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    )
    {
        int sent = 0,
            duplicates = 0,
            quiet = 0,
            denied = 0,
            optedOut = 0,
            noDevice = 0,
            failed = 0,
            snoozed = 0,
            capped = 0;
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var current = await db
            .CareReminders.AsNoTracking()
            .Where(r => r.Id == eventId)
            .Select(r => new
            {
                r.Status,
                r.UpdatedAt,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (current is null || current.Status != CareReminder.Active)
            return new(0, 0, 0, 0, 0, 0, 0, true);

        var accounts = await db
            .PersonAccounts.AsNoTracking()
            .ToListAsync(cancellationToken);
        foreach (var account in accounts)
        {
            var preference = await db
                .Database.SqlQuery<Preference>(
                    $"""
                    SELECT care_reminders AS "CareReminders",quiet_start AS "QuietStart",quiet_end AS "QuietEnd",time_zone AS "TimeZone",daily_limit AS "DailyLimit"
                    FROM notifications.activity_preference
                    WHERE account_id={account.Id} AND person_id={account.PersonId}
                    """
                )
                .SingleOrDefaultAsync(cancellationToken);
            if (preference is not { CareReminders: true })
            {
                optedOut++;
                continue;
            }
            // Authorization comes before any label is read, so a denied recipient never causes payload text to exist.
            var label = await CareReminderVisibility
                .VisibleTo(db, account)
                .Where(r => r.Id == eventId && r.UpdatedAt == current.UpdatedAt)
                .Join(
                    db.DataSubjects,
                    r => r.SubjectId,
                    s => s.Id,
                    (r, s) =>
                        new
                        {
                            r.Domain,
                            r.ItemDisplay,
                            Subject = s.DisplayName,
                        }
                )
                .SingleOrDefaultAsync(cancellationToken);
            if (label is null)
            {
                denied++;
                continue;
            }
            var snoozedUntil = await db
                .Database.SqlQuery<DateTimeOffset>(
                    $"""
                    SELECT until AS "Value" FROM notifications.activity_snooze
                    WHERE account_id={account.Id} AND person_id={account.PersonId} AND event_id={eventId}
                    """
                )
                .ToListAsync(cancellationToken);
            // A delivery made before a snooze ended no longer counts, so the event is announced once more.
            var rearmed = snoozedUntil.Count == 0 ? DateTimeOffset.UnixEpoch : snoozedUntil[0];
            if (rearmed > now)
            {
                snoozed++;
                continue;
            }
            if (InQuietHours(preference.QuietStart, preference.QuietEnd, preference.TimeZone, now))
            {
                quiet++;
                continue;
            }
            if (preference.DailyLimit is { } limit)
            {
                var dayAgo = now.AddDays(-1);
                var others = await db
                    .Database.SqlQuery<int>(
                        $"""
                        SELECT count(DISTINCT (d.event_id, d.revision))::int AS "Value"
                        FROM notifications.push_delivery d
                        JOIN notifications.push_registration r ON r.id = d.registration_id
                        WHERE r.account_id={account.Id} AND d.person_id={account.PersonId} AND d.sent_at > {dayAgo}
                          AND NOT (d.event_id={eventId} AND d.revision={current.UpdatedAt})
                        """
                    )
                    .SingleAsync(cancellationToken);
                if (others >= limit)
                {
                    capped++;
                    continue;
                }
            }
            var devices = await PushDevices.ListAsync(
                db,
                account,
                provider,
                browserAllowed,
                now,
                cancellationToken
            );
            if (devices.Count == 0)
            {
                noDevice++;
                continue;
            }
            foreach (var device in devices)
            {
                var claimed = await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO notifications.push_delivery (registration_id,event_id,revision,person_id,sent_at)
                    VALUES ({device.Id},{eventId},{current.UpdatedAt},{account.PersonId},{now.ToUniversalTime()})
                    ON CONFLICT (registration_id,event_id,revision) DO UPDATE SET sent_at=EXCLUDED.sent_at
                    WHERE push_delivery.sent_at < {rearmed}
                    """,
                    cancellationToken
                );
                if (claimed == 0)
                {
                    duplicates++;
                    continue;
                }
                PushSendOutcome outcome;
                try
                {
                    outcome = await PushDevices.SendAsync(
                        provider,
                        new PushMessage(
                            device.Provider,
                            device.Token,
                            "Care reminder",
                            $"{label.Subject}: {label.ItemDisplay}",
                            $"/activity/{label.Domain}/{eventId}",
                            eventId.ToString("N"),
                            device.P256dh,
                            device.Auth
                        ),
                        cancellationToken
                    );
                }
                catch (OperationCanceledException)
                {
                    await ReleaseClaimAsync(db, device.Id, eventId, current.UpdatedAt);
                    throw;
                }
                if (outcome == PushSendOutcome.Accepted)
                {
                    sent++;
                    continue;
                }
                failed++;
                // Release the claim so a later dispatch retries; an invalid token is dropped with its ledger rows.
                await ReleaseClaimAsync(db, device.Id, eventId, current.UpdatedAt);
                if (outcome == PushSendOutcome.TokenInvalid)
                    await PushDevices.DropInvalidAsync(db, device, cancellationToken);
            }
        }
        return new(
            sent,
            duplicates,
            quiet,
            denied,
            optedOut,
            noDevice,
            failed,
            false,
            snoozed,
            capped
        );
    }

    // Not cancellable: a claim left behind would suppress this notification for good.
    private static Task ReleaseClaimAsync(
        CoreDbContext db,
        Guid registrationId,
        Guid eventId,
        DateTimeOffset revision
    ) =>
        db.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM notifications.push_delivery
            WHERE registration_id={registrationId} AND event_id={eventId} AND revision={revision}
            """,
            CancellationToken.None
        );
}
