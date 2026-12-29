namespace Sailfold.Lens.Finance.Interfaces;

/// <summary>A sign-in address for Plaid Link, and when it expires.</summary>
public sealed record LinkTokenResult(string LinkToken, DateTimeOffset Expiration);

/// <summary>What a one-time public token turned into: a durable access token and the linked institution's item id.</summary>
public sealed record ExchangeResult(string AccessToken, string ItemId, string? InstitutionName);

/// <summary>One account under a linked item, as the source reports it right now.</summary>
public sealed record SourceAccount(
    string AccountId,
    string Name,
    string? OfficialName,
    string? Mask,
    string Type,
    string? Subtype,
    decimal? CurrentBalance,
    decimal? AvailableBalance,
    string? IsoCurrencyCode
);

/// <summary>One transaction, in the add/modify/remove shape <c>/transactions/sync</c> reports it.</summary>
public sealed record SourceTransaction(
    string TransactionId,
    string AccountId,
    decimal Amount,
    string? IsoCurrencyCode,
    DateOnly Date,
    DateOnly? AuthorizedDate,
    string? MerchantName,
    string Name,
    string? CategoryPrimary,
    string? CategoryDetailed,
    bool Pending
);

/// <summary>One position as the source reports it. A null value means the source did not supply it.</summary>
/// <param name="AccountId">The source's id of the account holding it.</param>
/// <param name="SecurityId">The source's id of the security.</param>
/// <param name="Name">The security's name.</param>
/// <param name="Ticker">The security's ticker symbol.</param>
/// <param name="SecurityType">The source's security type.</param>
/// <param name="Quantity">Units held.</param>
/// <param name="Price">Price per unit.</param>
/// <param name="PriceAsOf">The date of the price.</param>
/// <param name="MarketValue">Value of the whole position.</param>
/// <param name="IsoCurrencyCode">Currency of the price and value.</param>
public sealed record SourceHolding(
    string AccountId,
    string SecurityId,
    string? Name,
    string? Ticker,
    string? SecurityType,
    decimal? Quantity,
    decimal? Price,
    DateOnly? PriceAsOf,
    decimal? MarketValue,
    string? IsoCurrencyCode
);

/// <summary>A complete current snapshot of an investment item's accounts and positions.</summary>
/// <param name="Accounts">The investment accounts with their latest balances.</param>
/// <param name="Holdings">Every position in those accounts.</param>
public sealed record SourceHoldings(
    IReadOnlyList<SourceAccount> Accounts,
    IReadOnlyList<SourceHolding> Holdings
);

/// <summary>The public key Plaid signs a webhook with (an EC P-256 JWK's coordinates, base64url).</summary>
public sealed record WebhookKey(string X, string Y);

/// <summary>One page of a sync run: added and modified transactions (current as of this page), removed transaction ids, and where to resume.</summary>
public sealed record SyncPage(
    IReadOnlyList<SourceTransaction> Added,
    IReadOnlyList<SourceTransaction> Modified,
    IReadOnlyList<string> RemovedTransactionIds,
    string NextCursor,
    bool HasMore
);

/// <summary>
/// Reads and links bank accounts for one household (ADR-0001: named here as the anticipated Finance Source abstraction,
/// "shaped around Plaid's REST API and token exchange"). One implementation today (<c>PlaidFinanceSource</c>);
/// the seam exists for a second aggregator later, same rationale as <c>IBillSource</c>.
/// </summary>
public interface IFinanceSource
{
    /// <summary>
    /// Starts a Plaid Link session. <paramref name="updateModeAccessToken"/> is set to reconnect an existing, broken Item
    /// (Plaid's "update mode"); null starts a fresh link. <paramref name="investments"/> asks a fresh link for the Investments
    /// product alone instead of Transactions.
    /// </summary>
    Task<LinkTokenResult> CreateLinkTokenAsync(
        string clientUserId,
        string webhookUrl,
        string? updateModeAccessToken,
        bool investments,
        CancellationToken ct
    );

    /// <summary>
    /// The current accounts and positions of an item linked for investments (Plaid's <c>/investments/holdings/get</c>). Never call
    /// it for an item that was not linked for investments: Plaid would add the product to that item.
    /// </summary>
    /// <param name="accessToken">The item's access token.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The complete snapshot.</returns>
    /// <exception cref="FinanceSourceException">The provider refused the request.</exception>
    Task<SourceHoldings> GetHoldingsAsync(string accessToken, CancellationToken ct);

    /// <summary>Exchanges a one-time public token (from Plaid Link's <c>onSuccess</c>) for a durable access token.</summary>
    Task<ExchangeResult> ExchangePublicTokenAsync(string publicToken, CancellationToken ct);

    /// <summary>Lists the accounts behind an access token.</summary>
    /// <param name="accessToken">The Item's Plaid access token.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The accounts the provider reports.</returns>
    Task<IReadOnlyList<SourceAccount>> GetAccountsAsync(string accessToken, CancellationToken ct);

    /// <summary>One page of <c>/transactions/sync</c>; call again with <see cref="SyncPage.NextCursor"/> while <see cref="SyncPage.HasMore"/> is true.</summary>
    Task<SyncPage> SyncTransactionsAsync(string accessToken, string? cursor, CancellationToken ct);

    /// <summary>
    /// Revokes the access token and removes the Item at the provider (Plaid's <c>/item/remove</c>), so the provider stops reading the bank login.
    /// A token the provider no longer knows throws <see cref="FinanceSourceException">FinanceSourceException</see> with
    /// <see cref="FinanceSourceException.ItemNotFound">ItemNotFound</see>.
    /// </summary>
    /// <param name="accessToken">The durable access token to revoke.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <exception cref="FinanceSourceException">The provider refused the removal.</exception>
    Task RemoveItemAsync(string accessToken, CancellationToken ct);

    /// <summary>The key a webhook's signature (<c>Plaid-Verification</c> header) was made with, by the key id in that header.</summary>
    Task<WebhookKey> GetWebhookKeyAsync(string keyId, CancellationToken ct);
}
