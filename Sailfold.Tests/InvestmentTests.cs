using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Going.Plaid;
using Sailfold.Core.Tools;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Investment accounts and holdings (Plaid Investments): opt-in linking, repeat syncs, missing values, failures and access. Fixtures are synthetic.</summary>
public sealed class InvestmentTests(DbFixture fx) : IClassFixture<DbFixture>, IDisposable
{
    private readonly PlaidLinkOptions? _options = !string.IsNullOrWhiteSpace(
        System.Environment.GetEnvironmentVariable(DbFactAttribute.Variable)
    )
        ? fx.Get<PlaidLinkOptions>()
        : null;

    /// <summary>Puts the shared options back to the default so other tests see Investments off.</summary>
    public void Dispose()
    {
        if (_options is not null)
            _options.InvestmentsEnabled = false;
    }

    private static readonly LinkedAccountInfo Brokerage = new(
        "Brokerage",
        "4242",
        "investment",
        "brokerage"
    );

    private static SourceAccount Account(
        string id,
        decimal? balance = 1500m,
        string type = "Investment"
    ) => new(id, "Brokerage", null, "4242", type, "Brokerage", balance, null, "USD");

    private static SourceHolding Position(
        string account,
        string security = "sec-1",
        decimal? quantity = 10m,
        decimal? value = 1000m,
        string? name = "Synthetic Index Fund",
        string? ticker = "SYNX"
    ) =>
        new(
            account,
            security,
            name,
            ticker,
            "etf",
            quantity,
            100m,
            new DateOnly(2026, 12, 1),
            value,
            "USD"
        );

    private FakeFinanceSource Reset(params SourceAccount[] accounts)
    {
        var source = fx.Get<FakeFinanceSource>();
        source.Reset(accounts);
        return source;
    }

    private async Task<PlaidCallbackResult> Link(string login, bool investments, string bank)
    {
        var plaid = fx.Get<PlaidWebLink>();
        string url;
        using (DbFixture.As(login))
            (url, _, _) = await plaid.StartAsync("me", null, investments: investments);
        var state = url[(url.IndexOf("state=", StringComparison.Ordinal) + 6)..];
        return await plaid.CompleteAsync(state, "public-sandbox-token", bank, [Brokerage]);
    }

    private async Task<(string Login, Guid Person, Guid Item, string Account)> Linked()
    {
        var person = fx.NewPerson("Investor");
        var account = "inv-" + Guid.NewGuid().ToString("N")[..10];
        fx.Get<PlaidLinkOptions>().InvestmentsEnabled = true;
        Reset(Account(account)).Holdings.Add(Position(account));
        var result = await Link(person.Login, true, "Synthetic Brokerage");
        Assert.Equal(PlaidCallbackKind.Connected, result.Kind);
        await using var db = fx.Finance();
        var item = await db.PlaidItems.SingleAsync(i => i.SubjectId == person.Id);
        return (person.Login, person.Id, item.Id, account);
    }

    /// <summary>A refusal of Sailfold's own during an investment sync is kept, not replaced by a holdings description.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task An_investment_sync_keeps_the_cause_of_our_own_refusal()
    {
        var (_, _, item, account) = await Linked();
        var source = Reset(Account(account));
        source.HoldingsFailure = new ToolException("Synthetic refusal. Try the synthetic next step.");
        try
        {
            using (DbFixture.As("local"))
                await Assert.ThrowsAsync<ToolException>(() => fx.Get<PlaidWebLink>().SyncAsync(item));
        }
        finally
        {
            source.Reset();
        }

        await using var db = fx.Finance();
        var error = (await db.PlaidItems.SingleAsync(i => i.Id == item)).LastError;
        Assert.Contains("Synthetic refusal. Try the synthetic next step.", error);
        Assert.Contains("in the Gateway log", error);
    }

    private async Task<JsonElement> Tool(string login, string? person = null)
    {
        using var scope = DbFixture.As(login);
        var json = await fx.Get<FinanceTools>().ListInvestmentHoldings(person);
        return JsonDocument.Parse(json).RootElement;
    }

    [DbFact]
    public async Task Linking_investments_is_refused_while_the_server_has_it_off()
    {
        var person = fx.NewPerson();
        var source = Reset();
        using var scope = DbFixture.As(person.Login);

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            fx.Get<PlaidWebLink>().StartAsync("me", null, investments: true)
        );

        Assert.Contains("InvestmentsEnabled", error.Message);
        Assert.Empty(source.InvestmentLinks);
    }

    [DbFact]
    public async Task A_reconnect_cannot_add_investments()
    {
        var person = fx.NewPerson();
        fx.Get<PlaidLinkOptions>().InvestmentsEnabled = true;
        using var scope = DbFixture.As(person.Login);

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            fx.Get<PlaidWebLink>().StartAsync("me", "item-x", investments: true)
        );

        Assert.Contains("reconnect cannot add investments", error.Message);
    }

    [DbFact]
    public async Task A_bank_link_is_unchanged_and_never_asks_for_holdings()
    {
        var person = fx.NewPerson();
        fx.Get<PlaidLinkOptions>().InvestmentsEnabled = true;
        var source = Reset(Account("dep-" + Guid.NewGuid().ToString("N")[..10], 50m, "Depository"));
        source.Pages.Enqueue(new SyncPage([], [], [], "cursor-1", false));

        var result = await Link(person.Login, false, "Synthetic Bank");

        Assert.Equal(PlaidCallbackKind.Connected, result.Kind);
        Assert.Equal([false], source.InvestmentLinks);
        Assert.Equal(0, source.HoldingsCalls);
        await using var db = fx.Finance();
        var item = await db.PlaidItems.SingleAsync(i => i.SubjectId == person.Id);
        Assert.False(item.Investments);
        Assert.Equal("cursor-1", item.Cursor);
    }

    [DbFact]
    public async Task An_investment_link_syncs_balances_and_holdings_only_and_repeats_add_nothing()
    {
        var linked = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        Assert.Equal([true], source.InvestmentLinks);

        var again = await fx.Get<PlaidWebLink>().SyncAsync(linked.Item);

        Assert.Equal((0, 0, 0), (again.Added, again.Modified, again.Removed));
        Assert.Equal(0, source.Calls); // never /transactions/sync
        await using var db = fx.Finance();
        var holding = await db.Holdings.SingleAsync(h => h.SubjectId == linked.Person);
        Assert.Equal((10m, 1000m, "SYNX"), (holding.Quantity, holding.MarketValue, holding.Ticker));
        Assert.Equal(
            1,
            await db.ChangeLog.CountAsync(c => c.SubjectId == linked.Person && c.Kind == "holding")
        );
        Assert.Null((await db.PlaidItems.SingleAsync(i => i.Id == linked.Item)).Cursor);
    }

    [DbFact]
    public async Task A_later_snapshot_updates_removes_and_restores_positions_without_duplicates()
    {
        var linked = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var sync = fx.Get<PlaidWebLink>();
        source.Holdings.Clear();
        // Two lots of one security are one position.
        source.Holdings.Add(Position(linked.Account, "sec-2", 1m, 5m));
        source.Holdings.Add(Position(linked.Account, "sec-2", 2m, 10m));

        var changed = await sync.SyncAsync(linked.Item);
        source.Holdings.Add(Position(linked.Account));
        var restored = await sync.SyncAsync(linked.Item);

        Assert.Equal((1, 0, 1), (changed.Added, changed.Modified, changed.Removed));
        Assert.Equal((0, 1, 0), (restored.Added, restored.Modified, restored.Removed));
        await using var db = fx.Finance();
        var rows = await db.Holdings.Where(h => h.SubjectId == linked.Person).ToListAsync();
        Assert.Equal(2, rows.Count);
        var lots = rows.Single(h => h.PlaidSecurityId == "sec-2");
        Assert.Equal((3m, 15m), (lots.Quantity, lots.MarketValue));
        Assert.All(rows, h => Assert.Null(h.RemovedAt));
    }

    [DbFact]
    public async Task Missing_values_read_as_unavailable()
    {
        var linked = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        source.Accounts[0] = Account(linked.Account, balance: null);
        source.Holdings[0] = Position(
            linked.Account,
            quantity: null,
            value: null,
            name: null,
            ticker: null
        );
        await fx.Get<PlaidWebLink>().SyncAsync(linked.Item);

        var account = (await Tool(linked.Login)).GetProperty("accounts")[0];

        Assert.Equal("unavailable", account.GetProperty("balance").GetString());
        var holding = account.GetProperty("holdings")[0];
        foreach (var field in new[] { "security", "ticker", "quantity", "marketValue" })
            Assert.Equal("unavailable", holding.GetProperty(field).GetString());
    }

    [DbFact]
    public async Task A_failed_sync_keeps_the_snapshot_and_says_when_it_synced_and_what_to_do()
    {
        var linked = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        source.HoldingsFailure = new FinanceSourceException("PRODUCT_NOT_READY", "not ready");

        using (DbFixture.As(linked.Login))
        {
            var synced = await fx.Get<FinanceTools>().SyncFinanceItem();
            var entry = JsonDocument.Parse(synced).RootElement.GetProperty("synced")[0];
            Assert.Equal("failed", entry.GetProperty("status").GetString());
            Assert.Contains("PRODUCT_NOT_READY", entry.GetProperty("error").GetString());
        }
        var account = (await Tool(linked.Login)).GetProperty("accounts")[0];

        Assert.Equal(
            1000m,
            account.GetProperty("holdings")[0].GetProperty("marketValue").GetDecimal()
        );
        Assert.NotEqual("unavailable", account.GetProperty("lastSuccessfulSync").GetString());
        Assert.Contains(
            "last successful snapshot is kept",
            account.GetProperty("problem").GetString()
        );
        Assert.Contains("sync_finance_item", account.GetProperty("nextStep").GetString());
    }

    [DbFact]
    public async Task A_failing_investment_connection_does_not_stop_a_bank_from_syncing()
    {
        var linked = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        source.Accounts[0] = Account("dep-" + Guid.NewGuid().ToString("N")[..10], 5m, "Depository");
        source.Pages.Enqueue(new SyncPage([], [], [], "bank-1", false));
        Assert.Equal(
            PlaidCallbackKind.Connected,
            (await Link(linked.Login, false, "Synthetic Bank")).Kind
        );
        source.Pages.Enqueue(new SyncPage([], [], [], "bank-2", false));
        source.HoldingsFailure = new FinanceSourceException("INTERNAL_SERVER_ERROR", "down");

        using var scope = DbFixture.As(linked.Login);
        var results = await fx.Get<PlaidWebLink>().SyncPersonAsync("me", null);

        Assert.Equal([false, true], results.Select(r => r.Investments));
        Assert.Equal(PlaidItem.Active, results[0].Status);
        Assert.Equal("failed", results[1].Status);
    }

    /// <summary>A sync where one bank fails still reports the other bank and a failure reference without provider detail.</summary>
    [DbFact]
    public async Task A_failing_bank_does_not_stop_the_other_banks_or_hide_their_results()
    {
        var person = fx.NewPerson("Investor");
        using var scope = DbFixture.As(person.Login);
        var source = Reset();
        foreach (var bank in new[] { "First Synthetic Bank", "Second Synthetic Bank" })
        {
            source.Accounts.Clear();
            source.Accounts.Add(Account("dep-" + Guid.NewGuid().ToString("N")[..10], 5m, "Depository"));
            source.Pages.Enqueue(new SyncPage([], [], [], "linked", false));
            Assert.Equal(PlaidCallbackKind.Connected, (await Link(person.Login, false, bank)).Kind);
        }
        source.Pages.Enqueue(new SyncPage([], [], [], "synced", false));
        source.FailOnCall = source.Calls + 1;
        source.FailOnCallWith = new FinanceSourceException("INTERNAL_SERVER_ERROR", "synthetic-sensitive");

        var synced = await fx.Get<FinanceTools>().SyncFinanceItem();

        var entries = JsonDocument.Parse(synced).RootElement.GetProperty("synced").EnumerateArray().ToList();
        Assert.Equal(
            ["active", "failed"],
            entries.Select(e => e.GetProperty("status").GetString()!.ToLowerInvariant()).Order()
        );
        var failed = entries.Single(e => e.GetProperty("status").GetString() == "failed");
        Assert.Equal("bank", failed.GetProperty("kind").GetString());
        Assert.Contains("Reference ", failed.GetProperty("error").GetString());
        Assert.DoesNotContain("synthetic-sensitive", synced);
    }

    /// <summary>A sync that fails before the attempt begins is logged under the reference the caller is given.</summary>
    [DbFact]
    public async Task A_sync_that_cannot_start_is_logged_under_the_returned_reference()
    {
        var linked = await Linked();
        using var scope = DbFixture.As(linked.Login);
        // The first context lists the person's items; the second is the sync's own, opened before its attempt is recorded.
        var factory = new FailingContextFactory(
            fx.Get<IDbContextFactory<FinanceDbContext>>(),
            failOnCall: 2
        );
        var link = ActivatorUtilities.CreateInstance<PlaidWebLink>(fx.Services!, factory);
        var log = new RecordingSink();
        var previous = Serilog.Log.Logger;
        Serilog.Log.Logger = new Serilog.LoggerConfiguration().WriteTo.Sink(log).CreateLogger();
        SyncSummary result;
        try
        {
            result = Assert.Single(await link.SyncPersonAsync("me", null));
        }
        finally
        {
            Serilog.Log.Logger = previous;
        }

        Assert.Equal("failed", result.Status);
        Assert.StartsWith("Holdings sync could not start (InvalidOperationException).", result.Error);
        Assert.DoesNotContain("synthetic-outage", result.Error);
        var reference = Regex.Match(result.Error!, "Reference ([0-9a-f-]{36})").Groups[1].Value;
        var logged = Assert.Single(log.Events, e => e.RenderMessage().Contains(reference));
        Assert.Equal("synthetic-outage", logged.Exception?.Message);
    }

    private sealed class FailingContextFactory(
        IDbContextFactory<FinanceDbContext> inner,
        int failOnCall
    ) : IDbContextFactory<FinanceDbContext>
    {
        private int _calls;

        public FinanceDbContext CreateDbContext() =>
            ++_calls == failOnCall
                ? throw new InvalidOperationException("synthetic-outage")
                : inner.CreateDbContext();
    }

    private sealed class RecordingSink : Serilog.Core.ILogEventSink
    {
        public System.Collections.Concurrent.ConcurrentQueue<Serilog.Events.LogEvent> Events { get; } =
            new();

        public void Emit(Serilog.Events.LogEvent logEvent) => Events.Enqueue(logEvent);
    }

    [DbFact]
    public async Task Turning_investments_off_stops_holdings_requests_and_keeps_the_snapshot()
    {
        var linked = await Linked();
        var source = fx.Get<FakeFinanceSource>();
        var calls = source.HoldingsCalls;
        fx.Get<PlaidLinkOptions>().InvestmentsEnabled = false;

        var result = await fx.Get<PlaidWebLink>().SyncAsync(linked.Item);

        Assert.Equal(SyncSummary.InvestmentsDisabled, result.Status);
        Assert.Equal(calls, source.HoldingsCalls);
        var account = (await Tool(linked.Login)).GetProperty("accounts")[0];
        Assert.Equal(1, account.GetProperty("holdings").GetArrayLength());
        Assert.Contains("turned off", account.GetProperty("nextStep").GetString());
    }

    [DbFact]
    public async Task A_stranger_cannot_read_holdings()
    {
        var linked = await Linked();
        var stranger = fx.NewPerson("Stranger");

        var error = await Assert.ThrowsAsync<McpException>(() =>
            Tool(stranger.Login, linked.Person.ToString())
        );

        Assert.Contains("not available", error.Message);
        Assert.Empty((await Tool(stranger.Login)).GetProperty("accounts").EnumerateArray());
    }

    [Fact]
    public async Task Plaid_is_asked_for_investments_only_and_sandbox_holdings_map_to_the_source_shape()
    {
        var plaid = new ScriptedPlaid();
        var source = new PlaidFinanceSource(
            new Lazy<PlaidClient>(() =>
                new PlaidClient(
                    Going.Plaid.Environment.Sandbox,
                    secret: "synthetic",
                    clientId: "synthetic",
                    httpClientFactory: plaid
                )
            )
        );

        await source.CreateLinkTokenAsync("person", "https://x.test/hook", null, true, default);
        var snapshot = await source.GetHoldingsAsync("access-sandbox-synthetic", default);

        Assert.Equal(["/link/token/create", "/investments/holdings/get"], plaid.Paths);
        var products = JsonDocument.Parse(plaid.Bodies[0]).RootElement.GetProperty("products");
        Assert.Equal(["investments"], products.EnumerateArray().Select(p => p.GetString()));
        var account = Assert.Single(snapshot.Accounts);
        Assert.Equal(("Investment", 1500.25m), (account.Type, account.CurrentBalance));
        Assert.Equal("SYNX", snapshot.Holdings[0].Ticker);
        Assert.Equal(new DateOnly(2026, 12, 1), snapshot.Holdings[0].PriceAsOf);
        Assert.Equal(1500.25m, snapshot.Holdings[0].MarketValue);
        // A position whose security Plaid did not list keeps its figures and has no name.
        Assert.Null(snapshot.Holdings[1].Name);
    }

    /// <summary>A new transactions link asks for 730 days of history, and an update link does not send the option.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task A_new_transactions_link_asks_for_730_days_and_an_update_link_does_not()
    {
        var plaid = new ScriptedPlaid();
        var source = new PlaidFinanceSource(
            new Lazy<PlaidClient>(() =>
                new PlaidClient(Going.Plaid.Environment.Sandbox, secret: "synthetic", clientId: "synthetic", httpClientFactory: plaid)
            )
        );

        await source.CreateLinkTokenAsync("person", "https://x.test/hook", null, false, default);
        await source.CreateLinkTokenAsync("person", "https://x.test/hook", "access-sandbox-synthetic", false, default);

        var added = JsonDocument.Parse(plaid.Bodies[0]).RootElement;
        Assert.Equal(730, added.GetProperty("transactions").GetProperty("days_requested").GetInt32());
        var update = JsonDocument.Parse(plaid.Bodies[1]).RootElement;
        Assert.False(update.TryGetProperty("transactions", out var sent) && sent.ValueKind != JsonValueKind.Null);
    }

    /// <summary>Answers Plaid requests with synthetic Sandbox-shaped JSON; nothing leaves the process.</summary>
    private sealed class ScriptedPlaid : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Paths { get; } = [];
        public List<string> Bodies { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var json =
                path == "/link/token/create"
                    ? """{"link_token":"link-sandbox-synthetic","expiration":"2026-12-22T12:00:00Z","request_id":"r"}"""
                    : """
                        {"accounts":[{"account_id":"a1","name":"Brokerage","mask":"4242","type":"investment","subtype":"brokerage",
                          "balances":{"current":1500.25,"available":null,"iso_currency_code":"USD","limit":null}}],
                         "holdings":[
                          {"account_id":"a1","security_id":"s1","quantity":15.0025,"institution_price":100,"institution_value":1500.25,
                           "institution_price_as_of":"2026-12-01","cost_basis":null,"iso_currency_code":"USD"},
                          {"account_id":"a1","security_id":"s2","quantity":1,"institution_price":1,"institution_value":1,"iso_currency_code":"USD"}],
                         "securities":[{"security_id":"s1","name":"Synthetic Index Fund","ticker_symbol":"SYNX","type":"etf"}],
                         "request_id":"r"}
                        """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
