using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Sailfold.Data;
using Sailfold.Lens.Bills.Services;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Health;
using Sailfold.Lens.Pets;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Wellness;

namespace Sailfold.Tests;

/// <summary>Upgrades a database holding synthetic rows through the rename to the database naming standard (Issue #188).</summary>
public sealed class NamingUpgradeTests
{
    /// <summary>Every row survives under its new names, <c>created_at</c> is backfilled and the replaced functions run.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task An_earlier_database_is_renamed_in_place()
    {
        var database = ScratchDatabases.CreateEmpty(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!);
        try
        {
            await Migrate(database, upgrade: false);
            await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
            await connection.OpenAsync();
            foreach (var statement in OldRows)
                await Value(connection, statement);

            await Migrate(database, upgrade: true);

            foreach (var table in new[]
            {
                "core.household", "core.data_subject", "core.person_account", "mobile.session", "core.access_log",
                "mobile.monitor_event", "core.fact_claim", "health.provider", "health.connection", "health.change_log",
                "finance.plaid_item", "finance.account", "finance.ingest_run", "finance.transaction", "pets.pet", "pets.pet_alias",
                "vehicles.vehicle", "smarthome.connection", "wellness.usage_device", "wellness.usage_day", "bills.observations",
            })
                Assert.Equal($"{table} {(table == "core.data_subject" ? 2 : 1)}", $"{table} {await Value(connection, $"SELECT count(*) FROM {table}")}");

            // A column that only recorded when the row was written is renamed; another time is copied into the new created_at.
            Assert.Equal(true, await Value(connection, $"SELECT created_at = '{When}' FROM finance.transaction"));
            Assert.Equal(true, await Value(connection, $"SELECT created_at = '{When}' FROM core.access_log"));
            Assert.Equal(true, await Value(connection, $"SELECT created_at = '{When}' AND connected_at = '{When}' FROM health.connection"));
            Assert.Equal(true, await Value(connection, $"SELECT created_at = '{When}' AND asserted_at = '{When}' FROM core.fact_claim"));
            Assert.Equal(true, await Value(connection, $"SELECT created_at = '{When}' FROM wellness.usage_day"));
            Assert.Equal(true, await Value(connection, $"SELECT created_at = '{When}' AND updated_at = '{When}' FROM bills.observations"));
            // The adopted table has the same keys and indexes a new one gets.
            Assert.Equal(
                "IX_observations_source_amount_due_date,IX_observations_source_updated_at_id,IX_observations_updated_at_id,PK_observations",
                await Value(connection, """SELECT string_agg(indexname, ',' ORDER BY indexname COLLATE "C") FROM pg_indexes WHERE schemaname = 'bills' AND tablename = 'observations'""")
            );

            Assert.Equal(true, await Value(connection, "UPDATE pets.pet_alias SET alias = 'Synthetic Skiff' RETURNING updated_at > created_at"));
            Assert.Equal(1L, await Value(connection, "SELECT core.prune_old_records('core.access_log')"));
            Assert.Equal(1, await Value(connection, $"SELECT health.blank_deleted_person_log_content('{Person}')"));
            Assert.Equal(true, await Value(connection, "SELECT after IS NULL FROM health.change_log"));
            var refused = await Assert.ThrowsAsync<PostgresException>(() => Value(connection, "DELETE FROM health.change_log"));
            Assert.Contains("append-only", refused.MessageText);

            await using var finance = new FinanceDbContext(Options<FinanceDbContext>(database, "finance"));
            Assert.Equal("Synthetic purchase", (await finance.Transactions.AsNoTracking().SingleAsync()).Name);
        }
        finally
        {
            ScratchDatabases.Drop(database);
        }
    }

    private const string When = "2020-01-02 03:04:05+00";
    private const string Person = "10000000-0000-0000-0000-000000000001";
    private const string Id = "20000000-0000-0000-0000-000000000002";

    // Written with the names the release before the rename used. The old time is past every retention period.
    private static readonly string[] OldRows =
    [
        $"""INSERT INTO core.household ("Id","Name","CreatedAt") VALUES ('{Id}','Synthetic home','{When}')""",
        $"""INSERT INTO core.data_subject ("Id","Kind","DisplayName","CreatedAt") VALUES ('{Person}','Person','Synthetic person','{When}')""",
        $"""INSERT INTO core.data_subject ("Id","Kind","DisplayName","CreatedAt") VALUES ('{Id}','Pet','Synthetic pet','{When}')""",
        $"""INSERT INTO core.person_account ("Id","Login","PersonId","CreatedAt") VALUES ('{Id}','https://test.example/|test|upgrade','{Person}','{When}')""",
        $"""INSERT INTO core.mobile_session ("Id","PersonId","SessionHash","Platform","Label","LastSeen","LoginHash") VALUES ('{Id}','{Person}','synthetic','android','Synthetic phone','{When}','\x00')""",
        $"""INSERT INTO core.access_log ("Id","At","Actor","Domain","Tool","Outcome","Count","Origin","RequestId") VALUES ('{Id}','{When}','synthetic','health','synthetic','ok',1,'test','synthetic')""",
        $"""INSERT INTO core.monitor_event ("Version","PersonId","AccountId","SessionId","State","Operation","IntervalDays","At") VALUES ('{Id}','{Person}','{Id}','{Id}','active','daily',1,'{When}')""",
        $"""INSERT INTO core.fact_claim ("Id","SubjectId","Lens","FactKey","Value","SourceKind","ClaimType","ClaimStatus","Source","AssertedAt","IsEffective") VALUES ('{Id}','{Person}','health','synthetic','1','user','fact','active','synthetic','{When}',true)""",
        $"""INSERT INTO health.provider ("Id","Name","DefaultSensitivity","CreatedAt") VALUES ('{Id}','Synthetic clinic','normal','{When}')""",
        $"""INSERT INTO health.health_connection ("Id","SubjectId","ProviderId","FhirBase","PatientFhirId","RefreshTokenSecretId","Status","ConnectedAt","PublicClient") VALUES ('{Id}','{Person}','{Id}','https://fhir.test.example','synthetic','synthetic','active','{When}',false)""",
        $"""INSERT INTO health.change_log ("Id","At","Action","Kind","RecordId","SubjectId","After","Actor","Origin","RequestId") VALUES ('{Id}','{When}','add','resource','{Id}','{Person}','1','synthetic','test','synthetic')""",
        $"""INSERT INTO finance.plaid_item ("Id","SubjectId","ItemId","AccessTokenSecretId","InstitutionName","Status","ConnectedAt","Investments") VALUES ('{Id}','{Person}','synthetic','synthetic','Synthetic bank','active','{When}',false)""",
        $"""INSERT INTO finance.account ("Id","SubjectId","PlaidItemId","PlaidAccountId","Name","Type","UpdatedAt") VALUES ('{Id}','{Person}','{Id}','synthetic','Synthetic checking','depository','{When}')""",
        $"""INSERT INTO finance.ingest_run ("Id","SubjectId","PlaidItemId","StartedAt","Outcome","Added","Modified","Removed","Warnings","Actor") VALUES ('{Id}','{Person}','{Id}','{When}','succeeded',1,0,0,'[]','synthetic')""",
        $"""INSERT INTO finance.finance_transaction ("Id","SubjectId","FinanceAccountId","PlaidTransactionId","Version","IsCurrent","Amount","Date","Name","Pending","IngestRunId","IngestedAt") VALUES ('{Id}','{Person}','{Id}','synthetic',1,true,1.00,'2020-01-02','Synthetic purchase',false,'{Id}','{When}')""",
        $"""INSERT INTO pets.pet ("SubjectId","Species","BirthDateApproximate","Status") VALUES ('{Id}','cat',false,'Active')""",
        $"""INSERT INTO pets.pet_alias ("Id","PetId","Alias") VALUES ('{Id}','{Id}','Synthetic Dinghy')""",
        $"""INSERT INTO vehicles.vehicle ("Id","OwnerPersonId","Name","NameKey","DistanceUnit","CreatedAt") VALUES ('{Id}','{Person}','Synthetic car','synthetic car','mi','{When}')""",
        $"""INSERT INTO smarthome.connection ("Id","Origin","Status","ConnectedBy","ConnectedAt") VALUES ('{Id}','https://home.test.example','connected','synthetic','{When}')""",
        $"""INSERT INTO wellness.usage_device ("Id","SubjectId","Access","TimeZone","LastCollectedAt","LastSyncedAt") VALUES ('{Id}','{Person}','granted','UTC','{When}','{When}')""",
        $"""INSERT INTO wellness.usage_day ("DeviceId","Date","SubjectId","StartsAt","EndsAt","TimeZone","Complete","TotalSeconds","CollectedAt") VALUES ('{Id}','2020-01-02','{Person}','{When}','{When}','UTC',true,1,'{When}')""",
        """CREATE SCHEMA IF NOT EXISTS bills""",
        """
        CREATE TABLE bills.observations (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, source text NOT NULL, name text NOT NULL, amount numeric NOT NULL,
            due_date date, payment_url text NOT NULL, first_fetched_at timestamptz NOT NULL, fetched_at timestamptz NOT NULL,
            UNIQUE NULLS NOT DISTINCT (source, amount, due_date))
        """,
        $"""INSERT INTO bills.observations (source,name,amount,payment_url,first_fetched_at,fetched_at) VALUES ('synthetic','Synthetic bill',1,'https://pay.test.example','{When}','{When}')""",
    ];

    /// <summary>Applies each context's migrations, stopping short of the rename unless <paramref name="upgrade"/> is set.</summary>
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
        if (upgrade)
        {
            await using var source = NpgsqlDataSource.Create(database);
            await new BillHistory(source).MigrateAsync();
        }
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
            : db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_ApplyNamingStandard", StringComparison.Ordinal)).Last();
        await db.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task<object?> Value(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }
}
