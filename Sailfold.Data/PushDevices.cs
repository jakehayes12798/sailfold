using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>A device an account can be notified on.</summary>
/// <param name="Id">The registration.</param>
/// <param name="Provider">The provider name.</param>
/// <param name="Token">The provider token or Web Push endpoint.</param>
/// <param name="P256dh">The browser's public key; Web Push only.</param>
/// <param name="Auth">The browser's authentication secret; Web Push only.</param>
internal sealed record PushDevice(
    Guid Id,
    string Provider,
    string Token,
    string? P256dh,
    string? Auth
);

/// <summary>Device selection and sending shared by care reminder pushes and host alerts.</summary>
internal static class PushDevices
{
    /// <summary>Lists the account's devices that may receive now and that this host can send to.</summary>
    /// <param name="db">The core database.</param>
    /// <param name="account">The recipient.</param>
    /// <param name="provider">The senders set up on this host.</param>
    /// <param name="browserAllowed">Tells whether a login may still receive on its browsers; null allows every login.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The devices.</returns>
    internal static async Task<List<PushDevice>> ListAsync(
        CoreDbContext db,
        PersonAccount account,
        IPushProvider provider,
        Func<string, bool>? browserAllowed,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        // A phone needs a live session. A browser outlives its web session, but not sign-out or 30 days without a sign-in.
        var signedInAfter = (now - PushDispatcher.BrowserSignInLifetime).ToUniversalTime();
        var registered = await db
            .Database.SqlQuery<PushDevice>(
                $"""
                SELECT r.id AS "Id",r.provider AS "Provider",r.token AS "Token",r.p256dh AS "P256dh",r.auth AS "Auth" FROM notifications.push_registration r
                LEFT JOIN mobile.session s ON s.id = r.session_id
                WHERE r.account_id={account.Id} AND r.person_id={account.PersonId} AND r.permission_granted
                  AND (CASE WHEN r.provider={PushDispatcher.WebPush} THEN r.signed_in_at > {signedInAfter}
                       ELSE s.id IS NOT NULL AND s.revoked_at IS NULL END)
                """
            )
            .ToListAsync(ct);
        return
        [
            .. registered.Where(d =>
                provider.Handles(d.Provider)
                && (
                    d.Provider != PushDispatcher.WebPush
                    || browserAllowed?.Invoke(account.Login) != false
                )
            ),
        ];
    }

    /// <summary>Sends a message; a provider failure or timeout is reported as transient.</summary>
    /// <param name="provider">The sender.</param>
    /// <param name="message">The authorized message.</param>
    /// <param name="ct">A cancellation token; only the caller's own cancellation is thrown.</param>
    /// <returns>The provider's answer.</returns>
    internal static async Task<PushSendOutcome> SendAsync(
        IPushProvider provider,
        PushMessage message,
        CancellationToken ct
    )
    {
        try
        {
            return await provider.SendAsync(message, ct);
        }
        // A provider timeout is also an OperationCanceledException; only the caller's own cancellation propagates.
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The provider's failure text can echo the token, so it is not logged or rethrown here.
            return PushSendOutcome.TransientFailure;
        }
    }

    /// <summary>Retires a token the provider refused.</summary>
    /// <param name="db">The core database.</param>
    /// <param name="device">The device.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A task.</returns>
    internal static Task DropInvalidAsync(
        CoreDbContext db,
        PushDevice device,
        CancellationToken ct
    ) =>
        // A browser's dead subscription is never revived, so it is removed; a phone keeps its row to show recovery.
        device.Provider == PushDispatcher.WebPush
            ? db.Database.ExecuteSqlAsync(
                $"""DELETE FROM notifications.push_registration WHERE id={device.Id}""",
                ct
            )
            : db.Database.ExecuteSqlAsync(
                $"""
                UPDATE notifications.push_registration SET permission_granted=false,token=NULL,updated_at=now()
                WHERE id={device.Id}
                """,
                ct
            );
}
