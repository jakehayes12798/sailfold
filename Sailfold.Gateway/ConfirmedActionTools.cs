using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using HealthAccess = Sailfold.Lens.Health.Services.AccessService;

namespace Sailfold.Gateway;

/// <summary>Prepares and confirms cataloged actions in the caller's signed phone or web app session.</summary>
/// <param name="factory">Core database factory.</param>
/// <param name="http">Accessor for the authenticated phone or web session.</param>
/// <param name="clock">Clock used to set and enforce approval deadlines.</param>
/// <param name="logger">Operator log for rejected requests.</param>
/// <param name="disconnect">Disconnects a bank at the provider; null where Finance is not configured.</param>
/// <param name="access">Health authorization used to describe and revoke shares; null where Health is not configured.</param>
/// <param name="creditReports">Finance service for credit-report deletion; null where Finance is not configured.</param>
/// <param name="healthData">Deletes a person's Health Lens data; null where Health is not configured.</param>
/// <param name="healthConnections">Disconnects a health system connection; null where Health is not configured.</param>
/// <param name="chatActions">The typed reversible action adapters for member chat.</param>
[McpServerToolType]
public sealed class ConfirmedActionTools(
    IDbContextFactory<CoreDbContext> factory,
    IHttpContextAccessor http,
    TimeProvider clock,
    ILogger<ConfirmedActionTools> logger,
    BankDisconnectService? disconnect = null,
    HealthAccess? access = null,
    CreditReportImportFlow? creditReports = null,
    HealthDataDeletionService? healthData = null,
    HealthConnectionDisconnectService? healthConnections = null,
    ChatActionProposals? chatActions = null
)
{
    internal const string ListTool = "list_sailfold_actions";
    internal const string PrepareTool = "prepare_sailfold_action";
    internal const string ConfirmTool = "confirm_sailfold_action";
    internal const string DenyTool = "deny_sailfold_action";
    internal const string HistoryTool = "list_sailfold_action_history";
    private const int MaxPending = 3;
    private const int HistoryLimit = 20;
    internal const string Pause = "pause_personal_reminder_monitor";

    /// <summary>The action name that disconnects a bank connection through prepare and confirm.</summary>
    internal const string DisconnectBankAction = "disconnect_bank_connection";
    private const string RevokeShare = "revoke_health_share";
    internal const string DeleteReport = "delete_credit_report";
    private const string DeleteHealth = HealthDataDeletionService.ToolName;
    private const string DisconnectHealth = HealthConnectionDisconnectService.ToolName;
    private const string DeleteHealthEffect =
        "Permanently delete all health data stored about one person. This cannot be undone.";
    private const string RevokeEffect =
        "Withdraw the named health share now. The recipient immediately loses the access it granted. Restoring access needs a new share.";
    private const string Effect =
        "Pause new foreground reminder checks on all devices signed into this account. Existing history and preferences stay saved.";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = ToolJson.Options;

    /// <summary>Lists the actions this signed-in client can prepare.</summary>
    /// <returns>The server-owned action scope and approval rules.</returns>
    [McpServerTool(Name = ListTool, ReadOnly = true)]
    [Description(
        "List supported actions and their approval rules. Listing does not execute anything."
    )]
    public Task<string> List() => ToolErrors.RunAsync(ListTool, () =>
        {
            _ = MemberSession.Require(http.HttpContext);
            return Task.FromResult(
                JsonSerializer.Serialize(
                    new[]
                    {
                        new
                        {
                            action = Pause,
                            domain = "health",
                            resource = "own personal reminder monitor",
                            scope = "current signed-in account",
                            permission = "write",
                            risk = "internal-reversible",
                            requiresExplicitApproval = true,
                            effect = Effect,
                        },
                        new
                        {
                            action = ChatActionProposals.GoalState,
                            domain = "goals",
                            resource = "a goal the signed-in member owns; pass goalId, state and optional pause dates in details",
                            scope = "own goals",
                            permission = "write",
                            risk = "internal-reversible",
                            requiresExplicitApproval = true,
                            effect = "Pause, resume, archive or restore the reviewed goal.",
                        },
                        new
                        {
                            action = ChatActionProposals.CommitmentStatus,
                            domain = "commitments",
                            resource = "a commitment the signed-in member owns; pass commitmentId and status in details",
                            scope = "own commitments",
                            permission = "write",
                            risk = "internal-reversible",
                            requiresExplicitApproval = true,
                            effect = "Change the reviewed commitment's status to open, done or cancelled.",
                        },
                        new
                        {
                            action = ChatActionProposals.WatchListAdd,
                            domain = "media",
                            resource = "the household watch list; pass title, kind and an optional release year in details",
                            scope = "shared household watch list",
                            permission = "write",
                            risk = "internal-reversible",
                            requiresExplicitApproval = true,
                            effect = "Add the reviewed title or fill in an unspecified release year on the existing entry.",
                        },
                        new
                        {
                            action = DisconnectBankAction,
                            domain = "finance",
                            resource = "one of the signed-in person's linked bank connections (pass its itemId from list_plaid_connections as target)",
                            scope = "the person's own bank, or a child's bank for an active guardian; a Finance share cannot disconnect",
                            permission = "write",
                            risk = "external-irreversible",
                            requiresExplicitApproval = true,
                            effect = "Revoke the bank connection at the provider and delete the saved access credential. Syncing stops and the connection cannot be reconnected; link the bank again to restore it. Accounts and transactions already saved stay as history.",
                        },
                        new
                        {
                            action = RevokeShare,
                            domain = "health",
                            resource = "one health share (pass its shareId from list_health_shares as target)",
                            scope = "a share the signed-in person owns, guards or receives",
                            permission = "write",
                            risk = "destructive-revocation",
                            requiresExplicitApproval = true,
                            effect = RevokeEffect,
                        },
                        new
                        {
                            action = DeleteHealth,
                            domain = "health",
                            resource = "all stored health data of one person (pass me, or a child's name, as target)",
                            scope = "the person's own data, or a child's for an active guardian",
                            permission = "write",
                            risk = "destructive-revocation",
                            requiresExplicitApproval = true,
                            effect = DeleteHealthEffect,
                        },
                        new
                        {
                            action = DisconnectHealth,
                            domain = "health",
                            resource = "one health system connection (pass its connectionId from list_health_providers as target)",
                            scope = "the person's own connection, or a child's for an active guardian; a Health share cannot disconnect",
                            permission = "write",
                            risk = "destructive-revocation",
                            requiresExplicitApproval = true,
                            effect = HealthConnectionDisconnectService.Effect,
                        },
                        new
                        {
                            action = DeleteReport,
                            domain = "finance",
                            resource = "one imported credit report (pass its reportId from list_credit_reports as target)",
                            scope = "the person's own report or a child's report for an active guardian",
                            permission = "write",
                            risk = "destructive-revocation",
                            requiresExplicitApproval = true,
                            effect = "Permanently delete the report, its extracted text and its liability observations. Other reports stay saved.",
                        },
                    },
                    Json
                )
            );
        });

    /// <summary>Persists a short-lived proposal without changing its target resource.</summary>
    /// <param name="action">An exact action name from the catalog.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <param name="target">For actions on one resource, its identifier from the associated listing tool.</param>
    /// <param name="details">Typed input for an owned goal, owned commitment or shared watch-list change.</param>
    /// <returns>The proposal, exact effect, expiry and confirmation fields.</returns>
    [McpServerTool(Name = PrepareTool)]
    [Description(
        "Prepare a supported action for review. Show its exact effect and wait for the member's explicit approval before confirming."
    )]
    public Task<string> Prepare(string action, CancellationToken ct, string? target = null, JsonElement? details = null) =>
        ToolErrors.RunAsync(PrepareTool, async () =>
        {
            var reviewed = ChatActionProposals.Handles(action);
            if (!reviewed && action is not (Pause or DisconnectBankAction or RevokeShare or DeleteReport or DeleteHealth or DisconnectHealth))
                throw Rejected(
                    "unknown-action",
                    "The requested action is unavailable. Use list_sailfold_actions to choose an action."
                );
            if (reviewed ? target is not null : details is not null)
                throw Rejected("unexpected-arguments",
                    "This action received the wrong proposal fields. Check list_sailfold_actions and prepare it with the fields shown there.");

            var caller = MemberSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var owner = await MonitorTools.LockOwnerAsync(db, caller, ct);
            var effect = Effect;
            var version = Guid.Empty;
            string? payload = null;
            string expectedState = "active";
            if (reviewed)
            {
                if (chatActions is null)
                    throw Rejected("chat-actions-unavailable",
                        "The Gateway cannot prepare this reversible action. Ask the operator to restore the action service.");
                (effect, payload) = await chatActions.PrepareAsync(db, caller.PersonId, action, details, ct);
                expectedState = "reviewed";
            }
            else if (action == Pause)
            {
                var current = await MonitorTools.CurrentAsync(db, caller, ct);
                if (current?.State != "active")
                    throw Rejected(
                        "monitor-inactive",
                        "The reminder monitor is not active. Open the authority center and check its current state."
                    );
                version = current.Version;
                expectedState = current.State;
            }
            else if (action == RevokeShare)
            {
                if (access is null)
                    throw Rejected(
                        "health-unavailable",
                        "Health share revocation is not available on this server. Ask the household owner to check that the Health lens is configured."
                    );
                if (!Guid.TryParse(target, out var shareId) || shareId == Guid.Empty)
                    throw Rejected(
                        "invalid-target",
                        "revoke_health_share needs target set to a shareId from list_health_shares."
                    );
                var share = await access.DescribeRevocableGrantAsync(
                    await access.GetCallerAsync(),
                    shareId
                );
                if (!share.Active)
                    throw Rejected(
                        "share-already-revoked",
                        "That health share is already revoked. Call list_health_shares to see current shares."
                    );
                // The share id is the proposal's resource reference: confirmation applies only to this share.
                version = share.Id;
                effect = $"{RevokeEffect} Records: {share.Records}. Shared with: {share.With}.";
            }
            else if (action == DeleteHealth)
            {
                if (healthData is null || access is null)
                    throw Rejected(
                        "health-unavailable",
                        "Deleting health data is not available on this server. Ask the household owner to check that the Health lens is configured."
                    );
                if (string.IsNullOrWhiteSpace(target))
                    throw Rejected(
                        "missing-target",
                        "delete_health_data needs target set to me, or to the name of your child."
                    );
                var (subject, _) = await access.ResolveAsync(target, DeleteHealth);
                var preview = await healthData.PreviewAsync(subject.Id);
                if (!preview.Counts.Any && preview.FilesAwaitingRemoval == 0)
                    throw Rejected(
                        "nothing-to-delete",
                        "No health data is stored for that person, so there is nothing to delete."
                    );
                version = subject.Id;
                expectedState = "stored";
                effect = HealthDeletionEffect(preview);
            }
            else if (action == DisconnectHealth)
            {
                if (healthConnections is null)
                    throw Rejected(
                        "health-unavailable",
                        "Disconnecting a health system is not available on this server. Ask the household owner to check that the Health lens is configured."
                    );
                if (!Guid.TryParse(target, out var connectionId) || connectionId == Guid.Empty)
                    throw Rejected(
                        "invalid-target",
                        "disconnect_health_connection needs target set to a connectionId from list_health_providers."
                    );
                var preview = await healthConnections.PreviewByIdAsync(connectionId);
                version = connectionId;
                expectedState = "connected";
                effect = HealthDisconnectionEffect(preview);
            }
            else if (action == DeleteReport)
            {
                if (creditReports is null)
                    throw Rejected(
                        "finance-unavailable",
                        "Credit-report deletion is unavailable. Ask the household owner to check the Finance lens configuration."
                    );
                if (!Guid.TryParse(target, out var reportId) || reportId == Guid.Empty)
                    throw Rejected(
                        "invalid-target",
                        "Credit-report deletion needs target set to a reportId from list_credit_reports."
                    );
                try
                {
                    effect = await creditReports.DescribeDeletionAsync(db, owner, reportId, ct);
                }
                catch (CreditReportImportException ex)
                {
                    throw Rejected("report-unavailable", ex.Message);
                }
                version = reportId;
                expectedState = "available";
            }
            else
            {
                if (disconnect is null)
                    throw Rejected(
                        "finance-unavailable",
                        "Bank disconnection is not available on this server. Ask the household owner to check that the Finance lens is configured."
                    );
                if (string.IsNullOrWhiteSpace(target))
                    throw Rejected(
                        "missing-target",
                        "Choose the bank connection to disconnect: pass its itemId from list_plaid_connections as target."
                    );
                var preview = await disconnect.PreviewAsync(target.Trim(), ct);
                version = preview.PlaidItemRowId;
                expectedState = "connected";
                effect = preview.Effect;
            }

            var now = DatabaseTime();
            var pending = await db.ConfirmedActionProposals.CountAsync(
                item =>
                    item.AccountId == caller.AccountId
                    && item.PersonId == caller.PersonId
                    && item.ReceiptId == null
                    && item.ExpiresAt > now,
                ct
            );
            if (pending >= MaxPending)
                throw Rejected(
                    "pending-limit",
                    $"This account already has {MaxPending} proposals awaiting a decision. Confirm or deny one with {ConfirmTool} or {DenyTool}, or wait up to {Lifetime.TotalMinutes:0} minutes for them to expire, then prepare again."
                );
            var proposal = new ConfirmedActionProposal
            {
                Id = Guid.NewGuid(),
                AccountId = owner.Id,
                PersonId = owner.PersonId,
                SessionId = caller.Id,
                Action = action,
                ResourceVersion = version,
                ReviewPayload = payload,
                IdempotencyKey = Guid.NewGuid(),
                PreparedAt = now,
                ExpiresAt = now + Lifetime,
            };
            proposal.Hash = HashOf(proposal, effect);
            db.ConfirmedActionProposals.Add(proposal);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return JsonSerializer.Serialize(
                new
                {
                    proposalId = proposal.Id,
                    proposal.Hash,
                    proposal.IdempotencyKey,
                    proposal.Action,
                    effect,
                    expectedState,
                    proposal.ExpiresAt,
                },
                Json
            );
        });

    /// <summary>Executes the exact prepared action once and returns its durable receipt.</summary>
    /// <param name="proposalId">The proposal identifier from preparation.</param>
    /// <param name="hash">The exact hash of the reviewed proposal.</param>
    /// <param name="idempotencyKey">The single key issued for this proposal.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The saved outcome and receipt identifier. An identical retry returns the same receipt.</returns>
    [McpServerTool(Name = ConfirmTool)]
    [Description(
        "Confirm the exact prepared proposal only after the member explicitly approves its displayed effect. Return the existing receipt for an identical retry."
    )]
    public Task<string> Confirm(
        Guid proposalId,
        string hash,
        Guid idempotencyKey,
        CancellationToken ct
    ) => ToolErrors.RunAsync(ConfirmTool, async () =>
        {
            if (
                proposalId == Guid.Empty
                || idempotencyKey == Guid.Empty
                || hash is not { Length: 64 }
                || !hash.All(char.IsAsciiHexDigit)
            )
                throw Rejected(
                    "invalid-proof",
                    "Confirmation requires the proposal ID, hash and idempotency key from Prepare. Review a fresh proposal."
                );

            var caller = MemberSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var owner = await MonitorTools.LockOwnerAsync(db, caller, ct);
            var proposal = await db.ConfirmedActionProposals.SingleOrDefaultAsync(
                item =>
                    item.Id == proposalId
                    && item.AccountId == caller.AccountId
                    && item.PersonId == caller.PersonId
                    && item.SessionId == caller.Id,
                ct
            );
            if (
                proposal is null
                || proposal.IdempotencyKey != idempotencyKey
                || !CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(proposal.Hash),
                    Convert.FromHexString(hash)
                )
            )
                throw Rejected(
                    "proposal-binding",
                    "This proposal does not match this session or its confirmation fields. Prepare and review a new proposal."
                );

            if (proposal.ReceiptId is null)
            {
                var now = DatabaseTime();
                var current =
                    proposal.Action == Pause
                        ? await MonitorTools.CurrentAsync(db, caller, ct)
                        : null;
                if (now < proposal.PreparedAt || now >= proposal.ExpiresAt)
                    proposal.Outcome = "expired";
                else if (ChatActionProposals.Handles(proposal.Action))
                    proposal.Outcome = chatActions is null
                        ? "resource-changed"
                        : await chatActions.ApplyAsync(db, proposal, ct);
                else if (proposal.Action == DisconnectBankAction && disconnect is not null)
                {
                    var result = await disconnect.DisconnectAsync(proposal.ResourceVersion, ct);
                    proposal.Outcome = result.Outcome switch
                    {
                        BankDisconnectOutcome.Disconnected => "applied",
                        BankDisconnectOutcome.DisconnectPending => "disconnect-pending",
                        BankDisconnectOutcome.CredentialCleanupPending => "cleanup-pending",
                        _ => "resource-changed",
                    };
                }
                else if (proposal.Action == RevokeShare)
                    proposal.Outcome = await RevokeAsync(proposal.ResourceVersion);
                else if (proposal.Action == DeleteHealth)
                    proposal.Outcome = await DeleteHealthAsync(proposal);
                else if (proposal.Action == DisconnectHealth)
                    proposal.Outcome = await DisconnectHealthAsync(proposal);
                else if (proposal.Action == DeleteReport)
                    proposal.Outcome =
                        creditReports is not null
                        && await creditReports.DeleteConfirmedAsync(
                            db,
                            owner,
                            proposal.ResourceVersion,
                            ct
                        )
                            ? "applied"
                            : "resource-changed";
                else if (
                    proposal.Action != Pause
                    || current?.State != "active"
                    || current.Version != proposal.ResourceVersion
                )
                    proposal.Outcome = "resource-changed";
                else
                {
                    await MonitorTools.AppendAsync(
                        db,
                        caller,
                        current with
                        {
                            Version = Guid.NewGuid(),
                            State = "paused",
                            Operation = "pause",
                            At = now,
                        },
                        ct
                    );
                    proposal.Outcome = "applied";
                }
                proposal.ReceiptId = Guid.NewGuid();
                proposal.CompletedAt = now;
                proposal.ReviewPayload = null;
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return JsonSerializer.Serialize(
                new
                {
                    proposal.ReceiptId,
                    proposal.Id,
                    proposal.Action,
                    proposal.Outcome,
                    proposal.CompletedAt,
                    message = proposal.Outcome switch
                    {
                        "applied" when proposal.Action == DisconnectBankAction =>
                            "The bank connection is disconnected: provider access is revoked and the saved credential is deleted. Saved accounts and transactions are kept.",
                        "applied" when proposal.Action == RevokeShare =>
                            "The health share is revoked.",
                        "applied" when proposal.Action == DeleteReport =>
                            "The credit report, its extracted text and its liability observations were deleted.",
                        "applied" when proposal.Action == DeleteHealth =>
                            "The person's Health Lens data is fully deleted. "
                                + HealthDataDeletionService.KeptStatement,
                        "cleanup-pending" when proposal.Action == DeleteHealth =>
                            "The records are deleted, but some stored files or saved sign-ins could not be removed, so the deletion is NOT complete. Prepare delete_health_data again to finish.",
                        _ when proposal.Action == DeleteHealth
                                && proposal.Outcome == "resource-changed" =>
                            "Nothing was changed by this approval: the stored data differs from what you reviewed. Prepare delete_health_data again to see the current counts.",
                        "applied" when proposal.Action == DisconnectHealth =>
                            "The health system connection is disconnected and its saved sign-in destroyed. Imported records are kept. Also revoke Sailfold's access in the patient portal.",
                        "cleanup-pending" when proposal.Action == DisconnectHealth =>
                            "The connection has stopped syncing, but its saved sign-in could not be destroyed, so the disconnection is NOT complete. Prepare disconnect_health_connection again to finish.",
                        "sync-running" when proposal.Action == DisconnectHealth =>
                            "Nothing was changed by this approval: a health portal sync is running and uses the saved sign-in. Wait a minute, then prepare disconnect_health_connection again.",
                        "resource-changed" when proposal.Action == DisconnectHealth =>
                            "Nothing was changed by this approval: the connection differs from what you reviewed or is already gone. Call list_health_providers before preparing a new proposal.",
                        "applied" when proposal.Action == ChatActionProposals.GoalState => "The reviewed goal state changed.",
                        "applied" when proposal.Action == ChatActionProposals.CommitmentStatus => "The reviewed commitment status changed.",
                        "applied" when proposal.Action == ChatActionProposals.WatchListAdd => "The reviewed watch-list change was saved.",
                        "unchanged" => "The record already matched your request. Nothing was changed.",
                        "resource-changed" when ChatActionProposals.Handles(proposal.Action) =>
                            "The record or your access changed after the review. Nothing was applied. Ask again for a fresh proposal.",
                        "applied" => "Foreground reminder checks are paused.",
                        "expired" => "The approval expired. Prepare and review a new proposal.",
                        "denied" =>
                            "The proposal was denied. Nothing was changed. Prepare a new proposal to try again.",
                        "provider-failed" =>
                            "The provider could not remove the connection, so nothing changed and the bank is still connected. Check the connection's lastError in list_plaid_connections, then prepare a new disconnect proposal to retry.",
                        "disconnect-pending" =>
                            "Plaid has not confirmed removal. Bank sync and reconnect are paused. Check the connection's lastError in list_plaid_connections, then prepare a new disconnect proposal to retry.",
                        "cleanup-pending" =>
                            "Provider access is revoked, but the saved credential could not be deleted yet. Prepare a new disconnect proposal to retry the cleanup.",
                        _ when proposal.Action == RevokeShare =>
                            "The health share changed or is already revoked. Call list_health_shares before preparing a new proposal.",
                        _ when proposal.Action == DeleteReport =>
                            "The credit report is no longer available or you can no longer manage it. Call list_credit_reports before preparing another deletion.",
                        _ when proposal.Action == DisconnectBankAction =>
                            "The bank connection changed or was already disconnected. Check list_plaid_connections before preparing a new proposal.",
                        _ =>
                            "The reminder monitor changed. Review its current state before preparing a new proposal.",
                    },
                },
                Json
            );
        });

    /// <summary>Whether a tool may be called directly in this session instead of through prepare and confirm.</summary>
    /// <param name="context">The current request, or <see langword="null"/> outside a request.</param>
    /// <param name="tool">The MCP tool name.</param>
    /// <returns><see langword="false"/> for a phone or web app session calling a tool whose approval the server owns.</returns>
    internal static bool DirectCallAllowed(HttpContext? context, string tool) =>
        tool is not (RevokeShare or DisconnectBankAction or DeleteReport or DeleteHealth or DisconnectHealth)
        || MemberSession.From(context) is null;

    private async Task<string> RevokeAsync(Guid shareId)
    {
        if (access is null)
            return "resource-changed";
        var caller = await access.GetCallerAsync();
        var share = await access.DescribeRevocableGrantAsync(caller, shareId);
        if (!share.Active)
            return "resource-changed";
        await access.RevokeGrantAsync(caller, shareId);
        return "applied";
    }

    /// <summary>Records a denial for a prepared proposal so it can never execute.</summary>
    /// <param name="proposalId">The proposal identifier from preparation.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The durable receipt. A proposal already decided keeps its first outcome.</returns>
    [McpServerTool(Name = DenyTool)]
    [Description(
        "Deny a prepared proposal. Nothing changes and the proposal can no longer be confirmed. Use when the member declines the displayed effect."
    )]
    public Task<string> Deny(Guid proposalId, CancellationToken ct) =>
        ToolErrors.RunAsync(DenyTool, async () =>
        {
            if (proposalId == Guid.Empty)
                throw Rejected(
                    "invalid-proof",
                    "Denial requires the proposal ID from Prepare. Review a fresh proposal or use list_sailfold_action_history."
                );
            var caller = MemberSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            _ = await MonitorTools.LockOwnerAsync(db, caller, ct);
            var proposal = await db.ConfirmedActionProposals.SingleOrDefaultAsync(
                item =>
                    item.Id == proposalId
                    && item.AccountId == caller.AccountId
                    && item.PersonId == caller.PersonId
                    && item.SessionId == caller.Id,
                ct
            );
            if (proposal is null)
                throw Rejected(
                    "proposal-binding",
                    "This proposal does not belong to this session. Use list_sailfold_action_history to find a proposal you prepared."
                );
            if (proposal.ReceiptId is null)
            {
                var now = DatabaseTime();
                proposal.ReceiptId = Guid.NewGuid();
                proposal.CompletedAt = now;
                proposal.Outcome = now >= proposal.ExpiresAt ? "expired" : "denied";
                proposal.ReviewPayload = null;
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return JsonSerializer.Serialize(
                new
                {
                    proposal.ReceiptId,
                    proposal.Id,
                    proposal.Action,
                    proposal.Outcome,
                    proposal.CompletedAt,
                },
                Json
            );
        });

    /// <summary>Lists the caller's recent proposals, decisions and outcomes.</summary>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>Newest first. Never includes confirmation proofs.</returns>
    [McpServerTool(Name = HistoryTool, ReadOnly = true)]
    [Description(
        "List recent action proposals with status (pending, applied, denied, expired, resource-changed, sync-running, disconnect-pending or cleanup-pending) and whose authority was used."
    )]
    public Task<string> History(CancellationToken ct) =>
        ToolErrors.RunAsync(HistoryTool, async () =>
        {
            var caller = MemberSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            var rows = await db
                .ConfirmedActionProposals.AsNoTracking()
                .Where(item =>
                    item.AccountId == caller.AccountId && item.PersonId == caller.PersonId
                )
                .OrderByDescending(item => item.PreparedAt)
                .Take(HistoryLimit)
                .ToListAsync(ct);
            var now = DatabaseTime();
            return JsonSerializer.Serialize(
                rows.Select(item => new
                {
                    proposalId = item.Id,
                    item.Action,
                    status = item.Outcome ?? (now >= item.ExpiresAt ? "expired" : "pending"),
                    item.PreparedAt,
                    item.ExpiresAt,
                    item.CompletedAt,
                    item.ReceiptId,
                    authority = "your own signed-in account",
                }),
                Json
            );
        });

    /// <summary>The digest of a proposal's immutable fields and the effect the member reviewed.</summary>
    private static string HashOf(ConfirmedActionProposal proposal, string effect)
    {
        var binding = new
        {
            proposal.Id,
            proposal.AccountId,
            proposal.PersonId,
            proposal.SessionId,
            proposal.Action,
            proposal.ResourceVersion,
            proposal.IdempotencyKey,
            proposal.ExpiresAt,
            Effect = effect,
        };
        // Preserve the original format for legacy proposals whose preview is rehashed at confirmation.
        var bytes = proposal.ReviewPayload is null
            ? JsonSerializer.SerializeToUtf8Bytes(binding, Json)
            : JsonSerializer.SerializeToUtf8Bytes(new { Binding = binding, proposal.ReviewPayload }, Json);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static string HealthDeletionEffect(HealthDataPreview preview) =>
        $"{DeleteHealthEffect} Person: {preview.Person}. Counts: {JsonSerializer.Serialize(preview.Counts, Json)}. Preview code {preview.Code}. {HealthDataDeletionService.KeptStatement}";

    /// <summary>Deletes only if a fresh preview still matches what the member reviewed.</summary>
    private async Task<string> DeleteHealthAsync(ConfirmedActionProposal proposal)
    {
        if (healthData is null)
            return "resource-changed";
        var preview = await healthData.PreviewAsync(proposal.ResourceVersion);
        if (HashOf(proposal, HealthDeletionEffect(preview)) != proposal.Hash)
            return "resource-changed";
        var result = await healthData.DeleteAsync(preview.SubjectId, preview.Code);
        return result.Complete ? "applied" : "cleanup-pending";
    }

    private static string HealthDisconnectionEffect(HealthDisconnectPreview preview) =>
        $"{HealthConnectionDisconnectService.Effect} Person: {preview.Person}. Health system: {preview.Provider}. Preview code {preview.Code}.";

    /// <summary>Disconnects only if a fresh preview still matches what the member reviewed.</summary>
    private async Task<string> DisconnectHealthAsync(ConfirmedActionProposal proposal)
    {
        if (healthConnections is null)
            return "resource-changed";
        HealthDisconnectPreview preview;
        try
        {
            preview = await healthConnections.PreviewByIdAsync(proposal.ResourceVersion);
        }
        catch (ToolException)
        {
            return "resource-changed";
        }
        if (HashOf(proposal, HealthDisconnectionEffect(preview)) != proposal.Hash)
            return "resource-changed";
        try
        {
            var result = await healthConnections.DisconnectAsync(
                preview.SubjectId,
                preview.ProviderId.ToString(),
                preview.Code
            );
            return result.Complete ? "applied" : "cleanup-pending";
        }
        catch (HealthSyncRunningException)
        {
            return "sync-running";
        }
    }

    private DateTimeOffset DatabaseTime()
    {
        // Normalize before returning either the first receipt or a stored retry.
        var now = clock.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    private ToolException Rejected(string reason, string message)
    {
        logger.LogInformation("Sailfold action request rejected with reason {Reason}.", reason);
        return new ToolException(message);
    }
}
