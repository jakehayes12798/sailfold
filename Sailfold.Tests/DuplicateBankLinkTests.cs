using Sailfold.Core.Tools;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using Going.Plaid.Entity;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Which offered accounts count as already saved. Fixtures are synthetic.</summary>
public sealed class DuplicateBankLinkMatchTests
{
    private static FinanceAccount Saved(
        string? mask = "0000",
        string subtype = "Checking",
        string name = "Everyday"
    ) =>
        new()
        {
            Name = name,
            Mask = mask,
            Type = "Depository",
            Subtype = subtype,
        };

    [Theory]
    [InlineData("0000", "checking", "Other name", true)]
    [InlineData("1111", "checking", "Everyday", false)]
    [InlineData("0000", "savings", "Everyday", false)]
    [InlineData(null, "checking", " EVERYDAY ", true)]
    [InlineData(null, "checking", "Vacation", false)]
    public void Accounts_match_by_kind_and_mask_or_name(
        string? mask,
        string subtype,
        string name,
        bool same
    ) =>
        Assert.Equal(
            same,
            DuplicateBankLink.IsSameAccount(Saved(), new(name, mask, "depository", subtype))
        );

    [Fact]
    public void A_saved_account_without_a_mask_is_compared_by_name() =>
        Assert.True(
            DuplicateBankLink.IsSameAccount(
                Saved(mask: null),
                new("everyday", "0000", "depository", "checking")
            )
        );

    /// <summary>Stored values are the Plaid library's enum names; Link reports Plaid's wire names. Every subtype must still match.</summary>
    [Fact]
    public void Every_plaid_account_subtype_matches_its_wire_name()
    {
        var names = Enum.GetValues<AccountSubtype>()
            .Select(value =>
            {
                var field = typeof(AccountSubtype).GetField(value.ToString())!;
                var wire = field.GetCustomAttribute<EnumMemberAttribute>()?.Value
                    ?? field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name;
                return (Stored: value.ToString(), Wire: wire);
            })
            .Where(n => n.Wire is not null)
            .ToList();

        Assert.Contains(names, n => n.Wire == "money market");
        Assert.DoesNotContain(
            names,
            n =>
                !DuplicateBankLink.IsSameAccount(
                    Saved(subtype: n.Stored),
                    new("Everyday", "0000", "depository", n.Wire)
                )
        );
    }
}

/// <summary>Linking a bank that is already linked changes nothing: no token exchange, secret or row.</summary>
public sealed class DuplicateBankLinkTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly LinkedAccountInfo Checking = new(
        "Checking",
        "0000",
        "depository",
        "checking"
    );
    private static readonly LinkedAccountInfo Savings = new(
        "Savings",
        "1111",
        "depository",
        "savings"
    );

    private static SourceAccount FromSource(LinkedAccountInfo a) =>
        new(
            "acc-" + Guid.NewGuid().ToString("N")[..10],
            a.Name!,
            null,
            a.Mask,
            "Depository",
            a.Subtype == "savings" ? "Savings" : "Checking",
            100m,
            90m,
            "USD"
        );

    private async Task<PlaidCallbackResult> Link(
        string login,
        string bank,
        params LinkedAccountInfo[] accounts
    )
    {
        var source = fx.Get<FakeFinanceSource>();
        var exchanged = source.ExchangeCalls;
        source.Reset(accounts.Select(FromSource).ToArray());
        source.ExchangeCalls = exchanged;
        source.Pages.Enqueue(
            new SyncPage([], [], [], "cursor-" + Guid.NewGuid().ToString("N")[..6], false)
        );
        var plaid = fx.Get<PlaidWebLink>();
        string url;
        using (DbFixture.As(login))
            (url, _, _) = await plaid.StartAsync("me", null);
        var state = url[(url.IndexOf("state=", StringComparison.Ordinal) + 6)..];
        return await plaid.CompleteAsync(state, "public-sandbox-token", bank, accounts);
    }

    private async Task<(int Items, int Accounts, int Secrets, int Exchanges)> Counts(Guid person)
    {
        await using var db = fx.Finance();
        return (
            await db.PlaidItems.CountAsync(i => i.SubjectId == person),
            await db.Accounts.CountAsync(a => a.SubjectId == person),
            fx.Get<FakeTokenStore>().Count,
            fx.Get<FakeFinanceSource>().ExchangeCalls
        );
    }

    /// <summary>A first sync that fails after the connection is saved says the bank is linked and how to sync it.</summary>
    /// <param name="ours">True when the failure is one of Sailfold's own refusals, whose message is shown.</param>
    /// <returns>A task that completes with the test.</returns>
    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_first_sync_says_the_bank_is_linked(bool ours)
    {
        var person = fx.NewPerson();
        var source = fx.Get<FakeFinanceSource>();
        source.Reset([FromSource(Checking)]);
        var plaid = fx.Get<PlaidWebLink>();
        string url;
        using (DbFixture.As(person.Login))
            (url, _, _) = await plaid.StartAsync("me", null);
        source.SyncFailure = ours
            ? new ToolException("Synthetic refusal. Try the synthetic next step.")
            : new InvalidOperationException("synthetic internal detail");

        PlaidCallbackResult result;
        try
        {
            result = await plaid.CompleteAsync(
                url[(url.IndexOf("state=", StringComparison.Ordinal) + 6)..],
                "public-sandbox-token",
                "Synthetic Bank",
                [Checking]
            );
        }
        finally
        {
            source.SyncFailure = null;
        }

        Assert.Equal(PlaidCallbackKind.Failed, result.Kind);
        Assert.Contains("Your bank is linked", result.Message);
        Assert.Contains("sync_finance_item", result.Message);
        Assert.Contains(ours ? "Synthetic refusal" : "InvalidOperationException", result.Message);
        Assert.DoesNotContain("synthetic internal detail", result.Message);
        Assert.DoesNotContain("Start again", result.Message);
        await using var db = fx.Finance();
        Assert.Equal(1, await db.PlaidItems.CountAsync(i => i.SubjectId == person.Id));
    }

    /// <summary>A refusal of our own before anything is saved shows its message, not only its type.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task Repairing_a_removed_connection_says_it_no_longer_exists()
    {
        var person = fx.NewPerson();
        await Link(person.Login, "Synthetic Bank", Checking);
        var plaid = fx.Get<PlaidWebLink>();
        string itemId;
        await using (var db = fx.Finance())
            itemId = (await db.PlaidItems.SingleAsync(i => i.SubjectId == person.Id)).ItemId;
        string url;
        using (DbFixture.As(person.Login))
            (url, _, _) = await plaid.StartAsync("me", itemId);
        await using (var db = fx.Finance())
            await db
                .PlaidItems.Where(i => i.ItemId == itemId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ItemId, "removed-" + itemId));

        var result = await plaid.CompleteAsync(
            url[(url.IndexOf("state=", StringComparison.Ordinal) + 6)..],
            null,
            "Synthetic Bank",
            null
        );

        Assert.Equal(PlaidCallbackKind.Failed, result.Kind);
        Assert.Contains("no longer exists", result.Message);
        Assert.Contains("Start again", result.Message);
        Assert.DoesNotContain("ToolException", result.Message);
    }

    /// <summary>A link that cannot be started or finished names the cause, where to look and what to do.</summary>
    /// <returns>A task that completes with the test.</returns>
    [DbFact]
    public async Task A_provider_failure_while_linking_says_the_cause_and_next_step()
    {
        var person = fx.NewPerson();
        var source = fx.Get<FakeFinanceSource>();
        source.Reset([FromSource(Checking)]);
        var plaid = fx.Get<PlaidWebLink>();
        try
        {
            source.LinkTokenFailure = new InvalidOperationException("synthetic internal detail");
            using (DbFixture.As(person.Login))
            {
                var refused = await Assert.ThrowsAsync<ToolException>(() => plaid.StartAsync("me", null));
                Assert.Contains("Could not start linking with Plaid (InvalidOperationException", refused.Message);
                Assert.Contains("Check the Gateway log and the Sailfold:Plaid settings, then try again", refused.Message);
                Assert.DoesNotContain("synthetic internal detail", refused.Message);
            }

            source.LinkTokenFailure = null;
            string url;
            using (DbFixture.As(person.Login))
                (url, _, _) = await plaid.StartAsync("me", null);
            source.ExchangeFailure = new InvalidOperationException("synthetic internal detail");
            var result = await plaid.CompleteAsync(
                url[(url.IndexOf("state=", StringComparison.Ordinal) + 6)..],
                "public-sandbox-token",
                "Synthetic Bank",
                [Checking]
            );

            Assert.Equal(PlaidCallbackKind.Failed, result.Kind);
            Assert.Contains("Linking did not finish. Cause: InvalidOperationException", result.Message);
            Assert.Contains("Start again with a new link; if it repeats, check the Gateway log", result.Message);
            Assert.DoesNotContain("synthetic internal detail", result.Message);
        }
        finally
        {
            source.Reset();
        }
    }

    [DbFact]
    public async Task Relinking_the_same_bank_adds_nothing()
    {
        var person = fx.NewPerson();
        Assert.Equal(
            PlaidCallbackKind.Connected,
            (await Link(person.Login, "Synthetic Bank", Checking, Savings)).Kind
        );
        var before = await Counts(person.Id);

        var again = await Link(person.Login, " synthetic bank ", Checking, Savings);

        Assert.Equal(PlaidCallbackKind.Failed, again.Kind);
        Assert.Contains("already linked", again.Message);
        Assert.Contains("reconnectItemId", again.Message);
        Assert.DoesNotContain("0000", again.Message);
        Assert.Equal(before, await Counts(person.Id));
    }

    [DbFact]
    public async Task A_partial_overlap_is_refused_and_separate_accounts_are_accepted()
    {
        var person = fx.NewPerson();
        await Link(person.Login, "Synthetic Bank", Checking);
        var before = await Counts(person.Id);

        var overlap = await Link(person.Login, "Synthetic Bank", Checking, Savings);
        Assert.Equal(PlaidCallbackKind.Failed, overlap.Kind);
        Assert.Equal(before, await Counts(person.Id));

        var separate = await Link(person.Login, "Synthetic Bank", Savings);
        Assert.Equal(PlaidCallbackKind.Connected, separate.Kind);
        Assert.Equal(2, (await Counts(person.Id)).Accounts);
    }

    [DbFact]
    public async Task Another_person_or_another_bank_can_link_the_same_account_details()
    {
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        await Link(first.Login, "Synthetic Bank", Checking);

        Assert.Equal(
            PlaidCallbackKind.Connected,
            (await Link(second.Login, "Synthetic Bank", Checking)).Kind
        );
        Assert.Equal(
            PlaidCallbackKind.Connected,
            (await Link(first.Login, "Another Synthetic Bank", Checking)).Kind
        );
    }

    [DbFact]
    public async Task A_disconnected_bank_can_be_linked_again()
    {
        var person = fx.NewPerson();
        await Link(person.Login, "Synthetic Bank", Checking);
        await using (var db = fx.Finance())
            await db
                .PlaidItems.Where(i => i.SubjectId == person.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, PlaidItem.Disconnected));

        var again = await Link(person.Login, "Synthetic Bank", Checking);

        Assert.Equal(PlaidCallbackKind.Connected, again.Kind);
    }

    [DbFact]
    public async Task A_connection_with_no_synced_accounts_blocks_a_second_link()
    {
        var person = fx.NewPerson();
        await Link(person.Login, "Synthetic Bank", Checking);
        await using (var db = fx.Finance())
            await db.Accounts.Where(a => a.SubjectId == person.Id).ExecuteDeleteAsync();
        var before = await Counts(person.Id);

        var again = await Link(person.Login, "Synthetic Bank", Checking);

        Assert.Equal(PlaidCallbackKind.Failed, again.Kind);
        Assert.Contains("sync_finance_item", again.Message);
        Assert.Equal(before, await Counts(person.Id));
    }

    [DbFact]
    public async Task A_bank_awaiting_removal_blocks_a_relink_and_says_to_disconnect_it()
    {
        var person = fx.NewPerson();
        await Link(person.Login, "Synthetic Bank", Checking);
        await using (var db = fx.Finance())
            await db
                .PlaidItems.Where(i => i.SubjectId == person.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, PlaidItem.DisconnectPending));
        var before = await Counts(person.Id);

        var again = await Link(person.Login, "Synthetic Bank", Checking);

        Assert.Equal(PlaidCallbackKind.Failed, again.Kind);
        Assert.Contains("new disconnect", again.Message);
        Assert.DoesNotContain("reconnectItemId", again.Message);
        Assert.Equal(before, await Counts(person.Id));
    }

    /// <summary>
    /// Starting a link drops the person's earlier unused one, so two callbacks can only overlap when the second link is
    /// started after the first one's callback is already running.
    /// </summary>
    [DbFact]
    public async Task A_second_link_finishing_while_the_first_is_still_saving_adds_nothing()
    {
        var person = fx.NewPerson();
        var source = fx.Get<FakeFinanceSource>();
        source.Reset(FromSource(Checking));
        for (var i = 0; i < 2; i++)
            source.Pages.Enqueue(new SyncPage([], [], [], "cursor-race-" + i, false));
        var plaid = fx.Get<PlaidWebLink>();

        async Task<Task<PlaidCallbackResult>> Begin()
        {
            string url;
            using (DbFixture.As(person.Login))
                (url, _, _) = await plaid.StartAsync("me", null);
            var state = url[(url.IndexOf("state=", StringComparison.Ordinal) + 6)..];
            return Task.Run(() =>
                plaid.CompleteAsync(state, "public-sandbox-token", "Synthetic Bank", [Checking])
            );
        }

        source.ExchangeDelay = TimeSpan.FromSeconds(2);
        var first = await Begin();
        while (source.ExchangeCalls == 0 && !first.IsCompleted)
            await Task.Delay(20);
        var second = await Begin();

        Assert.Equal(PlaidCallbackKind.Connected, (await first).Kind);
        var refused = await second;
        source.ExchangeDelay = TimeSpan.Zero;
        Assert.Equal(PlaidCallbackKind.Failed, refused.Kind);
        Assert.Contains("already linked", refused.Message);
        Assert.Equal(1, source.ExchangeCalls);
        var counts = await Counts(person.Id);
        Assert.Equal((1, 1), (counts.Items, counts.Accounts));
    }

    [DbFact]
    public async Task A_link_that_reports_no_accounts_is_refused()
    {
        var person = fx.NewPerson();
        var before = await Counts(person.Id);

        var result = await Link(person.Login, "Synthetic Bank");

        Assert.Equal(PlaidCallbackKind.Failed, result.Kind);
        Assert.Contains("0 accounts", result.Message);
        Assert.Equal(before, await Counts(person.Id));
    }
}
