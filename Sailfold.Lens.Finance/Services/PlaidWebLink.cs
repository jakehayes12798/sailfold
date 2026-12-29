using Sailfold.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Serilog;

namespace Sailfold.Lens.Finance.Services;

/// <summary>
/// Settings for linking a bank from chat, read from <c>Sailfold:Plaid</c>. The public client id may be stored directly in
/// configuration; the confidential client secret and linked-bank access tokens are read from Secrets Manager.
/// </summary>
public sealed class PlaidLinkOptions
{
    /// <summary><c>Production</c> by default; use <c>Sandbox</c> only when explicitly configured.</summary>
    public string Environment { get; set; } = "Production";

    /// <summary>The Plaid API environment selected by <see cref="Environment">Environment</see>.</summary>
    /// <exception cref="InvalidOperationException">When <see cref="Environment">Environment</see> is not <c>Production</c> or <c>Sandbox</c>.</exception>
    public Going.Plaid.Environment PlaidEnvironment =>
        string.Equals(Environment, "Production", StringComparison.OrdinalIgnoreCase)
            ? Going.Plaid.Environment.Production
        : string.Equals(Environment, "Sandbox", StringComparison.OrdinalIgnoreCase)
            ? Going.Plaid.Environment.Sandbox
        : throw new InvalidOperationException(
            $"Unsupported Sailfold:Plaid:Environment value '{Environment}'. Set it to 'Production' for live bank connections or 'Sandbox' for test data."
        );

    /// <summary>The public Plaid client id. Prefer configuration over storing this non-secret value in Secrets Manager.</summary>
    public string? ClientId { get; set; }

    /// <summary>Legacy Secrets Manager id for the public client id; used only when <see cref="ClientId">ClientId</see> is empty.</summary>
    public string? ClientIdSecretId { get; set; }
    /// <summary>The Secrets Manager id of the Plaid client secret.</summary>
    public string? ClientSecretSecretId { get; set; }

    /// <summary>The Secrets Manager project new access-token secrets are created in.</summary>
    public string? TokenProjectId { get; set; }

    /// <summary>
    /// Off by default. Allows linking brokerage and retirement accounts through Plaid Investments. Turn it on only when the Plaid
    /// plan in use includes Investments at no cost: on a paid plan, holdings are a billed subscription for each connection.
    /// </summary>
    public bool InvestmentsEnabled { get; set; }

    /// <summary>The gateway's public https address; the hosted link page and the webhook are served under it.</summary>
    public string? PublicUrl { get; set; }

    /// <summary>Reads the Plaid settings from configuration.</summary>
    /// <param name="config">The application configuration.</param>
    /// <returns>The settings.</returns>
    public static PlaidLinkOptions From(IConfiguration config)
    {
        var o = new PlaidLinkOptions();
        config.GetSection("Sailfold:Plaid").Bind(o);
        o.PublicUrl ??= config["Gateway:PublicUrl"];
        _ = o.PlaidEnvironment;
        return o;
    }

    /// <summary>True when everything needed to link an account and receive webhooks is set.</summary>
    public bool IsConfigured =>
        (!string.IsNullOrWhiteSpace(ClientId) || !string.IsNullOrWhiteSpace(ClientIdSecretId))
        && !string.IsNullOrWhiteSpace(ClientSecretSecretId)
        && !string.IsNullOrWhiteSpace(TokenProjectId)
        && Uri.TryCreate(PublicUrl, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps;
}

/// <summary>What the callback did, in terms the gateway turns into a response.</summary>
public enum PlaidCallbackKind
{
    /// <summary>The bank was linked.</summary>
    Connected,
    /// <summary>The link was no longer valid.</summary>
    Expired,
    /// <summary>Linking failed.</summary>
    Failed,
}

/// <summary>The outcome of a finished bank link.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Message">The text to show.</param>
public sealed record PlaidCallbackResult(PlaidCallbackKind Kind, string Message);

/// <summary>What one sync did.</summary>
public sealed record SyncSummary(
    string Institution,
    int Added,
    int Modified,
    int Removed,
    string Status,
    bool Investments = false,
    string? Error = null
)
{
    /// <summary>The status reported for an investment connection while Investments is turned off; nothing was requested from Plaid.</summary>
    public const string InvestmentsDisabled = "investments-disabled";
}

/// <summary>
/// Linking a person's bank from chat and keeping it synced, mirroring ADR-0014. <see cref="StartAsync">StartAsync</see> (a tool call) checks the caller
/// may link that person and returns a link to the gateway's hosted page; <see cref="CompleteAsync">CompleteAsync</see> (the page's POST) consumes the state,
/// exchanges Plaid's one-time public token and stores the access token in Secrets Manager. The assistant never sees a token or secret.
/// </summary>
public sealed class PlaidWebLink(
    PlaidLinkOptions options,
    PlaidLinkStore store,
    AccessService access,
    IFinanceSource source,
    [FromKeyedServices(FinanceServiceCollectionExtensions.PlaidTokenStoreKey)] ISecretStore tokens,
    FinanceIngestor ingestor,
    PlaidWebhookVerifier verifier,
    IDbContextFactory<FinanceDbContext> financeFactory,
    IDbContextFactory<CoreDbContext> coreFactory
)
{
    /// <summary>Whether bank linking is set up.</summary>
    public bool IsConfigured => options.IsConfigured;

    /// <summary>Whether this server allows investment accounts to be linked and synced.</summary>
    public bool InvestmentsEnabled => options.InvestmentsEnabled;

    private string Base => options.PublicUrl!.TrimEnd('/');

    /// <summary>
    /// Starts linking (or, with <paramref name="reconnectItemId"/>, re-signing-in) for a person the caller may manage, and returns the address to open.
    /// </summary>
    public async Task<(string Url, string Person, DateTimeOffset ExpiresAt)> StartAsync(
        string? person,
        string? reconnectItemId,
        CancellationToken ct = default,
        bool investments = false
    )
    {
        if (!options.IsConfigured)
            throw new ToolException(
                "Linking a bank from chat is not set up on this server (see docs/operations.md)."
            );
        if (investments && !options.InvestmentsEnabled)
            throw new ToolException(
                "Linking investment accounts is turned off on this server. The person running it can set Sailfold:Plaid:InvestmentsEnabled to true after confirming the Plaid plan includes Investments at no cost, then restart the gateway (see docs/operations.md)."
            );
        if (investments && reconnectItemId is { Length: > 0 })
            throw new ToolException(
                "A reconnect cannot add investments to an existing connection. Call start_plaid_link with reconnectItemId alone to sign in again, or with investments true and no reconnectItemId to link investment accounts."
            );
        var (subject, caller) = await access.ResolveAsync(person, "start_plaid_link");
        await using (var core = await coreFactory.CreateDbContextAsync(ct))
            if (
                caller.PersonId is not { } me
                || !await AccessService.CanManageAsync(core, me, subject.Id)
            )
            {
                await access.LogAsync(caller, subject.Id, "start_plaid_link", "denied", 0);
                throw new UnauthorizedAccessException(
                    "Only a person, or their guardian, can link their accounts."
                );
            }

        var link = reconnectItemId is { Length: > 0 }
            ? await StartReconnectAsync(subject.Id, reconnectItemId, ct)
            : await CreateLinkTokenAsync(subject.Id, null, ct, investments);

        var pending = store.Add(
            link.LinkToken,
            caller.PersonId!.Value,
            caller.Login,
            subject.Id,
            DateTimeOffset.UtcNow + PlaidLinkStore.Lifetime,
            reconnectItemId is { Length: > 0 } ? reconnectItemId : null,
            investments,
            subject.Name
        );
        await access.LogAsync(caller, subject.Id, "start_plaid_link", "allowed", 0);
        return ($"{Base}/plaid/link?state={pending.State}", subject.Name, pending.ExpiresAt);
    }

    private async Task<LinkTokenResult> StartReconnectAsync(
        Guid subjectId,
        string reconnectItemId,
        CancellationToken ct
    )
    {
        await using var db = await financeFactory.CreateDbContextAsync(ct);
        var itemId = await db
            .PlaidItems.Where(i => i.SubjectId == subjectId && i.ItemId == reconnectItemId)
            .Select(i => (Guid?)i.Id)
            .SingleOrDefaultAsync(ct)
            ?? throw new ToolException(
                "No such connection for that person. List connections with list_plaid_connections."
            );
        return await WithItemLockAsync(itemId, ReconnectLockedAsync, ct);

        async Task<LinkTokenResult> ReconnectLockedAsync()
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var item = await db.LockPlaidItemAsync(itemId, ct)
                ?? throw new ToolException(
                    "The connection was removed. List connections with list_plaid_connections."
                );
            if (PlaidItem.BlocksSyncAndReconnect(item.Status))
                throw new ToolException(ReconnectBlockedMessage(item.Status));
            var token = await tokens.ReadAsync(item.AccessTokenSecretId, ct);
            return await CreateLinkTokenAsync(subjectId, token, ct);
        }
    }

    private async Task<LinkTokenResult> CreateLinkTokenAsync(
        Guid subjectId,
        string? updateToken,
        CancellationToken ct,
        bool investments = false
    )
    {
        try
        {
            return await source.CreateLinkTokenAsync(
                subjectId.ToString(),
                Base + "/plaid/webhook",
                updateToken,
                investments,
                ct
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Plaid link token could not be created: {Reason}", ex.Message);
            throw new ToolException(
                investments
                    ? $"Could not start linking investment accounts ({DescribeSyncFailure(ex)}). Check the Gateway log, and that Investments is enabled for this client on the Plaid plan already in use. Do not upgrade the plan to fix this."
                    : $"Could not start linking with Plaid ({DescribeSyncFailure(ex)}). Check the Gateway log and the Sailfold:Plaid settings, then try again."
            );
        }
    }

    private static string ReconnectBlockedMessage(string status) =>
        status == PlaidItem.DisconnectPending
            ? "Plaid removal is unconfirmed, so this bank connection is paused. Prepare a new disconnect proposal to finish removing it."
            : "That bank connection was disconnected and its access was revoked, so it cannot be reconnected. Start a new link with start_plaid_link and no reconnectItemId.";

    /// <summary>The link token for the hosted page, by state; null when the state is unknown or expired. Does not consume the state.</summary>
    public string? LinkTokenFor(string? state) => store.PeekForPage(state)?.LinkToken;

    /// <summary>The pending link behind a state, for the Gateway's pages. Does not use a page read or consume it.</summary>
    /// <param name="state">The state from the link.</param>
    /// <returns>The pending link, or <see langword="null"/> when it is unknown or expired.</returns>
    public PendingPlaidLink? Find(string? state) => store.Peek(state);

    /// <summary>
    /// Finishes a Link session the browser reports as successful. A link that would repeat an already saved account is refused
    /// before the public token is exchanged, so no access token or row is created. Never puts a token or secret in the message.
    /// </summary>
    /// <param name="state">The one-use state from <see cref="StartAsync">StartAsync</see>.</param>
    /// <param name="publicToken">Plaid's one-time token; not needed for a reconnect.</param>
    /// <param name="institutionName">The institution name Link reported.</param>
    /// <param name="accounts">The accounts Link reported; required for a new link.</param>
    /// <param name="browserPersonId">The person the reporting browser is signed in as; nothing is stored unless they asked for the link.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>What happened, with a message safe to show on the hosted page.</returns>
    public async Task<PlaidCallbackResult> CompleteAsync(
        string? state,
        string? publicToken,
        string? institutionName,
        IReadOnlyList<LinkedAccountInfo?>? accounts,
        Guid? browserPersonId,
        CancellationToken ct = default
    )
    {
        var pending = store.Take(state);
        if (pending is null)
            return new PlaidCallbackResult(
                PlaidCallbackKind.Expired,
                "This link has expired or was already used. Ask your assistant for a new one."
            );
        if (browserPersonId != pending.CallerPersonId)
            return new PlaidCallbackResult(
                PlaidCallbackKind.Failed,
                "Nothing was linked, because this browser is not signed in as the person who asked for the link. Ask your assistant for a new link, then open it in a browser signed in to your own Sailfold web app."
            );
        // Plaid's update mode (a reconnect) keeps the existing access token valid and needs no public-token exchange.
        var reconnecting = pending.ReconnectItemId is { Length: > 0 };
        if (!reconnecting && string.IsNullOrWhiteSpace(publicToken))
            return new PlaidCallbackResult(
                PlaidCallbackKind.Failed,
                "Linking did not complete. Ask your assistant to start again."
            );

        using var scope = AuditContext.Begin(pending.Login, "remote", Guid.NewGuid().ToString("N"));
        // True once the connection is saved, so a later failure never tells the person to link the bank again.
        var linked = false;
        try
        {
            await using (var core = await coreFactory.CreateDbContextAsync(ct))
                if (
                    !await AccessService.CanManageAsync(
                        core,
                        pending.CallerPersonId,
                        pending.SubjectId
                    )
                )
                    return new PlaidCallbackResult(
                        PlaidCallbackKind.Failed,
                        "That link is no longer allowed. Ask your assistant to start again."
                    );

            if (reconnecting)
            {
                await using var existing = await financeFactory.CreateDbContextAsync(ct);
                var broken = await existing
                    .PlaidItems.AsNoTracking()
                    .FirstOrDefaultAsync(
                        i =>
                            i.SubjectId == pending.SubjectId && i.ItemId == pending.ReconnectItemId,
                        ct
                    )
                    ?? throw new ToolException("The connection being repaired no longer exists.");
                linked = true;
                // The sync sets the item back to active on success, and keeps it flagged if the login still does not work.
                var sync = await SyncAsync(broken.Id, ct);
                if (PlaidItem.BlocksSyncAndReconnect(sync.Status))
                    return new PlaidCallbackResult(
                        PlaidCallbackKind.Failed,
                        ReconnectBlockedMessage(sync.Status)
                    );
                return new PlaidCallbackResult(
                    PlaidCallbackKind.Connected,
                    "Your bank is signed in again. You can close this tab."
                );
            }

            var institution = string.IsNullOrWhiteSpace(institutionName)
                ? "Bank"
                : institutionName.Trim();

            // Held from the duplicate check through the first sync, so a second link for the same bank sees these accounts.
            // In-process for the same reason as the per-item locks (ADR-0001).
            var gate = _linkLocks.GetOrAdd(
                (pending.SubjectId, institution.ToUpperInvariant()),
                _ => new SemaphoreSlim(1, 1)
            );
            await gate.WaitAsync(ct);
            using var held = new Releaser(gate);
            if (await RefuseDuplicateAsync(pending, institution, accounts, ct) is { } refusal)
                return refusal;

            var exchanged = await source.ExchangePublicTokenAsync(publicToken!, ct);
            await using var db = await financeFactory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var existingItemId = await db
                .PlaidItems.Where(i => i.ItemId == exchanged.ItemId)
                .Select(i => (Guid?)i.Id)
                .SingleOrDefaultAsync(ct);
            var item = existingItemId.HasValue
                ? await db.LockPlaidItemAsync(existingItemId.Value, ct)
                : null;
            if (item is null)
            {
                var secretId = await tokens.CreateAsync(
                    $"Plaid:Item:{exchanged.ItemId}",
                    exchanged.AccessToken,
                    ct
                );
                item = new PlaidItem
                {
                    SubjectId = pending.SubjectId,
                    ItemId = exchanged.ItemId,
                    AccessTokenSecretId = secretId,
                    InstitutionName = institution,
                    Investments = pending.Investments,
                };
                db.PlaidItems.Add(item);
            }
            else
            {
                if (PlaidItem.BlocksSyncAndReconnect(item.Status))
                    return new PlaidCallbackResult(
                        PlaidCallbackKind.Failed,
                        ReconnectBlockedMessage(item.Status)
                    );
                item.Status = PlaidItem.Active;
                item.LastError = null;
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            linked = true;
            var linkedSync = await SyncAsync(item.Id, ct);
            if (PlaidItem.BlocksSyncAndReconnect(linkedSync.Status))
                return new PlaidCallbackResult(
                    PlaidCallbackKind.Failed,
                    ReconnectBlockedMessage(linkedSync.Status)
                );
            return new PlaidCallbackResult(
                PlaidCallbackKind.Connected,
                pending.Investments
                    ? "Your investment account is linked. You can close this tab."
                    : "Your bank is linked. You can close this tab."
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Plaid link could not be completed: {Reason}", ex.Message);
            // Our own refusals already say what happened; anything else is reduced to a caller-safe description.
            var cause = ex is ToolException ? ex.Message : $"Cause: {DescribeSyncFailure(ex)}.";
            return new PlaidCallbackResult(
                PlaidCallbackKind.Failed,
                linked
                    ? $"Your bank is linked, but its sync did not finish. {GetSafeSyncFailure(ex)} Do not link it again; ask your assistant to run sync_finance_item."
                    : $"Linking did not finish. {cause} Start again with a new link; if it repeats, check the Gateway log."
            );
        }
    }

    private readonly ConcurrentDictionary<
        (Guid Subject, string Institution),
        SemaphoreSlim
    > _linkLocks = new();

    private readonly struct Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    // Plaid Link offers more accounts than a household realistically has at one bank well below this.
    private const int MaxLinkedAccounts = 500;

    private async Task<PlaidCallbackResult?> RefuseDuplicateAsync(
        PendingPlaidLink pending,
        string institution,
        IReadOnlyList<LinkedAccountInfo?>? accounts,
        CancellationToken ct
    )
    {
        var offered = accounts?.OfType<LinkedAccountInfo>().ToList() ?? [];
        if (offered.Count is 0 or > MaxLinkedAccounts)
            return await RefuseAsync(
                $"Nothing was linked: the sign-in page sent {offered.Count} accounts, and 1 to {MaxLinkedAccounts} are needed to check for duplicates. Ask your assistant for a new link and select at least one account."
            );

        await using var db = await financeFactory.CreateDbContextAsync(ct);
        // Another person's connection to the same (joint) account is deliberately not considered, and neither is a disconnected one.
        var items = (
            await db
                .PlaidItems.AsNoTracking()
                .Where(i => i.SubjectId == pending.SubjectId && i.Status != PlaidItem.Disconnected)
                .ToListAsync(ct)
        )
            .Where(i =>
                string.Equals(i.InstitutionName, institution, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        var connected = items.Select(i => i.Id).ToList();
        if (connected.Count == 0)
            return null;
        var saved = await db
            .Accounts.AsNoTracking()
            .Where(a => connected.Contains(a.PlaidItemId))
            .ToListAsync(ct);

        // With no saved accounts there is nothing to compare, so a connection that never synced could otherwise be doubled.
        // Only connections of the same kind: an investment connection still waiting for holdings must not block a bank link.
        if (
            items.Any(i =>
                i.Investments == pending.Investments && saved.All(a => a.PlaidItemId != i.Id)
            )
        )
            return await RefuseAsync(
                $"Nothing was linked: {institution} already has a connection that has not finished its first sync, so duplicates cannot be checked. Ask your assistant to run sync_finance_item (or reconnect that bank), then try again."
            );
        if (!saved.Any(a => offered.Any(o => DuplicateBankLink.IsSameAccount(a, o))))
            return null;
        if (
            items.Any(i =>
                i.Status == PlaidItem.DisconnectPending
                && saved.Any(a =>
                    a.PlaidItemId == i.Id && offered.Any(o => DuplicateBankLink.IsSameAccount(a, o))
                )
            )
        )
            return await RefuseAsync(
                $"Nothing was added: {institution} has a connection with these accounts whose removal is unconfirmed. Ask your assistant to prepare and confirm a new disconnect for it, then start a new link."
            );
        if (
            pending.Investments
            && items.Any(i =>
                !i.Investments
                && saved.Any(a =>
                    a.PlaidItemId == i.Id && offered.Any(o => DuplicateBankLink.IsSameAccount(a, o))
                )
            )
        )
            return await RefuseAsync(
                $"Nothing was added: an account you chose is already saved through your {institution} bank connection, which has no holdings. Start a new link and select only accounts that are not linked yet, or disconnect that bank connection first."
            );
        return await RefuseAsync(
            $"Nothing was added: {institution} is already linked with at least one of the accounts you chose. To sign in to it again, ask your assistant to reconnect it (start_plaid_link with its item id from list_plaid_connections as reconnectItemId). To add other accounts, start a new link and select only accounts that are not linked yet."
        );

        async Task<PlaidCallbackResult> RefuseAsync(string message)
        {
            await access.LogAsync(
                new Caller(pending.Login, pending.CallerPersonId, null),
                pending.SubjectId,
                "start_plaid_link",
                "denied",
                0
            );
            return new PlaidCallbackResult(PlaidCallbackKind.Failed, message);
        }
    }

    // The single Finance Gateway (ADR-0001) serializes provider token use per item. Database row locks protect stored transitions.
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _itemLocks = new();

    /// <summary>
    /// Syncs one item to the end of its transactions. Safe to repeat and safe to overlap: calls for the same item run one at a time, every
    /// page is fetched before any transaction is merged (so a failure part-way leaves nothing half-applied), the merge is idempotent, and
    /// the cursor is saved only after the merge has been saved.
    /// </summary>
    public Task<SyncSummary> SyncAsync(Guid plaidItemId, CancellationToken ct = default) =>
        WithItemLockAsync(plaidItemId, () => SyncLockedAsync(plaidItemId, ct), ct);

    internal async Task<T> WithItemLockAsync<T>(
        Guid plaidItemId,
        Func<Task<T>> operation,
        CancellationToken ct
    )
    {
        var gate = _itemLocks.GetOrAdd(plaidItemId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            return await operation();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SyncSummary> SyncLockedAsync(Guid plaidItemId, CancellationToken ct)
    {
        await using var db = await financeFactory.CreateDbContextAsync(ct);
        var item = await db.PlaidItems.AsNoTracking().FirstAsync(i => i.Id == plaidItemId, ct);
        if (PlaidItem.BlocksSyncAndReconnect(item.Status))
            return new SyncSummary(item.InstitutionName, 0, 0, 0, item.Status, item.Investments);
        if (item.Investments && !options.InvestmentsEnabled)
            return new SyncSummary(
                item.InstitutionName,
                0,
                0,
                0,
                SyncSummary.InvestmentsDisabled,
                true
            );
        var startedAt = DateTimeOffset.UtcNow;
        var actor = AuditContext.Current.Actor;
        try
        {
            var accessToken = await tokens.ReadAsync(item.AccessTokenSecretId, ct);
            SyncPage changes;
            IReadOnlyList<SourceAccount> accounts;
            IReadOnlyList<SourceHolding>? holdings = null;
            if (item.Investments)
            {
                // Holdings only. Asking for transactions would add the Transactions product to this Item.
                var snapshot = await source.GetHoldingsAsync(accessToken, ct);
                accounts = snapshot.Accounts;
                holdings = snapshot.Holdings;
                changes = new SyncPage([], [], [], "", false);
            }
            else
                (changes, accounts) = await ReadTransactionsAsync(accessToken, item.Cursor, ct);

            // The provider requests have finished. Take the row lock only while applying this snapshot.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var current = await db.LockPlaidItemAsync(plaidItemId, ct);
            if (current is null)
                throw new ToolException(
                    "The Plaid connection was removed while syncing. Reconnect it before syncing again."
                );
            if (
                PlaidItem.BlocksSyncAndReconnect(current.Status)
                || current.Cursor != item.Cursor
                || current.LastSyncedAt != item.LastSyncedAt
            )
                return new SyncSummary(
                    current.InstitutionName,
                    0,
                    0,
                    0,
                    current.Status,
                    current.Investments
                );

            var run = await ingestor.ApplyAsync(
                db,
                item.SubjectId,
                item.Id,
                changes,
                accounts,
                actor,
                startedAt,
                ct,
                holdings
            );
            if (!item.Investments)
                current.Cursor = changes.NextCursor;
            current.Status = PlaidItem.Active;
            current.LastError = null;
            current.LastSyncedAt = run.FinishedAt;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new SyncSummary(
                current.InstitutionName,
                run.Added,
                run.Modified,
                run.Removed,
                current.Status,
                current.Investments
            );
        }
        catch (Exception ex)
        {
            var cancelled = ex is OperationCanceledException && ct.IsCancellationRequested;
            var loginRequired =
                ex is FinanceSourceException { ErrorCode: FinanceSourceException.LoginRequired };
            var reason =
                cancelled
                    ? "The transaction sync was cancelled. Retry to continue from the last committed cursor."
                : loginRequired
                    ? "Plaid reported ITEM_LOGIN_REQUIRED. Reconnect this bank to resume sync."
                // Our own refusals already say what happened and what to do.
                : ex is ToolException ? ex.Message
                : $"Transaction sync failed ({ex.GetType().Name}). Check provider and database availability, then retry from the last committed cursor.";
            if (item.Investments && !loginRequired && ex is not ToolException)
                reason = DescribeHoldingsFailure(ex, cancelled);
            var attemptId = Guid.NewGuid();
            reason += $" Reference {attemptId:D} in the Gateway log.";
            ex.Data[SyncFailureMessageKey] = reason;
            Log.Warning(
                "Plaid sync attempt {SyncAttemptId} failed: {Reason}. Diagnostic: {Diagnostic}",
                attemptId,
                reason,
                DescribeSyncFailure(ex)
            );
            try
            {
                await using var failureDb = await financeFactory.CreateDbContextAsync();
                await using var failureTransaction =
                    await failureDb.Database.BeginTransactionAsync();
                var current = await failureDb.LockPlaidItemAsync(
                    plaidItemId,
                    CancellationToken.None
                );
                if (current is not null)
                {
                    // A later successful sync owns the current status, even if another attempt failed.
                    if (
                        !cancelled
                        && !PlaidItem.BlocksSyncAndReconnect(current.Status)
                        && current.Cursor == item.Cursor
                        && current.LastSyncedAt == item.LastSyncedAt
                    )
                    {
                        current.LastError = reason;
                        if (loginRequired)
                            current.Status = PlaidItem.NeedsReconnect;
                    }
                    failureDb.IngestRuns.Add(
                        new IngestRun
                        {
                            Id = attemptId,
                            SubjectId = current.SubjectId,
                            PlaidItemId = current.Id,
                            Actor = actor,
                            StartedAt = startedAt,
                            FinishedAt = DateTimeOffset.UtcNow,
                            Outcome = cancelled ? "cancelled" : "failed",
                            Warnings = JsonSerializer.Serialize(
                                new[] { reason, DescribeSyncFailure(ex) }
                            ),
                        }
                    );
                    await failureDb.SaveChangesAsync();
                    await failureTransaction.CommitAsync();
                }
            }
            catch (Exception historyError)
            {
                Log.Warning(
                    "Plaid sync attempt {SyncAttemptId} could not save failure history ({Diagnostic}). Check database connectivity and access.",
                    attemptId,
                    DescribeSyncFailure(historyError)
                );
            }
            throw;
        }
    }

    private async Task<(
        SyncPage Changes,
        IReadOnlyList<SourceAccount> Accounts
    )> ReadTransactionsAsync(string accessToken, string? startCursor, CancellationToken ct)
    {
        var accounts = await source.GetAccountsAsync(accessToken, ct);

        // Fetch every page first. Plaid's guidance is to take the whole run of updates before applying any of it, and a restart
        // (a page after the first failing, or Plaid asking to start over) must find nothing already merged from a half-read snapshot.
        var added = new List<SourceTransaction>();
        var modified = new List<SourceTransaction>();
        var removedIds = new List<string>();
        string? cursor;
        for (var attempt = 0; ; attempt++)
        {
            added.Clear();
            modified.Clear();
            removedIds.Clear();
            cursor = startCursor;
            try
            {
                while (true)
                {
                    var page = await source.SyncTransactionsAsync(accessToken, cursor, ct);
                    added.AddRange(page.Added);
                    modified.AddRange(page.Modified);
                    removedIds.AddRange(page.RemovedTransactionIds);
                    cursor = page.NextCursor;
                    if (!page.HasMore)
                        break;
                }
                break;
            }
            // Plaid asks for a restart from the cursor the run began with, once; nothing has been merged yet.
            catch (FinanceSourceException ex)
                when (attempt == 0
                    && ex.ErrorCode == FinanceSourceException.MutationDuringPagination
                ) { }
        }

        // A transaction for an account we have no record of would be skipped by the merge while the cursor moved past it, losing it for
        // good. Accounts can appear (or change id) while a run is paging, so look again once, and fail the run, cursor unmoved, if any
        // are still unknown: the next sync gets the same transactions again.
        if (UnknownAccounts(added, modified, accounts).Count > 0)
        {
            accounts = await source.GetAccountsAsync(accessToken, ct);
            var stillUnknown = UnknownAccounts(added, modified, accounts);
            if (stillUnknown.Count > 0)
                throw new ToolException(
                    $"Plaid returned transactions for {stillUnknown.Count} account(s) it did not list. Nothing was merged and the sync will try again."
                );
        }
        return (new SyncPage(added, modified, removedIds, cursor!, false), accounts);
    }

    private static string DescribeHoldingsFailure(Exception ex, bool cancelled)
    {
        if (cancelled)
            return "The holdings sync was cancelled. The last successful snapshot is kept; retry with sync_finance_item.";
        var next = (ex as FinanceSourceException)?.ErrorCode switch
        {
            "PRODUCT_NOT_READY" =>
                "Plaid is still preparing this account's holdings. Retry with sync_finance_item in a few minutes.",
            "NO_INVESTMENT_ACCOUNTS" =>
                "The sign-in shares no investment account. Disconnect this connection and link again, choosing an investment account.",
            "PRODUCTS_NOT_SUPPORTED" =>
                "This institution or account does not support Plaid Investments. Disconnect this connection.",
            "ADDITIONAL_CONSENT_REQUIRED" or "ACCESS_NOT_GRANTED" =>
                "Holdings were not authorized at the institution. Reconnect this connection and allow access to investments.",
            _ =>
                "Check Plaid and database availability, then retry with sync_finance_item. Do not upgrade the Plaid plan to fix this.",
        };
        return $"Holdings sync failed ({DescribeSyncFailure(ex)}). The last successful snapshot is kept. {next}";
    }

    private const string SyncFailureMessageKey = "Sailfold.Plaid.SyncFailureMessage";

    /// <summary>
    /// The text about a failed sync that is safe to show or log. A failure <see cref="SyncAsync">SyncAsync</see> recorded keeps its stored
    /// reason. One thrown before the attempt began (no database context, or the item could not be read) is logged here with its exception
    /// under a new reference, so the reference in the returned text can always be found in the Gateway log.
    /// </summary>
    /// <param name="ex">The exception the sync threw.</param>
    /// <param name="investments">Whether the item holds investments, or null when the caller does not know.</param>
    /// <returns>The reason, ending in the reference to look up.</returns>
    internal static string GetSafeSyncFailure(Exception ex, bool? investments = null)
    {
        if (ex.Data[SyncFailureMessageKey] is string recorded)
            return recorded;

        var subject = investments switch
        {
            true => "Holdings",
            false => "Transaction",
            null => "Plaid",
        };
        var reference = Guid.NewGuid();
        var reason =
            $"{subject} sync could not start ({DescribeSyncFailure(ex)}). Check database connectivity and access, then retry with sync_finance_item. Reference {reference:D} in the Gateway log.";
        Log.Warning(
            ex,
            "Plaid sync attempt {SyncAttemptId} could not start: {Reason}",
            reference,
            reason
        );
        return reason;
    }

    private static string DescribeSyncFailure(Exception ex)
    {
        if ((ex as PostgresException ?? ex.GetBaseException() as PostgresException) is { } pg)
        {
            var constraint = pg.ConstraintName;
            return SafeIdentifier(constraint)
                ? $"PostgreSQL {pg.SqlState} constraint {constraint}"
                : $"PostgreSQL {pg.SqlState}";
        }
        if (ex is FinanceSourceException source && SafeIdentifier(source.ErrorCode))
            return $"Plaid {source.ErrorCode}";
        return ex.GetType().Name;

        static bool SafeIdentifier(string? value) =>
            value is { Length: > 0 and <= 63 }
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    private static List<string> UnknownAccounts(
        List<SourceTransaction> added,
        List<SourceTransaction> modified,
        IReadOnlyList<SourceAccount> accounts
    )
    {
        var known = accounts.Select(a => a.AccountId).ToHashSet();
        return added
            .Concat(modified)
            .Select(t => t.AccountId)
            .Where(id => !known.Contains(id))
            .Distinct()
            .ToList();
    }

    /// <summary>Syncs every active item belonging to a person the caller may read (the sync_finance_item tool).</summary>
    public async Task<List<SyncSummary>> SyncPersonAsync(
        string? person,
        string? institution,
        CancellationToken ct = default
    )
    {
        var (subject, caller) = await access.ResolveAsync(person, "sync_finance_item");
        await using var db = await financeFactory.CreateDbContextAsync(ct);
        var items = await db
            .PlaidItems.AsNoTracking()
            .Where(i =>
                i.SubjectId == subject.Id
                && i.Status != PlaidItem.Disconnected
                && i.Status != PlaidItem.DisconnectPending
            )
            .ToListAsync(ct);
        if (institution is { Length: > 0 })
            items = items
                .Where(i =>
                    i.InstitutionName.Contains(institution, StringComparison.OrdinalIgnoreCase)
                )
                .ToList();
        var results = new List<SyncSummary>();
        // Banks first. A failed sync is reported in its own entry, so one connection never holds up the others or hides their results.
        foreach (var item in items.OrderBy(i => i.Investments))
            try
            {
                results.Add(await SyncAsync(item.Id, ct));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                results.Add(
                    new SyncSummary(
                        item.InstitutionName,
                        0,
                        0,
                        0,
                        "failed",
                        item.Investments,
                        GetSafeSyncFailure(ex, item.Investments)
                    )
                );
            }
        await access.LogReadAsync(caller, subject.Id, "sync_finance_item", results.Count);
        return results;
    }

    /// <summary>
    /// Handles a Plaid webhook. Returns false (and does nothing) when the signature is not Plaid's. A SYNC_UPDATES_AVAILABLE starts a
    /// sync in the background so Plaid's request returns quickly; a login-required error marks the item for reconnecting.
    /// </summary>
    public async Task<bool> HandleWebhookAsync(
        string body,
        string? verificationJwt,
        CancellationToken ct = default
    )
    {
        if (!await verifier.VerifyAsync(verificationJwt, body, ct))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var type = root.TryGetProperty("webhook_type", out var t) ? t.GetString() : null;
            var code = root.TryGetProperty("webhook_code", out var c) ? c.GetString() : null;
            var itemId = root.TryGetProperty("item_id", out var i) ? i.GetString() : null;
            if (itemId is null)
                return true;

            await using var db = await financeFactory.CreateDbContextAsync(ct);
            var item = await db
                .PlaidItems.AsNoTracking()
                .FirstOrDefaultAsync(x => x.ItemId == itemId, ct);
            if (item is null || PlaidItem.BlocksSyncAndReconnect(item.Status))
                return true;

            if (
                (type == "TRANSACTIONS" && code == "SYNC_UPDATES_AVAILABLE")
                || (type == "HOLDINGS" && code == "DEFAULT_UPDATE" && item.Investments)
            )
            {
                var id = item.Id;
                _ = Task.Run(async () =>
                {
                    using var scope = AuditContext.Begin(
                        "plaid-webhook",
                        "remote",
                        Guid.NewGuid().ToString("N")
                    );
                    try
                    {
                        await SyncAsync(id, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        // The webhook is already acknowledged. The failure is on the item (LastError) and PlaidSyncRetryService retries it.
                        Log.Warning(
                            "Webhook-triggered sync failed for item {ItemId}: {Reason}",
                            id,
                            GetSafeSyncFailure(ex, item.Investments)
                        );
                    }
                });
            }
            else if (
                type == "ITEM"
                && (
                    code == "PENDING_EXPIRATION"
                    || code == "PENDING_DISCONNECT"
                    || code == "LOGIN_REPAIRED"
                    || code == "ERROR"
                )
            )
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var current = await db.LockPlaidItemAsync(item.Id, ct);
                if (current is null || PlaidItem.BlocksSyncAndReconnect(current.Status))
                    return true;

                if (code == "LOGIN_REPAIRED")
                {
                    current.Status = PlaidItem.Active;
                    current.LastError = null;
                }
                else
                    current.Status = PlaidItem.NeedsReconnect;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
        }
        catch (JsonException ex)
        {
            Log.Warning("Plaid webhook body was not understood: {Reason}", ex.Message);
        }
        return true;
    }
}
