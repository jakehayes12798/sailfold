using Sailfold.Data;
using Sailfold.Gateway;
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
    public async Task An_entry_with_an_empty_or_overlong_field_or_a_repeated_secret_or_item_is_refused()
    {
        var person = fx.NewPerson("Owner");
        var (good, _) = await Carried(person.Name);
        var (other, _) = await Carried(person.Name);
        var cases = new (CarriedBankLink[] Links, string Expected)[]
        {
            ([good with { ItemId = " " }], "is empty"),
            ([good with { AccessTokenSecretId = "" }], "is empty"),
            ([good with { Institution = "" }], "is empty"),
            ([good with { ItemId = new string('i', 101) }], "is too long"),
            ([good with { AccessTokenSecretId = new string('s', 101) }], "is too long"),
            ([good with { Institution = new string('n', 201) }], "is too long"),
            ([good, other with { AccessTokenSecretId = good.AccessTokenSecretId }], "appears twice"),
            ([good, other with { ItemId = good.ItemId }], "appears twice"),
        };

        foreach (var (links, expected) in cases)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Import(links));
            Assert.Contains(expected, error.Message);
        }
        Assert.Equal(0, await CountOf(good, other));
    }

    [DbFact]
    public async Task A_database_without_the_tables_is_reported_with_the_next_step()
    {
        var elsewhere = new Npgsql.NpgsqlConnectionStringBuilder(fx.ConnectionString!) { Database = "postgres" };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BankLinkTransfer.ReadAsync(elsewhere.ConnectionString));

        Assert.Contains("disconnect its banks and link them again", error.Message);
    }

    private static async Task<(int Code, string Output)> Run(string? connectionString, params string[] args)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        if (connectionString is not null)
            builder.Configuration[Sailfold.Core.Configuration.DatabaseConnection.ConnectionStringKey] = connectionString;
        var output = new StringWriter();
        var code = await BankLinkCommand.RunAsync(args, builder, output);
        return (code, output.ToString());
    }

    [Theory]
    [InlineData(BankLinkCommand.ExportVerb)]
    [InlineData(BankLinkCommand.ImportVerb)]
    public async Task A_command_without_a_file_path_is_refused(string verb)
    {
        var (code, output) = await Run(null, verb);

        Assert.Equal(2, code);
        Assert.Contains("needs a file path", output);
    }

    [DbFact]
    public async Task An_export_never_overwrites_a_file()
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "the first export");

            var (code, output) = await Run(fx.ConnectionString, BankLinkCommand.ExportVerb, file);

            Assert.Equal(1, code);
            Assert.Contains("--export-bank-links failed", output);
            Assert.Equal("the first export", await File.ReadAllTextAsync(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [DbFact]
    public async Task The_import_command_reads_the_file_and_reports_the_counts()
    {
        var file = Path.GetTempFileName();
        try
        {
            // An empty list never reads a secret, so this runs without bws.
            await File.WriteAllTextAsync(file, "[]");

            var (code, output) = await Run(fx.ConnectionString, BankLinkCommand.ImportVerb, file);

            Assert.Equal(0, code);
            Assert.Contains("Imported 0", output);
        }
        finally
        {
            File.Delete(file);
        }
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
    [InlineData("investments", null)]
    [InlineData("connectedAt", null)]
    [InlineData("investments", "investment")]
    public void An_entry_with_a_missing_or_misspelled_field_is_refused(string field, string? renamed)
    {
        var text = BankLinkTransfer.Serialize([new CarriedBankLink("item", "secret", "Bank", "Owner", PlaidItem.Active, true, DateTimeOffset.UnixEpoch)]);
        var entry = System.Text.Json.Nodes.JsonNode.Parse(text)![0]!.AsObject();
        var value = entry[field]!.DeepClone();
        entry.Remove(field);
        if (renamed is not null)
            entry[renamed] = value;

        var error = Assert.Throws<InvalidOperationException>(() => BankLinkTransfer.Parse($"[{entry.ToJsonString()}]"));

        Assert.Contains(renamed ?? field, error.Message);
    }

    [Theory]
    [InlineData("investments")]
    [InlineData("Investments")]
    public void Conflicting_investments_fields_are_refused(string duplicate)
    {
        var text = BankLinkTransfer.Serialize([new CarriedBankLink("item", "secret", "Bank", "Owner", PlaidItem.Active, true, DateTimeOffset.UnixEpoch)]);
        text = text.Replace("\"investments\": true", $"\"investments\": true, \"{duplicate}\": false", StringComparison.Ordinal);

        var error = Assert.Throws<InvalidOperationException>(() => BankLinkTransfer.Parse(text));

        Assert.Contains("investments", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Next step: export it again, or undo your edit.", error.Message);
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
