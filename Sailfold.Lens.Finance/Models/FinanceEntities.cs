namespace Sailfold.Lens.Finance.Models;

/// <summary>
/// One linked institution login (a Plaid "Item"): the bank or credit union a person signed into through Plaid Link. The
/// access token itself is not stored here: it lives in Secrets Manager and this row holds only that secret's id, the same
/// shape as <c>HealthConnection.RefreshTokenSecretId</c>.
/// </summary>
public class PlaidItem
{
    public const string Active = "active";
    public const string NeedsReconnect = "needs-reconnect";

    /// <summary>The person disconnected this bank: access is revoked and no further syncs run. Accounts and transactions stay as history.</summary>
    public const string Disconnected = "disconnected";

    /// <summary>A confirmed disconnect is in progress or its provider outcome is unknown. Pause all other access to the token.</summary>
    public const string DisconnectPending = "disconnect-pending";

    internal static bool BlocksSyncAndReconnect(string status) =>
        status is Disconnected or DisconnectPending;

    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid HouseholdId { get; set; }
    public Guid SubjectId { get; set; }

    /// <summary>Plaid's own id for this Item.</summary>
    public string ItemId { get; set; } = "";
    public string AccessTokenSecretId { get; set; } = "";
    public string InstitutionName { get; set; } = "";
    public string Status { get; set; } = Active;

    /// <summary>
    /// True for a connection the person opted in to Plaid Investments for. It is synced with <c>/investments/holdings/get</c>
    /// only and is never sent to <c>/transactions/sync</c>, which would add the Transactions product to it.
    /// </summary>
    public bool Investments { get; set; }

    /// <summary>The <c>/transactions/sync</c> cursor; null means no successful sync has run yet.</summary>
    public string? Cursor { get; set; }
    public DateTimeOffset ConnectedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSyncedAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>One account (checking, savings, credit card, ...) under a linked Item, with its latest known balance.</summary>
public class FinanceAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid HouseholdId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid PlaidItemId { get; set; }

    /// <summary>Plaid's own id for this account; stable for the life of the Item.</summary>
    public string PlaidAccountId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? OfficialName { get; set; }
    public string? Mask { get; set; }
    public string Type { get; set; } = "";
    public string? Subtype { get; set; }
    public decimal? CurrentBalance { get; set; }
    public decimal? AvailableBalance { get; set; }
    public string? IsoCurrencyCode { get; set; }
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

    /// <summary>The owning household.</summary>
    public Guid HouseholdId { get; set; }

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
/// One transaction as Plaid reported it. <see cref="Version"/>/<see cref="IsCurrent"/>/<see cref="SupersededAt"/> mirror
/// <c>HealthResource</c>'s pattern (ADR-0010): a Plaid "modified" event adds a new current row rather than overwriting the
/// old one, and a "removed" event marks the current row superseded with no replacement. <see cref="PlaidTransactionId"/> is
/// the dedup key across sync runs.
/// </summary>
public class FinanceTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid HouseholdId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid FinanceAccountId { get; set; }
    public string PlaidTransactionId { get; set; } = "";
    public int Version { get; set; } = 1;
    public bool IsCurrent { get; set; } = true;

    /// <summary>Positive for money out, negative for money in (Plaid's convention).</summary>
    public decimal Amount { get; set; }
    public string? IsoCurrencyCode { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly? AuthorizedDate { get; set; }
    public string? MerchantName { get; set; }
    public string Name { get; set; } = "";
    public string? CategoryPrimary { get; set; }
    public string? CategoryDetailed { get; set; }
    public bool Pending { get; set; }
    public Guid IngestRunId { get; set; }
    public DateTimeOffset IngestedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SupersededAt { get; set; }
}

/// <summary>One <c>/transactions/sync</c> page-loop run against one Item (ADR-0010's ingestion envelope).</summary>
public class IngestRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid HouseholdId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid PlaidItemId { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public string Outcome { get; set; } = "running";
    public int Added { get; set; }
    public int Modified { get; set; }
    public int Removed { get; set; }

    /// <summary>JSON array of warning strings.</summary>
    public string Warnings { get; set; } = "[]";
    public string Actor { get; set; } = "";
}

/// <summary>Append-only audit of finance writes (a database trigger rejects update and delete), same shape as Health's.</summary>
public class FinanceChangeLogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The owning household, supplied by the scoped database session.</summary>
    public Guid HouseholdId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string Action { get; set; } = "";
    public string Kind { get; set; } = "";
    public Guid RecordId { get; set; }
    public Guid? SubjectId { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }
    public string Actor { get; set; } = "local";
    public string Origin { get; set; } = "local";
    public string RequestId { get; set; } = "";
}
