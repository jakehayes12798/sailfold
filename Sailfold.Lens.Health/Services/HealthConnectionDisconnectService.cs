using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Lens.Health.Services;

/// <summary>What disconnecting one health system connection would do, before anything is changed. Holds no token or secret.</summary>
/// <param name="ConnectionId">The connection.</param>
/// <param name="SubjectId">The person whose record the connection refreshes.</param>
/// <param name="Person">The person's display name.</param>
/// <param name="ProviderId">The provider.</param>
/// <param name="Provider">The provider's display name.</param>
/// <param name="Status">The connection's current status.</param>
/// <param name="ConnectedAt">When the connection was made.</param>
/// <param name="LastSyncedAt">When it last synced, if ever.</param>
/// <param name="Code">Binds a confirmation to the previewed connection.</param>
public sealed record HealthDisconnectPreview(
    Guid ConnectionId,
    Guid SubjectId,
    string Person,
    Guid ProviderId,
    string Provider,
    string Status,
    DateTimeOffset ConnectedAt,
    DateTimeOffset? LastSyncedAt,
    string Code
);

/// <summary>The outcome of a confirmed disconnection.</summary>
/// <param name="Complete">True when the connection and its saved sign-in are gone; false when the sign-in could not be destroyed yet.</param>
/// <param name="Message">A plain statement of the state the connection is in and what to do next.</param>
public sealed record HealthDisconnectResult(bool Complete, string Message);

/// <summary>
/// A disconnection was refused because a portal sync is running and using the saved sign-in. Nothing was changed, and the same
/// request works once the sync ends.
/// </summary>
/// <param name="message">What failed, why and what to do next.</param>
public sealed class HealthSyncRunningException(string message) : ToolException(message);

/// <summary>
/// Removes one health system connection and its saved sign-in, keeping everything imported through it. Only the person or their
/// active guardian may do it, never a share. The connection stops syncing before the sign-in is destroyed, so a failure leaves a
/// connection that is not used and that a repeat call finishes removing.
/// </summary>
/// <param name="healthFactory">The Health Lens database.</param>
/// <param name="coreFactory">The core database.</param>
/// <param name="access">Health authorization and the access log.</param>
/// <param name="tokens">Where saved portal sign-ins live.</param>
/// <param name="gate">Keeps a portal sync from running while the connection is removed.</param>
/// <param name="signIns">Sign-ins waiting for the portal; null in a process that cannot start one.</param>
public sealed class HealthConnectionDisconnectService(
    IDbContextFactory<HealthDbContext> healthFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    AccessService access,
    IRefreshTokenStore tokens,
    HealthSyncGate gate,
    HealthSignInStore? signIns = null
)
{
    /// <summary>The tool name, also used in the access log.</summary>
    public const string ToolName = "disconnect_health_connection";

    /// <summary>What disconnecting does and keeps, in plain words.</summary>
    public const string Effect =
        "Disconnect this one health system connection: its saved sign-in is destroyed, pending sign-in links for it stop working and it is no longer synced or alerted on. "
        + "Kept: everything already imported through it (records and documents), reminders, the provider and the history. Only delete_health_data removes imported records, together with all of that person's other health data. "
        + "Sailfold does not tell the health system, so also revoke Sailfold's access in the patient portal. The same system can be connected again later.";

    private const string Unchanged = "Nothing was changed.";

    /// <summary>Describes disconnecting one person's connection to one provider, changing nothing.</summary>
    /// <param name="subjectId">The person.</param>
    /// <param name="provider">The provider's exact name or id.</param>
    /// <returns>The preview, or null when the person has no connection to that provider.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not that person or their active guardian.</exception>
    /// <exception cref="ToolException">The provider is unknown.</exception>
    public async Task<HealthDisconnectPreview?> PreviewAsync(Guid subjectId, string provider)
    {
        var person = await AuthorizeAsync(subjectId);
        await using var db = await healthFactory.CreateDbContextAsync();
        var wanted = await ProviderLookup.RequireAsync(db, provider);
        var connection = await FindAsync(db, subjectId, wanted.Id);
        return connection is null ? null : Describe(connection, person, wanted.Name);
    }

    /// <summary>Describes disconnecting the connection with this id, changing nothing.</summary>
    /// <param name="connectionId">The connectionId from list_health_providers.</param>
    /// <returns>The preview.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not that person or their active guardian.</exception>
    /// <exception cref="ToolException">There is no connection with that id.</exception>
    public async Task<HealthDisconnectPreview> PreviewByIdAsync(Guid connectionId)
    {
        await using var db = await healthFactory.CreateDbContextAsync();
        var connection =
            await db.HealthConnections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == connectionId)
            ?? throw new ToolException(
                $"{Unchanged} There is no health system connection with that id; it may already be disconnected. Call list_health_providers to see the current connections and their connectionId."
            );
        var person = await AuthorizeAsync(connection.SubjectId);
        var name = await db
            .Providers.AsNoTracking()
            .Where(p => p.Id == connection.ProviderId)
            .Select(p => p.Name)
            .SingleAsync();
        return Describe(connection, person, name);
    }

    /// <summary>Disconnects the previewed connection, or finishes an earlier attempt. Safe to call again.</summary>
    /// <param name="subjectId">The person.</param>
    /// <param name="provider">The provider's exact name or id.</param>
    /// <param name="code">The code from the preview.</param>
    /// <returns>Which state the connection is now in.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not that person or their active guardian.</exception>
    /// <exception cref="HealthSyncRunningException">A portal sync is running.</exception>
    /// <exception cref="ToolException">The code is missing or stale, the provider is unknown or the database failed.</exception>
    public async Task<HealthDisconnectResult> DisconnectAsync(Guid subjectId, string provider, string? code)
    {
        var person = await AuthorizeAsync(subjectId);
        using var syncing = await gate.TryEnterAsync(TimeSpan.FromSeconds(5))
            ?? throw new HealthSyncRunningException(
                $"{Unchanged} A health portal sync is running and uses the saved sign-in. Wait a minute and retry."
            );
        await using var db = await healthFactory.CreateDbContextAsync();
        var wanted = await ProviderLookup.RequireAsync(db, provider);
        var connection = await FindAsync(db, subjectId, wanted.Id);
        if (connection is null)
            return new HealthDisconnectResult(
                true,
                $"{person} has no connection to {wanted.Name}, so there is nothing to disconnect. Imported records are unaffected."
            );
        if (!PreviewCode.Matches(code, Describe(connection, person, wanted.Name).Code))
            throw new ToolException(
                $"{Unchanged} The confirmation code is missing or no longer matches this connection. Preview again (call without confirm), show it to the person and confirm with the new previewCode."
            );

        // Stop syncing first: if anything after this fails, the connection stays unused until a repeat finishes.
        connection.Status = HealthConnection.Disconnecting;
        connection.LastError = null;
        await db.SaveChangesAsync();
        signIns?.Cancel(subjectId, wanted.Id);
        try
        {
            await tokens.DestroyAsync(connection.RefreshTokenSecretId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Disconnecting health connection {Connection} could not destroy its saved sign-in", connection.Id);
            return new HealthDisconnectResult(
                false,
                $"The disconnection is NOT complete: the saved sign-in could not be deleted from Secrets Manager ({ex.GetType().Name}). The connection has stopped syncing. Check that the server's Secrets Manager access token is set and may delete secrets (the server log has the detail), then call {ToolName} again with confirm=true and the same previewCode."
            );
        }
        try
        {
            db.HealthConnections.Remove(connection);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Disconnecting health connection {Connection} could not remove its row", connection.Id);
            throw new ToolException(
                $"The saved sign-in is destroyed and the connection no longer syncs, but removing the connection failed ({ex.GetType().Name}). Call {ToolName} again with confirm=true and the same previewCode to finish; the server log has the detail.",
                ex
            );
        }
        Log.Information("Disconnected health connection {Connection}", connection.Id);
        return new HealthDisconnectResult(
            true,
            $"{person}'s connection to {wanted.Name} is disconnected and its saved sign-in destroyed. Imported records are kept. Also revoke Sailfold's access in the patient portal."
        );
    }

    private static Task<HealthConnection?> FindAsync(HealthDbContext db, Guid subjectId, Guid providerId) =>
        db.HealthConnections.SingleOrDefaultAsync(c => c.SubjectId == subjectId && c.ProviderId == providerId);

    // The status is left out so that the code still matches when a repeat finishes a failed attempt.
    private static HealthDisconnectPreview Describe(HealthConnection c, string person, string provider) =>
        new(
            c.Id,
            c.SubjectId,
            person,
            c.ProviderId,
            provider,
            c.Status,
            c.ConnectedAt,
            c.LastSyncedAt,
            PreviewCode.Of($"{ToolName}|{c.Id:N}|{c.SubjectId:N}|{c.ProviderId:N}|{c.PatientFhirId}")
        );

    /// <summary>Checks that the caller is the person or their active guardian, and logs the attempt either way.</summary>
    private async Task<string> AuthorizeAsync(Guid subjectId)
    {
        var caller = await access.GetCallerAsync();
        await using var core = await coreFactory.CreateDbContextAsync();
        var person = await core
            .DataSubjects.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == subjectId && s.Kind == DataSubjectKind.Person);
        if (
            person is null
            || caller.PersonId is not { } me
            || !await HouseholdAccess.CanManageAsync(core, me, subjectId)
        )
        {
            await access.LogAsync(caller, person?.Id, ToolName, "denied", 0);
            throw new UnauthorizedAccessException(
                $"Only a person, or their active guardian, can disconnect that person's health system connection. A share does not allow it. {Unchanged}"
            );
        }
        await access.LogAsync(caller, subjectId, ToolName, "allowed", 0);
        return person.DisplayName;
    }
}
