using Sailfold.Data;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Carrying linked banks into an empty database without relinking (Issue #339). Fixtures are synthetic.</summary>
public sealed class BankLinkTransferTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static string Uid(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<(CarriedBankLink Link, string Token)> Carried(string person, string status = PlaidItem.Active)
    {
        var token = "access-" + Uid("tok");
        var secretId = await fx.Get<FakeTokenStore>().CreateAsync("t", token, default);
        return (
            new CarriedBankLink(Uid("item"), secretId, Uid("Bank"), person, status, false, DateTimeOffset.UtcNow.AddDays(-30)),
            token
        );
    }

    private async Task<BankLinkImport> Import(params CarriedBankLink[] links)
    {
        using var scope = DbFixture.As("bank-link-import");
        return await BankLinkTransfer.ImportAsync(
            links,
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.Get<IDbContextFactory<FinanceDbContext>>(),
            fx.Get<FakeTokenStore>()
        );
    }

    private async Task<int> CountOf(params CarriedBankLink[] links)
    {
        var ids = links.Select(l => l.ItemId).ToList();
        await using var db = fx.Finance();
        return await db.PlaidItems.CountAsync(i => ids.Contains(i.ItemId));
    }

    [DbFact]
    public async Task An_imported_bank_syncs_and_rebuilds_its_accounts_without_a_new_link()
    {
        var person = fx.NewPerson("Owner");
        var (link, _) = await Carried(person.Name);

        Assert.Equal(new BankLinkImport(1, 0, 0), await Import(link));

        PlaidItem item;
        await using (var db = fx.Finance())
            item = await db.PlaidItems.SingleAsync(i => i.ItemId == link.ItemId);
        Assert.Equal(person.Id, item.SubjectId);
        Assert.Null(item.Cursor);
        var source = fx.Get<FakeFinanceSource>();
        source.Reset();
        source.Accounts.Add(new SourceAccount(Uid("acc"), "Checking", null, "0000", "depository", "checking", 10m, 10m, "USD"));
        source.Pages.Enqueue(new SyncPage([], [], [], "c1", false));
        using (DbFixture.As(person.Login))
            await fx.Get<PlaidWebLink>().SyncAsync(item.Id);
        Assert.Null(source.CursorsSeen[0]);
        await using var after = fx.Finance();
        Assert.Equal(1, await after.Accounts.CountAsync(a => a.PlaidItemId == item.Id));
    }

    [DbFact]
    public async Task A_second_import_adds_nothing_and_a_disconnected_bank_is_left_out()
    {
        var person = fx.NewPerson("Owner");
        var (link, _) = await Carried(person.Name);
        var (gone, _) = await Carried(person.Name, PlaidItem.Disconnected);

        Assert.Equal(new BankLinkImport(1, 0, 1), await Import(link, gone));
        Assert.Equal(new BankLinkImport(0, 1, 1), await Import(link, gone));

        Assert.Equal(1, await CountOf(link, gone));
        await using var db = fx.Finance();
        var item = await db.PlaidItems.SingleAsync(i => i.ItemId == link.ItemId);
        var log = Assert.Single(await db.ChangeLog.Where(e => e.RecordId == item.Id && e.Action == "import").ToListAsync());
        Assert.DoesNotContain(link.AccessTokenSecretId, log.After);
    }

    [DbFact]
    public async Task One_refused_entry_leaves_the_whole_file_unwritten()
    {
        var person = fx.NewPerson("Owner");
        var (good, _) = await Carried(person.Name);
        var (nobody, _) = await Carried(Uid("Nobody"));
        var (other, _) = await Carried(person.Name);
        var noSecret = other with { AccessTokenSecretId = Guid.NewGuid().ToString() };
        var repeated = good with { AccessTokenSecretId = other.AccessTokenSecretId };
        var (unknown, _) = await Carried(person.Name, "paused");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Import(good, nobody, noSecret, repeated, unknown));

        Assert.Contains("no person in the new database", error.Message);
        Assert.Contains("could not be read from Secrets Manager", error.Message);
        Assert.Contains("appears twice", error.Message);
        Assert.Contains("status 'paused'", error.Message);
        Assert.Equal(0, await CountOf(good, nobody, noSecret, unknown));
    }

    [DbFact]
    public async Task An_item_already_held_by_someone_else_is_refused()
    {
        var owner = fx.NewPerson("Owner");
        var other = fx.NewPerson("Other");
        var (link, _) = await Carried(owner.Name);
        await Import(link);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Import(link with { Person = other.Name }));

        Assert.Contains("already holds", error.Message);
        Assert.Equal(1, await CountOf(link));
    }

    [DbFact]
    public async Task The_export_names_the_secret_and_owner_and_never_the_token()
    {
        var person = fx.NewPerson("Owner");
        var (link, token) = await Carried(person.Name);
        await Import(link);

        var links = await BankLinkTransfer.ReadAsync(fx.ConnectionString!);
        var text = BankLinkTransfer.Serialize(links);

        var exported = Assert.Single(BankLinkTransfer.Parse(text), l => l.ItemId == link.ItemId);
        Assert.Equal(link.AccessTokenSecretId, exported.AccessTokenSecretId);
        Assert.Equal(person.Name, exported.Person);
        Assert.DoesNotContain(token, text);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[null]")]
    public void A_file_that_is_not_an_export_is_refused_with_the_next_step(string text)
    {
        var error = Assert.Throws<InvalidOperationException>(() => BankLinkTransfer.Parse(text));

        Assert.Contains("Next step", error.Message);
    }
}
