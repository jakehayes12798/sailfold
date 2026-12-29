using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Media.Services;
using Sailfold.Lens.Media.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>The household watch list against a real database with synthetic people and titles.</summary>
public class MediaServiceTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private MediaService NewService(Clock? clock = null) =>
        new(fx.Get<IDbContextFactory<CoreDbContext>>(), clock ?? new Clock());

    private (Guid Id, string Login, string Name) NewChild(Guid parent)
    {
        var child = fx.NewPerson("C");
        using var core = fx.Core();
        core.Guardianships.Add(
            new Guardianship
            {
                GuardianId = parent,
                ChildId = child.Id,
                StartsOn = new DateOnly(2020, 1, 1),
            }
        );
        core.SaveChanges();
        return child;
    }

    // The list is one per household and the class shares a database, so each watch list test starts it empty.
    private async Task EmptyWatchListAsync()
    {
        await using var core = fx.Core();
        await core.WatchList.ExecuteDeleteAsync();
    }

    [DbFact]
    public async Task The_same_title_in_different_casing_keeps_one_entry_and_a_later_year_completes_it()
    {
        await EmptyWatchListAsync();
        var service = NewService();
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        Guid id;
        using (DbFixture.As(first.Login))
        {
            var added = await service.AddToWatchListAsync(" Beacon Harbor ", "movie", null);
            Assert.False(added.AlreadyListed);
            id = added.Id;
        }
        using var _ = DbFixture.As(second.Login);

        var again = await service.AddToWatchListAsync("BEACON harbor", "Movie", null);
        var punctuated = await service.AddToWatchListAsync("Beacon: Harbor!", "movie", 1999);
        var repeated = await service.AddToWatchListAsync("beacon harbor", "movie", 1999);
        // A remake and a show of the same name are other titles.
        var remake = await service.AddToWatchListAsync("Beacon Harbor", "movie", 2020);
        var show = await service.AddToWatchListAsync("Beacon Harbor", "show", null);

        Assert.All([again, punctuated, repeated], r => Assert.Equal((id, true), (r.Id, r.AlreadyListed)));
        Assert.Equal(1999, punctuated.Year);
        Assert.False(remake.AlreadyListed);
        Assert.False(show.AlreadyListed);
        var list = await service.WatchListAsync();
        Assert.Equal(3, list.Count);
        var entry = list.Single(e => e.Id == id);
        Assert.Equal("Beacon Harbor", entry.Title);
        Assert.Equal(1999, entry.Year);
    }

    [DbFact]
    public async Task Members_share_one_list_oldest_first_and_it_names_who_added_each()
    {
        await EmptyWatchListAsync();
        var clock = new Clock();
        var service = NewService(clock);
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        using (DbFixture.As(first.Login))
            await service.AddToWatchListAsync("Beacon Harbor", "movie", 1999);
        clock.Now += TimeSpan.FromSeconds(1);
        using (DbFixture.As(second.Login))
            await service.AddToWatchListAsync("Tide Tables", "show", null);

        using var _ = DbFixture.As(first.Login);
        var list = await service.WatchListAsync();

        Assert.Equal(["Beacon Harbor", "Tide Tables"], list.Select(e => e.Title));
        Assert.Equal([first.Name, second.Name], list.Select(e => e.AddedBy));
        Assert.Contains("\"Tide Tables\"", await new MediaTools(service).ListWatchList());
    }

    [DbFact]
    public async Task Any_member_removes_an_entry_and_bad_input_names_the_cause()
    {
        await EmptyWatchListAsync();
        var service = NewService();
        var parent = fx.NewPerson();
        var child = NewChild(parent.Id);
        var tools = new MediaTools(service);
        Guid id;
        using (DbFixture.As(parent.Login))
            id = (await service.AddToWatchListAsync("Beacon Harbor", "movie", null)).Id;
        using var _ = DbFixture.As(child.Login);

        Assert.Equal("Beacon Harbor", await service.RemoveFromWatchListAsync(id.ToString()));
        var gone = await Assert.ThrowsAsync<McpException>(() => tools.RemoveFromWatchList(id.ToString()));
        Assert.Contains("list_watch_list", gone.Message);
        await Assert.ThrowsAsync<ToolException>(() => service.RemoveFromWatchListAsync("Beacon Harbor"));
        foreach (
            var (title, kind, year, cause) in new (string, string, int?, string)[]
            {
                (" ?! ", "movie", null, "title"),
                (new string('a', 201), "movie", null, "201 characters"),
                ("Fine", "song", null, "'song'"),
                ("Fine", "movie", 12, "not 12"),
            }
        )
        {
            var error = await Assert.ThrowsAsync<ToolException>(() =>
                service.AddToWatchListAsync(title, kind, year)
            );
            Assert.Contains(cause, error.Message);
            Assert.Contains("Retry", error.Message);
        }
        Assert.Empty(await service.WatchListAsync());

        using var __ = DbFixture.As("https://test.example/|test|nobody");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.WatchListAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.AddToWatchListAsync("Fine", "movie", null)
        );
    }

    /// <summary>
    /// A database of its own is stopped before the removal, filled, then upgraded: later migrations cannot be reverted, so the old
    /// state is reached by stopping short rather than by going back.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Upgrading_drops_the_linked_accounts_and_their_open_alert_and_keeps_the_watch_list()
    {
        var database = ScratchDatabases.CreateEmpty(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!);
        try
        {
            await using var core = new CoreDbContext(
                new DbContextOptionsBuilder<CoreDbContext>().UseSailfoldPostgres(database, CoreModel.Schema).Options);
            var migrations = core.GetService<IMigrator>();
            await migrations.MigrateAsync("20261227042921_AddInboundWebhooks");

            var household = Guid.NewGuid();
            var person = Guid.NewGuid();
            await core.Database.ExecuteSqlAsync(
                $"""INSERT INTO core.household ("Id","Name","CreatedAt") VALUES ({household},'Synthetic home',now())""");
            // That release forced row-level security, so the rows are written on one connection that names the household.
            await core.Database.OpenConnectionAsync();
            await core.Database.ExecuteSqlAsync($"""SELECT set_config('guardianeye.household_id', {household.ToString()}, false)""");
            await core.Database.ExecuteSqlAsync(
                $"""INSERT INTO core.data_subject ("Id","HouseholdId","Kind","DisplayName","CreatedAt") VALUES ({person},{household},'Person','Synthetic person',now())""");
            await core.Database.ExecuteSqlAsync(
                $"""INSERT INTO core.watch_list_entry ("Id","HouseholdId","Title","TitleKey","Kind","Year","AddedByPersonId","AddedAt") VALUES ({Guid.NewGuid()},{household},'Beacon Harbor','beacon harbor','movie',1999,{person},now())""");
            await core.Database.ExecuteSqlAsync(
                $"""INSERT INTO core.media_link ("Id","HouseholdId","PersonId","IsShared","AccountName","ProtectedToken","LinkedAt") VALUES ({Guid.NewGuid()},{household},{person},false,'synthetic',{new byte[] { 1 }},now())""");
            foreach (var key in new[] { "retired-check", "backup" })
                await core.Database.ExecuteSqlAsync(
                    $"""INSERT INTO core.host_alert ("Id","HouseholdId","Key","Active","Body","ChangedAt","RaisedAt") VALUES ({Guid.NewGuid()},{household},{key},true,'Synthetic problem',now(),now())""");

            await migrations.MigrateAsync();

            Assert.False(
                await core
                    .Database.SqlQuery<bool>($"""SELECT to_regclass('core.media_link') IS NOT NULL AS "Value" """)
                    .SingleAsync()
            );
            Assert.Equal(
                ["backup"],
                await core.Database.SqlQuery<string>($"""SELECT key AS "Value" FROM notifications.host_alert""").ToListAsync()
            );
            Assert.Equal("Beacon Harbor", Assert.Single(await core.WatchList.AsNoTracking().ToListAsync()).Title);
        }
        finally
        {
            ScratchDatabases.Drop(database);
        }
    }
}
