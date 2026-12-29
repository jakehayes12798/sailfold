namespace Sailfold.Lens.Finance.Models;

/// <summary>
/// One linked institution login (a Plaid "Item"): the bank or credit union a person signed into through Plaid Link. The
/// access token itself is not stored here: it lives in Secrets Manager and this row holds only that secret's id, the same
/// shape as <c>HealthConnection.RefreshTokenSecretId</c>.
/// </summary>
public class PlaidItem
{
    /// <summary>The connection works and is synced.</summary>
    public const string Active = "active";
    /// <summary>The person must sign in to the institution again.</summary>
    public const string NeedsReconnect = "needs-reconnect";

    /// <summary>The person disconnected this bank: access is revoked and no further syncs run. Accounts and transactions stay as history.</summary>
    public const string Disconnected = "disconnected";

    /// <summary>A confirmed disconnect is in progress or its provider outcome is unknown. Pause all other access to the token.</summary>
    public const string DisconnectPending = "disconnect-pending";

    internal static bool BlocksSyncAndReconnect(string status) =>
        status is Disconnected or DisconnectPending;

    /// <summary>The record's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person the connection belongs to.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Plaid's own id for this Item.</summary>
    public string ItemId { get; set; } = "";
    /// <summary>The Secrets Manager id of the access token; the token itself is not stored here.</summary>
    public string AccessTokenSecretId { get; set; } = "";
    /// <summary>The bank or brokerage's name.</summary>
    public string InstitutionName { get; set; } = "";
    /// <summary>The connection's status.</summary>
    public string Status { get; set; } = Active;

    /// <summary>
    /// True for a connection the person opted in to Plaid Investments for. It is synced with <c>/investments/holdings/get</c>
    /// only and is never sent to <c>/transactions/sync</c>, which would add the Transactions product to it.
    /// </summary>
    public bool Investments { get; set; }

    /// <summary>The <c>/transactions/sync</c> cursor; null means no successful sync has run yet.</summary>
    public string? Cursor { get; set; }
    /// <summary>When the connection was made.</summary>
    public DateTimeOffset ConnectedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the last successful sync finished.</summary>
    public DateTimeOffset? LastSyncedAt { get; set; }
    /// <summary>Why the last sync or disconnect failed, or null after a success.</summary>
    public string? LastError { get; set; }
}

/// <summary>One account (checking, savings, credit card, ...) under a linked Item, with its latest known balance.</summary>
public class FinanceAccount
{
    /// <summary>The account's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person the account belongs to.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The connection the account came from.</summary>
    public Guid PlaidItemId { get; set; }

    /// <summary>Plaid's own id for this account; stable for the life of the Item.</summary>
    public string PlaidAccountId { get; set; } = "";
    /// <summary>The account's name.</summary>
    public string Name { get; set; } = "";
    /// <summary>The institution's official name for the account.</summary>
    public string? OfficialName { get; set; }
    /// <summary>The last few characters of the account number, as Plaid masks it.</summary>
    public string? Mask { get; set; }
    /// <summary>Plaid's account type.</summary>
    public string Type { get; set; } = "";
    /// <summary>Plaid's account subtype.</summary>
    public string? Subtype { get; set; }
    /// <summary>The current balance.</summary>
    public decimal? CurrentBalance { get; set; }
    /// <summary>The balance available to spend.</summary>
    public decimal? AvailableBalance { get; set; }
    /// <summary>The ISO currency code of the balances.</summary>
    public string? IsoCurrencyCode { get; set; }
    /// <summary>When the account was last updated.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// One position (a security held in an investment account) from the last successful holdings snapshot. A position that a
/// later snapshot no longer reports keeps its row with <see cref="RemovedAt">RemovedAt</see> set, so nothing is deleted.
/// A null value means Plaid did not supply it.
/// </summary>
public class InvestmentHolding
{
    /// <summary>Row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();


    /// <summary>The person whose account holds the position.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>The <see cref="FinanceAccount">FinanceAccount</see> holding the position.</summary>
    public Guid FinanceAccountId { get; set; }

    /// <summary>Plaid's id for the security; with the account it identifies the position across syncs.</summary>
    public string PlaidSecurityId { get; set; } = "";

    /// <summary>The security's name.</summary>
    public string? Name { get; set; }

    /// <summary>The security's ticker symbol.</summary>
    public string? Ticker { get; set; }

    /// <summary>Plaid's security type, for example <c>etf</c> or <c>cash</c>.</summary>
    public string? SecurityType { get; set; }

    /// <summary>Units held.</summary>
    public decimal? Quantity { get; set; }

    /// <summary>The institution's price per unit.</summary>
    public decimal? Price { get; set; }

    /// <summary>The date of <see cref="Price">Price</see>.</summary>
    public DateOnly? PriceAsOf { get; set; }

    /// <summary>The institution's value of the whole position.</summary>
    public decimal? MarketValue { get; set; }

    /// <summary>The currency of <see cref="Price">Price</see> and <see cref="MarketValue">MarketValue</see>.</summary>
    public string? IsoCurrencyCode { get; set; }

    /// <summary>When the position was last added or changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When a successful snapshot stopped reporting the position; null while it is held.</summary>
    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>
/// One transaction as Plaid reported it. <see cref="Version">Version</see>/<see cref="IsCurrent">IsCurrent</see>/<see cref="SupersededAt">SupersededAt</see> mirror
/// <c>HealthResource</c>'s pattern (ADR-0010): a Plaid "modified" event adds a new current row rather than overwriting the
/// old one, and a "removed" event marks the current row superseded with no replacement. <see cref="PlaidTransactionId">PlaidTransactionId</see> is
/// the dedup key across sync runs.
/// </summary>
public class FinanceTransaction
{
    /// <summary>The row's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person the transaction belongs to.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The account the transaction is on.</summary>
    public Guid FinanceAccountId { get; set; }
    /// <summary>Plaid's id for the transaction.</summary>
    public string PlaidTransactionId { get; set; } = "";
    /// <summary>The version number, starting at 1.</summary>
    public int Version { get; set; } = 1;
    /// <summary>Whether this is the current version.</summary>
    public bool IsCurrent { get; set; } = true;

    /// <summary>Positive for money out, negative for money in (Plaid's convention).</summary>
    public decimal Amount { get; set; }
    /// <summary>The ISO currency code of the amount.</summary>
    public string? IsoCurrencyCode { get; set; }
    /// <summary>The date of the transaction.</summary>
    public DateOnly Date { get; set; }
    /// <summary>The date it was authorized, when reported.</summary>
    public DateOnly? AuthorizedDate { get; set; }
    /// <summary>The merchant's name, when reported.</summary>
    public string? MerchantName { get; set; }
    /// <summary>The description Plaid reported.</summary>
    public string Name { get; set; } = "";
    /// <summary>Plaid's primary category.</summary>
    public string? CategoryPrimary { get; set; }
    /// <summary>Plaid's detailed category.</summary>
    public string? CategoryDetailed { get; set; }
    /// <summary>Whether the transaction has not posted yet.</summary>
    public bool Pending { get; set; }
    /// <summary>The sync run that stored this version.</summary>
    public Guid IngestRunId { get; set; }
    /// <summary>When this version was stored.</summary>
    public DateTimeOffset IngestedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When this version was replaced or removed, or null while it is current.</summary>
    public DateTimeOffset? SupersededAt { get; set; }
}

/// <summary>One <c>/transactions/sync</c> page-loop run against one Item (ADR-0010's ingestion envelope).</summary>
public class IngestRun
{
    /// <summary>The run's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person whose connection was synced.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The connection that was synced.</summary>
    public Guid PlaidItemId { get; set; }
    /// <summary>When the run started.</summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the run ended, or null while it is running.</summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>The result of the run.</summary>
    public string Outcome { get; set; } = "running";
    /// <summary>Transactions added.</summary>
    public int Added { get; set; }
    /// <summary>Transactions changed.</summary>
    public int Modified { get; set; }
    /// <summary>Transactions removed.</summary>
    public int Removed { get; set; }

    /// <summary>JSON array of warning strings.</summary>
    public string Warnings { get; set; } = "[]";
    /// <summary>The login or process that started the run.</summary>
    public string Actor { get; set; } = "";
}

/// <summary>Append-only audit of finance writes (a database trigger rejects update and delete), same shape as Health's.</summary>
public class FinanceChangeLogEntry
{
    /// <summary>The entry's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>When the change happened.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>What was done.</summary>
    public string Action { get; set; } = "";
    /// <summary>The kind of record that changed.</summary>
    public string Kind { get; set; } = "";
    /// <summary>The record that changed.</summary>
    public Guid RecordId { get; set; }
    /// <summary>The person the record is about, when known.</summary>
    public Guid? SubjectId { get; set; }
    /// <summary>The record before the change.</summary>
    public string? Before { get; set; }
    /// <summary>The record after the change.</summary>
    public string? After { get; set; }
    /// <summary>The login or process that made the change.</summary>
    public string Actor { get; set; } = "local";
    /// <summary>The surface the request came through.</summary>
    public string Origin { get; set; } = "local";
    /// <summary>Correlates the entries written for one request.</summary>
    public string RequestId { get; set; } = "";
}
