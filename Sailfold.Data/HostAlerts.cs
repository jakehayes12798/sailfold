using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>
/// Alerts about the home server, sent to administrators' devices: one when a problem starts and one when it ends. A caller
/// names each problem with a stable key and reports whether it is present; repeating the same report does nothing.
/// </summary>
/// <param name="factory">The core database.</param>
/// <param name="provider">Sends the notifications; null on a host with no push set up, which only records state.</param>
/// <param name="isAdministrator">Tells whether a login receives these alerts.</param>
public sealed class HostAlerts(
    IDbContextFactory<CoreDbContext> factory,
    IPushProvider? provider,
    Func<string, bool> isAdministrator
)
{
    private sealed record Alert(Guid Id, bool Active, string Body, DateTimeOffset ChangedAt, DateTimeOffset RaisedAt);

    private sealed record Quiet(int? QuietStart, int? QuietEnd, string TimeZone);

    /// <summary>Records that a problem is present or gone. Only a change of state is stored.</summary>
    /// <param name="key">A stable name of the problem, at most 100 characters, for example <c>backup</c>.</param>
    /// <param name="active">Whether the problem is present now.</param>
    /// <param name="problem">The notification text when it starts. It must hold no file name or private detail.</param>
    /// <param name="recovery">The notification text when it ends, under the same rule.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task SetAsync(
        string key,
        bool active,
        string problem,
        string recovery,
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    )
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var households = (await AdministratorsAsync(db, cancellationToken))
            .Select(a => a.HouseholdId)
            .Distinct();
        var at = now.ToUniversalTime();
        foreach (var household in households)
        {
            if (active)
                await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO core.host_alert ("Id","HouseholdId","Key","Active","Body","ChangedAt","RaisedAt")
                    VALUES ({Guid.NewGuid()},{household},{key},true,{problem},{at},{at})
                    ON CONFLICT ("HouseholdId","Key") DO UPDATE
                    SET "Active"=true,"Body"=EXCLUDED."Body","ChangedAt"=EXCLUDED."ChangedAt","RaisedAt"=EXCLUDED."RaisedAt"
                    WHERE NOT host_alert."Active"
                    """,
                    cancellationToken
                );
            else
                await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE core.host_alert SET "Active"=false,"Body"={recovery},"ChangedAt"={at}
                    WHERE "HouseholdId"={household} AND "Key"={key} AND "Active"
                    """,
                    cancellationToken
                );
        }
    }

    /// <summary>
    /// Sends what each administrator's devices have not had yet. A recovery goes only to a device that received the problem.
    /// Quiet hours hold a notification for a later call.
    /// </summary>
    /// <param name="now">The current instant.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Messages the provider accepted, and messages it could not take.</returns>
    public async Task<(int Sent, int Failed)> DeliverAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    )
    {
        if (provider is null)
            return (0, 0);
        int sent = 0,
            failed = 0;
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        foreach (var account in await AdministratorsAsync(db, cancellationToken))
        {
            var quiet = await db
                .Database.SqlQuery<Quiet>(
                    $"""
                    SELECT "QuietStart","QuietEnd","TimeZone" FROM core.activity_notification_preference
                    WHERE "AccountId"={account.Id} AND "PersonId"={account.PersonId} AND "HouseholdId"={account.HouseholdId}
                    """
                )
                .SingleOrDefaultAsync(cancellationToken);
            if (quiet is not null && PushDispatcher.InQuietHours(quiet.QuietStart, quiet.QuietEnd, quiet.TimeZone, now))
                continue;
            var devices = await PushDevices.ListAsync(db, account, provider, isAdministrator, now, cancellationToken);
            if (devices.Count == 0)
                continue;
            var alerts = await db
                .Database.SqlQuery<Alert>(
                    $"""
                    SELECT "Id","Active","Body","ChangedAt","RaisedAt" FROM core.host_alert
                    WHERE "HouseholdId"={account.HouseholdId} ORDER BY "ChangedAt"
                    """
                )
                .ToListAsync(cancellationToken);
            foreach (var alert in alerts)
            foreach (var device in devices)
            {
                // The claim keeps repeated passes from notifying twice.
                var claimed = await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO core.host_alert_delivery ("RegistrationId","AlertId","Revision","HouseholdId","PersonId","SentAt")
                    SELECT {device.Id},{alert.Id},{alert.ChangedAt},{account.HouseholdId},{account.PersonId},{now.ToUniversalTime()}
                    WHERE {alert.Active} OR EXISTS (
                        SELECT 1 FROM core.host_alert_delivery
                        WHERE "RegistrationId"={device.Id} AND "AlertId"={alert.Id} AND "Revision"={alert.RaisedAt})
                    ON CONFLICT DO NOTHING
                    """,
                    cancellationToken
                );
                if (claimed == 0)
                    continue;
                PushSendOutcome outcome;
                try
                {
                    outcome = await PushDevices.SendAsync(
                        provider,
                        new PushMessage(
                            device.Provider,
                            device.Token,
                            "Sailfold",
                            alert.Body,
                            "/activity",
                            alert.Id.ToString("N"),
                            device.P256dh,
                            device.Auth,
                            alert.Body
                        ),
                        cancellationToken
                    );
                }
                catch (OperationCanceledException)
                {
                    await ReleaseAsync(db, device.Id, alert);
                    throw;
                }
                if (outcome == PushSendOutcome.Accepted)
                {
                    sent++;
                    continue;
                }
                failed++;
                await ReleaseAsync(db, device.Id, alert);
                if (outcome == PushSendOutcome.TokenInvalid)
                    await PushDevices.DropInvalidAsync(db, device, cancellationToken);
            }
        }
        return (sent, failed);
    }

    // Not cancellable: a claim left behind would suppress this notification for good.
    private static Task ReleaseAsync(CoreDbContext db, Guid registrationId, Alert alert) =>
        db.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM core.host_alert_delivery
            WHERE "RegistrationId"={registrationId} AND "AlertId"={alert.Id} AND "Revision"={alert.ChangedAt}
            """,
            CancellationToken.None
        );

    private async Task<List<PersonAccount>> AdministratorsAsync(CoreDbContext db, CancellationToken ct) =>
        [.. (await db.PersonAccounts.AsNoTracking().ToListAsync(ct)).Where(a => isAdministrator(a.Login))];
}
