using Going.Plaid;
using Going.Plaid.Accounts;
using Going.Plaid.Entity;
using Going.Plaid.Investments;
using Going.Plaid.Item;
using Going.Plaid.Link;
using Going.Plaid.Transactions;
using Going.Plaid.WebhookVerificationKey;
using Sailfold.Lens.Finance.Interfaces;

namespace Sailfold.Lens.Finance.Services;

/// <summary>The one implementation of <see cref="IFinanceSource">IFinanceSource</see> today: Plaid's REST API via the <c>Going.Plaid</c> client.</summary>
public sealed class PlaidFinanceSource(Lazy<PlaidClient> lazyClient) : IFinanceSource
{
    private PlaidClient client => lazyClient.Value;

    /// <inheritdoc/>
    public async Task<WebhookKey> GetWebhookKeyAsync(string keyId, CancellationToken ct)
    {
        var response = Ensure(
            await client.WebhookVerificationKeyGetAsync(
                new WebhookVerificationKeyGetRequest { KeyId = keyId }
            )
        );
        return new WebhookKey(response.Key.X, response.Key.Y);
    }

    /// <inheritdoc/>
    public async Task<LinkTokenResult> CreateLinkTokenAsync(
        string clientUserId,
        string webhookUrl,
        string? updateModeAccessToken,
        bool investments,
        CancellationToken ct
    )
    {
        var request = new LinkTokenCreateRequest
        {
            ClientName = "Sailfold",
            Language = Language.English,
            CountryCodes = [CountryCode.Us],
            Webhook = webhookUrl,
            User = new LinkTokenCreateRequestUser { ClientUserId = clientUserId },
        };
        if (updateModeAccessToken is { Length: > 0 })
            request.AccessToken = updateModeAccessToken;
        else
        {
            request.Products = [investments ? Products.Investments : Products.Transactions];
            // Plaid fixes the history length when the Item is created, and returns 90 days unless asked for more.
            if (!investments)
                request.Transactions = new LinkTokenTransactions { DaysRequested = 730 };
        }

        var response = Ensure(await client.LinkTokenCreateAsync(request));
        return new LinkTokenResult(response.LinkToken);
    }

    /// <inheritdoc/>
    public async Task<ExchangeResult> ExchangePublicTokenAsync(
        string publicToken,
        CancellationToken ct
    )
    {
        var response = Ensure(
            await client.ItemPublicTokenExchangeAsync(
                new ItemPublicTokenExchangeRequest { PublicToken = publicToken }
            )
        );
        return new ExchangeResult(response.AccessToken, response.ItemId);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SourceAccount>> GetAccountsAsync(
        string accessToken,
        CancellationToken ct
    )
    {
        var response = Ensure(
            await client.AccountsGetAsync(new AccountsGetRequest { AccessToken = accessToken })
        );
        return response
            .Accounts.Select(a => new SourceAccount(
                a.AccountId,
                a.Name,
                a.OfficialName,
                a.Mask,
                a.Type.ToString(),
                a.Subtype?.ToString(),
                a.Balances.Current,
                a.Balances.Available,
                a.Balances.IsoCurrencyCode
            ))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<SourceHoldings> GetHoldingsAsync(string accessToken, CancellationToken ct)
    {
        var response = Ensure(
            await client.InvestmentsHoldingsGetAsync(
                new InvestmentsHoldingsGetRequest { AccessToken = accessToken }
            )
        );
        var securities = response.Securities.ToDictionary(x => x.SecurityId!);
        return new SourceHoldings(
            response
                .Accounts.Select(a => new SourceAccount(
                    a.AccountId,
                    a.Name,
                    a.OfficialName,
                    a.Mask,
                    a.Type.ToString(),
                    a.Subtype?.ToString(),
                    a.Balances.Current,
                    a.Balances.Available,
                    a.Balances.IsoCurrencyCode
                ))
                .ToList(),
            response
                .Holdings.Select(h =>
                {
                    var security = securities.GetValueOrDefault(h.SecurityId!);
                    return new SourceHolding(
                        h.AccountId!,
                        h.SecurityId!,
                        security?.Name,
                        security?.TickerSymbol,
                        security?.Type,
                        h.Quantity,
                        h.InstitutionPrice,
                        h.InstitutionPriceAsOf,
                        h.InstitutionValue,
                        h.IsoCurrencyCode ?? h.UnofficialCurrencyCode
                    );
                })
                .ToList()
        );
    }

    /// <inheritdoc />
    public async Task RemoveItemAsync(string accessToken, CancellationToken ct) =>
        Ensure(await client.ItemRemoveAsync(new ItemRemoveRequest { AccessToken = accessToken }));

    /// <inheritdoc/>
    public async Task<SyncPage> SyncTransactionsAsync(
        string accessToken,
        string? cursor,
        CancellationToken ct
    )
    {
        var response = Ensure(
            await client.TransactionsSyncAsync(
                new TransactionsSyncRequest { AccessToken = accessToken, Cursor = cursor }
            )
        );
        return new SyncPage(
            response.Added.Select(ToSourceTransaction).ToList(),
            response.Modified.Select(ToSourceTransaction).ToList(),
            response.Removed.Select(r => r.TransactionId).ToList(),
            response.NextCursor,
            response.HasMore
        );
    }

    /// <summary>
    /// Going.Plaid does not throw when Plaid answers with an error: it returns a response whose <c>Error</c> is set and whose payload
    /// fields are empty. Every call goes through here so an error becomes a <see cref="FinanceSourceException">FinanceSourceException</see>
    /// carrying Plaid's code, instead of an empty result or a null-reference further on.
    /// </summary>
    private static T Ensure<T>(T response)
        where T : ResponseBase
    {
        if (response.IsSuccessStatusCode && response.Error is null)
            return response;
        var code = response.Error?.ErrorCode is { Length: > 0 } c
            ? c
            : $"HTTP_{(int)response.StatusCode}";
        throw new FinanceSourceException(
            code,
            $"Plaid returned {code}"
                + (
                    response.Error?.ErrorMessage is { Length: > 0 } m
                        ? $": {m}"
                        : $" (HTTP {(int)response.StatusCode})"
                )
        );
    }

    // Plaid always sets these for a real (non-malformed) transaction; the library's types are nullable defensively.
    private static SourceTransaction ToSourceTransaction(Transaction t) =>
        new(
            t.TransactionId!,
            t.AccountId!,
            t.Amount ?? 0m,
            t.IsoCurrencyCode,
            t.Date!.Value,
            t.AuthorizedDate,
#pragma warning disable CS0612 // Name is Plaid's legacy raw description, kept as a fallback when merchant_name is absent.
            t.MerchantName,
            t.MerchantName ?? t.Name ?? "",
#pragma warning restore CS0612
            t.PersonalFinanceCategory?.Primary,
            t.PersonalFinanceCategory?.Detailed,
            t.Pending ?? false
        );
}
