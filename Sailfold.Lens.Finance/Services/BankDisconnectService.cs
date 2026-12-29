using Sailfold.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Lens.Finance.Services;

/// <summary>The reviewable facts about a bank connection that is about to be disconnected.</summary>
/// <param name="PlaidItemRowId">The stored connection's row id; the proposal binds to it.</param>
/// <param name="Institution">The bank's display name.</param>
/// <param name="Person">The display name of the person whose bank it is.</param>
/// <param name="Accounts">How many accounts stay on file as history.</param>
/// <param name="Code">The confirmation code for the connection as it was previewed.</param>
public sealed record BankDisconnectPreview(
    Guid PlaidItemRowId,
    string Institution,
    string Person,
    int Accounts,
    string Code
)
{
    /// <summary>The exact effect of disconnecting, to show the person before they approve.</summary>
    public string Effect =>
        $"Disconnect {Person}'s {Institution} connection: revoke its access at the provider and delete the saved access credential. Syncing stops and this connection cannot be reconnected (link the bank again to restore it). The {Accounts} saved account(s) and their transactions stay as history.";
}

/// <summary>What a disconnect attempt did.</summary>
public enum BankDisconnectOutcome
{
    /// <summary>Provider access was revoked and the stored credential was deleted.</summary>
    Disconnected,

    /// <summary>The connection was already disconnected and no credential remained; nothing changed.</summary>
    AlreadyDisconnected,

    /// <summary>Provider revocation is unconfirmed. The connection stays paused and retains the credential for a confirmed retry.</summary>
    DisconnectPending,

    /// <summary>Provider access is revoked but the stored credential could not be deleted yet. Repeating the disconnect retries the cleanup.</summary>
    CredentialCleanupPending,

    /// <summary>The connection no longer exists, so there is nothing to disconnect.</summary>
    NotFound,
}

/// <summary>The result of <see cref="BankDisconnectService.DisconnectAsync">DisconnectAsync</see>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Institution">The bank's display name, when the connection was found.</param>
public sealed record BankDisconnectResult(BankDisconnectOutcome Outcome, string? Institution);

/// <summary>
/// Disconnects a linked bank: revokes the provider's access, deletes the stored access token and keeps the accounts and
/// transactions already saved. Only the person who owns the connection, or their active guardian, may do this; a Finance share
/// grants read access only. Two callers use this after showing the exact effect: the server-owned prepare/confirm flow
/// (<c>ConfirmedActionTools</c>) for signed native sessions, and the preview-then-confirm
/// <c>disconnect_bank_connection</c> tool for other clients. Repeating the call is safe.
/// </summary>
/// <param name="financeFactory">Finance database factory.</param>
/// <param name="coreFactory">Core database factory, used for the guardianship check.</param>
/// <param name="access">Resolves the caller and writes the access log.</param>
/// <param name="source">The provider that revokes access.</param>
/// <param name="tokens">The vault that holds access tokens.</param>
/// <param name="link">Coordinates token use with sync and reconnect for the same connection.</param>
public sealed class BankDisconnectService(
    IDbContextFactory<FinanceDbContext> financeFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    AccessService access,
    IFinanceSource source,
    [FromKeyedServices(FinanceServiceCollectionExtensions.PlaidTokenStoreKey)] ISecretStore tokens,
    PlaidWebLink link
)
{
    /// <summary>Bounds the provider and vault calls, which run while the connection row is locked.</summary>
    private static readonly TimeSpan ExternalTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The name recorded in the access log and change log.</summary>
    public const string Tool = "disconnect_bank_connection";

    /// <summary>Finds the connection the caller wants to disconnect and checks the caller owns it.</summary>
    /// <param name="itemId">The <c>itemId</c> that <c>list_plaid_connections</c> returned.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The facts to show the person before they approve.</returns>
    /// <exception cref="ToolException">No such connection, or it is already disconnected.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is neither the person nor their active guardian.</exception>
    public async Task<BankDisconnectPreview> PreviewAsync(string itemId, CancellationToken ct)
    {
        var caller = await access.GetCallerAsync();
        await using var db = await financeFactory.CreateDbContextAsync(ct);
        var item = await db
            .PlaidItems.AsNoTracking()
            .FirstOrDefaultAsync(i => i.ItemId == itemId, ct);
        // An unknown id and another person's id answer alike, so the reply never confirms that someone else's bank exists.
        if (item is null || !await CanManageAsync(caller, item.SubjectId, ct))
        {
            await access.LogAsync(caller, item?.SubjectId, Tool, "denied", 0);
            throw new ToolException(
                "No bank connection of yours matches that itemId. Only the person, or their guardian, can disconnect it. Use list_plaid_connections to find the itemId."
            );
        }
        if (item.Status == PlaidItem.Disconnected && item.AccessTokenSecretId.Length == 0)
            throw new ToolException(
                $"The {item.InstitutionName} connection is already disconnected. Its saved history remains available."
            );
        var accounts = await AccountIdsAsync(db, item.Id, ct);
        var person = await db
            .DataSubjects.Where(s => s.Id == item.SubjectId)
            .Select(s => s.DisplayName)
            .FirstAsync(ct);
        return new BankDisconnectPreview(
            item.Id,
            item.InstitutionName,
            person,
            accounts.Count,
            Code(item, accounts)
        );
    }

    /// <summary>Revokes provider access, deletes the stored credential and keeps history.</summary>
    /// <param name="plaidItemRowId">The row id from <see cref="PreviewAsync">PreviewAsync</see>.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <param name="previewCode">
    /// When not null, the <see cref="BankDisconnectPreview.Code">Code</see> the caller was shown; nothing changes unless it still
    /// matches the connection. The prepare/confirm flow passes null because its proposal already binds the approval.
    /// </param>
    /// <returns>The outcome, including whether a confirmed retry is needed to verify removal or finish credential cleanup.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is neither the person nor their active guardian.</exception>
    /// <exception cref="ToolException">The preview code no longer matches the connection; nothing changed.</exception>
    public Task<BankDisconnectResult> DisconnectAsync(
        Guid plaidItemRowId,
        CancellationToken ct,
        string? previewCode = null
    ) =>
        link.WithItemLockAsync(
            plaidItemRowId,
            () => DisconnectLockedAsync(plaidItemRowId, previewCode, ct),
            ct
        );

    private static Task<List<Guid>> AccountIdsAsync(
        FinanceDbContext db,
        Guid itemId,
        CancellationToken ct
    ) =>
        db
            .Accounts.Where(a => a.PlaidItemId == itemId)
            .Select(a => a.Id)
            .OrderBy(id => id)
            .ToListAsync(ct);

    private static string Code(PlaidItem item, IEnumerable<Guid> accounts) =>
        PreviewCode.Of(
            $"{item.Id:N}|{item.Status}|{item.AccessTokenSecretId.Length > 0}|{string.Join('|', accounts.Select(id => id.ToString("N")))}"
        );

    private async Task<BankDisconnectResult> DisconnectLockedAsync(
        Guid itemId,
        string? previewCode,
        CancellationToken ct
    )
    {
        var caller = await access.GetCallerAsync();
        await using var db = await financeFactory.CreateDbContextAsync(ct);

        // Commit the hold before making any provider call. A crash or request cancellation must leave other token use paused.
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var item = await db.LockPlaidItemAsync(itemId, ct);
            if (item is null)
                return new BankDisconnectResult(BankDisconnectOutcome.NotFound, null);
            if (!await CanManageAsync(caller, item.SubjectId, ct))
            {
                await access.LogAsync(caller, item.SubjectId, Tool, "denied", 0);
                throw new UnauthorizedAccessException(
                    "Only the person, or their active guardian, can disconnect their bank. A Finance share is read-only."
                );
            }

            if (
                previewCode is not null
                && !PreviewCode.Matches(
                    previewCode,
                    Code(item, await AccountIdsAsync(db, item.Id, ct))
                )
            )
                throw new ToolException(
                    $"Nothing was disconnected: the previewCode does not match the {item.InstitutionName} connection, which changed since the preview or was never previewed. Call {Tool} without confirm, show the new effect and confirm with the new previewCode."
                );

            if (!PlaidItem.BlocksSyncAndReconnect(item.Status))
            {
                var before = item.Status;
                item.Status = PlaidItem.DisconnectPending;
                item.LastError =
                    "Bank sync and reconnect are paused until Plaid confirms removal. Prepare a new disconnect proposal if this attempt does not finish.";
                RecordChange(db, item, caller, "disconnect-hold", before, credentialDeleted: false);
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }

        db.ChangeTracker.Clear();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var item = await db.LockPlaidItemAsync(itemId, ct);
            if (item is null)
                return new BankDisconnectResult(BankDisconnectOutcome.NotFound, null);
            if (item.Status != PlaidItem.Disconnected)
            {
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limit.CancelAfter(ExternalTimeout);
                    var token = await tokens.ReadAsync(item.AccessTokenSecretId, limit.Token);
                    await source.RemoveItemAsync(token, limit.Token);
                }
                catch (FinanceSourceException ex)
                    when (ex.ErrorCode == FinanceSourceException.ItemNotFound)
                {
                    // Plaid confirms it has no accessible Item for this credential.
                }
                catch (Exception ex)
                    when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    var reason = ex is FinanceSourceException f ? f.ErrorCode : ex.GetType().Name;
                    // The operator log keeps the cause. Neither Plaid errors nor vault reads and deletes repeat the access token.
                    Log.Warning(
                        "Bank item {PlaidItemRowId} is paused while provider removal remains unconfirmed ({Reason}): {Cause}",
                        item.Id,
                        reason,
                        ex.Message
                    );
                    item.LastError = Truncate(
                        $"Plaid removal is unconfirmed ({reason}). Bank sync and reconnect stay paused. The Gateway log has the cause. Prepare a new disconnect proposal to retry."
                    );
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return new BankDisconnectResult(
                        BankDisconnectOutcome.DisconnectPending,
                        item.InstitutionName
                    );
                }

                var before = item.Status;
                item.Status = PlaidItem.Disconnected;
                item.LastError =
                    "Plaid access was revoked. The saved credential still needs removal. Prepare a new disconnect proposal if cleanup does not finish.";
                RecordChange(
                    db,
                    item,
                    caller,
                    "disconnect-revoke",
                    before,
                    credentialDeleted: false
                );
                await db.SaveChangesAsync(ct);
            }

            // Save the confirmed revocation before vault cleanup so any retry can skip the provider call.
            await transaction.CommitAsync(ct);
        }

        db.ChangeTracker.Clear();
        await using var cleanup = await db.Database.BeginTransactionAsync(ct);
        var revoked = await db.LockPlaidItemAsync(itemId, ct);
        if (revoked is null)
            return new BankDisconnectResult(BankDisconnectOutcome.NotFound, null);
        if (revoked.AccessTokenSecretId.Length == 0)
            return new BankDisconnectResult(
                BankDisconnectOutcome.AlreadyDisconnected,
                revoked.InstitutionName
            );

        var outcome = BankDisconnectOutcome.Disconnected;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(ExternalTimeout);
            await tokens.DeleteAsync(revoked.AccessTokenSecretId, limit.Token);
            revoked.AccessTokenSecretId = "";
            revoked.LastError = null;
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warning(
                "Bank item {PlaidItemRowId} is disconnected but its stored credential was not deleted ({Reason}): {Cause}",
                revoked.Id,
                ex.GetType().Name,
                ex.Message
            );
            revoked.LastError =
                "Access is revoked, but the saved credential could not be deleted. The Gateway log has the cause. Repeat the disconnect to retry the cleanup.";
            outcome = BankDisconnectOutcome.CredentialCleanupPending;
        }

        RecordChange(
            db,
            revoked,
            caller,
            "disconnect",
            PlaidItem.Disconnected,
            outcome == BankDisconnectOutcome.Disconnected
        );
        await db.SaveChangesAsync(ct);
        await cleanup.CommitAsync(ct);
        return new BankDisconnectResult(outcome, revoked.InstitutionName);
    }

    private static void RecordChange(
        FinanceDbContext db,
        PlaidItem item,
        Caller caller,
        string action,
        string before,
        bool credentialDeleted
    )
    {
        var audit = AuditContext.Current;
        db.ChangeLog.Add(
            new FinanceChangeLogEntry
            {
                Action = action,
                Kind = "plaid_item",
                RecordId = item.Id,
                SubjectId = item.SubjectId,
                Before = JsonSerializer.Serialize(new { status = before }),
                After = JsonSerializer.Serialize(new { status = item.Status, credentialDeleted }),
                Actor = caller.Login,
                Origin = audit.Origin,
                RequestId = audit.RequestId,
            }
        );
    }

    private async Task<bool> CanManageAsync(Caller caller, Guid subject, CancellationToken ct)
    {
        if (caller.PersonId is not { } me)
            return false;
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        return await AccessService.CanManageAsync(core, me, subject);
    }

    private static string Truncate(string value) => value.Length <= 1000 ? value : value[..1000];
}
