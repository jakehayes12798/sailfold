using Sailfold.Data;
using Sailfold.Lens.Health;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Verifies that the in-place rename preserves a saved connection across an upgrade.</summary>
public sealed class HealthConnectionMigrationTests
{
    /// <summary>
    /// Saves a connection in the old table of a database of its own, then applies the rest of the Health migrations. Later
    /// migrations cannot be reverted, so the old state is reached by stopping short rather than by going back.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Upgrade_preserves_an_existing_connection_and_its_secret_reference()
    {
        var database = ScratchDatabases.CreateEmpty(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!);
        try
        {
            await using var core = new CoreDbContext(Options<CoreDbContext>(database, "core"));
            await core.Database.MigrateAsync();
            await using var health = new HealthDbContext(Options<HealthDbContext>(database, "health"));
            var migrations = health.GetService<IMigrator>();
            await migrations.MigrateAsync("20261211200000_EnableHouseholdRowLevelSecurity");

            var household = Guid.NewGuid();
            var person = Guid.NewGuid();
            var provider = Guid.NewGuid();
            var connection = Guid.NewGuid();
            await health.Database.ExecuteSqlAsync(
                $"""INSERT INTO core.household ("Id","Name","CreatedAt") VALUES ({household},'Synthetic home',now())""");
            await health.Database.ExecuteSqlAsync(
                $"""INSERT INTO core.data_subject ("Id","Kind","DisplayName","CreatedAt") VALUES ({person},'Person','Synthetic person',now())""");
            await health.Database.ExecuteSqlAsync(
                $"""INSERT INTO health.provider ("Id","HouseholdId","Name","CreatedAt") VALUES ({provider},{household},'Synthetic provider',now())""");
            await health.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO health.epic_connection ("Id","HouseholdId","SubjectId","ProviderId","FhirBase","PatientFhirId","RefreshTokenSecretId","ClientId","PublicClient","ConnectedAt")
                VALUES ({connection},{household},{person},{provider},'https://migration.example.invalid/r4','synthetic-patient','synthetic-token-reference','synthetic-client',true,now())
                """);

            await migrations.MigrateAsync();

            var saved = await health.HealthConnections.AsNoTracking().SingleAsync(row => row.Id == connection);
            Assert.Equal("synthetic-token-reference", saved.RefreshTokenSecretId);
            Assert.Equal("https://migration.example.invalid/r4", saved.FhirBase);
            Assert.Equal("synthetic-client", saved.ClientId);
            Assert.True(saved.PublicClient);
        }
        finally
        {
            ScratchDatabases.Drop(database);
        }
    }

    private static DbContextOptions<TContext> Options<TContext>(string database, string schema)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(database, o => o.MigrationsHistoryTable("__ef_migrations_history", schema))
            .Options;
}
