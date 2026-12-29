using Sailfold.Data;
using Sailfold.Lens.Bills.Services;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Health;
using Sailfold.Lens.Pets;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Wellness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// One database belongs to one household (ADR-0025): no table but <c>household</c> may carry a household key or a household
/// policy, and a database from an earlier release upgrades to that shape without losing rows.
/// </summary>
public sealed class HouseholdKeyRemovalTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly string Schemas = $"('{string.Join("', '", DatabaseSchemas.GatewayGranted)}')";

    private static readonly string Leftovers = $"""
        SELECT 'column ' || table_schema || '.' || table_name || '.' || column_name
        FROM information_schema.columns
        WHERE table_schema IN {Schemas} AND lower(replace(column_name, '_', '')) = 'householdid'
        UNION ALL
        SELECT 'policy ' || policyname || ' on ' || schemaname || '.' || tablename
        FROM pg_policies WHERE schemaname IN {Schemas}
        UNION ALL
        SELECT 'row-level security on ' || n.nspname || '.' || c.relname
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname IN {Schemas} AND c.relkind IN ('r', 'p') AND c.relrowsecurity
        UNION ALL
        SELECT 'function ' || n.nspname || '.' || p.proname
        FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname IN {Schemas} AND (p.proname = 'current_household_id' OR p.prosrc ~* 'household_?id')
        UNION ALL
        SELECT 'view ' || schemaname || '.' || viewname FROM pg_views
        WHERE schemaname IN {Schemas} AND definition ~* 'household_?id'
        """;

    /// <summary>A freshly migrated database has no household key, policy, row-level security or session setting.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task No_table_carries_a_household_key_or_policy()
    {
        // Bills creates its schema itself, outside the fixture's migrations.
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await new BillHistory(source).MigrateAsync();
        await using var connection = await source.OpenConnectionAsync();

        Assert.Empty(await Column(connection, Leftovers));
    }

    /// <summary>The household table holds one row.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_second_household_is_refused()
    {
        await using var db = fx.Core();
        db.Households.Add(new Household { Name = "Synthetic second" });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Equal("ux_household_single_row", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
    }

    /// <summary>A database with rows behind forced row-level security upgrades, keeps the rows and loses the household key.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task An_earlier_database_upgrades_and_keeps_its_rows()
    {
        var database = ScratchDatabases.CreateEmpty(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!);
        try
        {
            await using var old = await OldDatabase(database, households: 1);

            await Migrate(database, upgrade: true);

            Assert.Empty(await Column(old, Leftovers));
            Assert.Equal(["Synthetic person"], await Column(old, "SELECT display_name FROM core.data_subject"));
            Assert.Equal(["watch"], await Column(old, "SELECT key FROM notifications.host_alert"));
        }
        finally
        {
            ScratchDatabases.Drop(database);
        }
    }

    /// <summary>With two households the upgrade stops before changing anything and says what to do.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task An_earlier_database_with_two_households_is_left_as_it_was()
    {
        var database = ScratchDatabases.CreateEmpty(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!);
        try
        {
            await using var old = await OldDatabase(database, households: 2);

            var error = await Assert.ThrowsAsync<PostgresException>(() => Migrate(database, upgrade: true));

            Assert.Contains("household", error.MessageText);
            Assert.Contains("Next step", error.MessageText);
            Assert.NotEmpty(await Column(old, Leftovers));
            Assert.Equal(
                ["true"],
                await Column(old, "SELECT (relrowsecurity AND relforcerowsecurity)::text FROM pg_class WHERE oid = 'core.data_subject'::regclass"));
        }
        finally
        {
            ScratchDatabases.Drop(database);
        }
    }

    /// <summary>A database as the last release left it, with synthetic rows; the returned connection is scoped to the first household.</summary>
    private static async Task<NpgsqlConnection> OldDatabase(string database, int households)
    {
        await Migrate(database, upgrade: false);
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        var first = Guid.NewGuid();
        for (var i = 0; i < households; i++)
            await Run(connection, $"INSERT INTO core.household (\"Id\", \"Name\", \"CreatedAt\") VALUES ('{(i == 0 ? first : Guid.NewGuid())}', 'Synthetic home {i}', now())");
        await Run(connection, $"SELECT set_config('guardianeye.household_id', '{first}', false)");
        await Run(connection, $"INSERT INTO core.data_subject (\"Id\", \"HouseholdId\", \"Kind\", \"DisplayName\", \"CreatedAt\") VALUES ('{Guid.NewGuid()}', '{first}', 'Person', 'Synthetic person', now())");
        await Run(connection, $"INSERT INTO core.host_alert (\"Id\", \"HouseholdId\", \"Key\", \"Active\", \"Body\", \"ChangedAt\", \"RaisedAt\") VALUES ('{Guid.NewGuid()}', '{first}', 'watch', true, 'Synthetic problem', now(), now())");
        return connection;
    }

    /// <summary>Applies each context's migrations, stopping short of the removal unless <paramref name="upgrade"/> is set.</summary>
    private static async Task Migrate(string database, bool upgrade)
    {
        await using var core = new CoreDbContext(Options<CoreDbContext>(database, "core"));
        await Apply(core, upgrade);
        await using var health = new HealthDbContext(Options<HealthDbContext>(database, "health"));
        await Apply(health, upgrade);
        await using var finance = new FinanceDbContext(Options<FinanceDbContext>(database, "finance"));
        await Apply(finance, upgrade);
        await using var pets = new PetsDbContext(Options<PetsDbContext>(database, "pets"));
        await Apply(pets, upgrade);
        await using var smartHome = new SmartHomeDbContext(Options<SmartHomeDbContext>(database, "smarthome"));
        await Apply(smartHome, upgrade);
        await using var vehicles = new VehiclesDbContext(Options<VehiclesDbContext>(database, "vehicles"));
        await Apply(vehicles, upgrade);
        await using var wellness = new WellnessDbContext(Options<WellnessDbContext>(database, "wellness"));
        await Apply(wellness, upgrade);
    }

    private static DbContextOptions<TContext> Options<TContext>(string database, string schema)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(database, o => o.MigrationsHistoryTable("__ef_migrations_history", schema))
            .Options;

    private static async Task Apply(DbContext db, bool upgrade)
    {
        var target = upgrade
            ? null
            : db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_RemoveHouseholdId", StringComparison.Ordinal)).Last();
        await db.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task Run(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> Column(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
            values.Add(reader.GetString(0));
        return values;
    }
}
