using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>A new database is built by the initial migrations; one with another migration history is refused (Issue #195).</summary>
public sealed class SailfoldMigrationsTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>The databases the tests run in use the built-in <c>C.UTF-8</c> locale, as a host's does.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task The_migrated_database_uses_the_builtin_utf8_locale()
    {
        await using var db = fx.Core();

        var locale = await db.Database
            .SqlQuery<string>($"""SELECT datlocprovider::text || ' ' || datlocale AS "Value" FROM pg_database WHERE datname = current_database()""")
            .SingleAsync();

        Assert.Equal("b C.UTF-8", locale);
    }

    /// <summary>A history from before the rebaseline stops the migration with the cause and the next step, and nothing changes.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_database_with_an_earlier_history_is_refused_and_left_as_it_was()
    {
        var database = ScratchDatabases.CreateEmpty(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!);
        try
        {
            await using var db = new CoreDbContext(
                new DbContextOptionsBuilder<CoreDbContext>().UseSailfoldPostgres(database, CoreModel.Schema).Options);
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE SCHEMA core;
                CREATE TABLE core.__ef_migrations_history ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
                INSERT INTO core.__ef_migrations_history VALUES ('20261204230906_InitialCore', '11.0.1');
                """);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.MigrateSailfoldAsync());

            Assert.Contains("20261204230906_InitialCore", error.Message);
            Assert.Contains("Next step", error.Message);
            Assert.False(await db.Database
                .SqlQuery<bool>($"""SELECT to_regclass('core.household') IS NOT NULL AS "Value" """)
                .SingleAsync());
        }
        finally
        {
            ScratchDatabases.Drop(database);
        }
    }

    /// <summary>Running the migrations again on a current database does nothing.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Migrating_a_current_database_again_changes_nothing()
    {
        await using var db = fx.Core();
        var appliedBefore = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.NotEmpty(appliedBefore);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        await db.Database.MigrateSailfoldAsync();

        Assert.Equal(appliedBefore, await db.Database.GetAppliedMigrationsAsync());
    }
}
