using Sailfold.Data;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Which databases the per-class test databases may be named and dropped. Pure, no database.</summary>
public class ScratchDatabaseNameTests
{
    [Theory]
    [InlineData("guardianeye_test")]
    [InlineData("a_test_database_name_that_is_far_longer_than_forty_characters_long")]
    public void A_name_fits_postgres_stays_marked_as_test_and_is_recognised_as_ours(string scratch)
    {
        var name = ScratchDatabases.Name(scratch, "0a1b2c3d", "12");

        Assert.True(name.Length <= 63);
        Assert.Contains("test", name);
        Assert.Equal("0a1b2c3d", ScratchDatabases.RunOf(name, scratch));
        Assert.Equal(
            "0a1b2c3d",
            ScratchDatabases.RunOf(ScratchDatabases.Name(scratch, "0a1b2c3d", "t"), scratch)
        );
    }

    [Theory]
    [InlineData("guardianeye")]
    [InlineData("guardianeye_test")]
    [InlineData("guardianeye_test_backup")]
    [InlineData("guardianeye_test_run0a1b2c3d")]
    [InlineData("guardianeye_test_run0a1b2c3d_keep")]
    [InlineData("guardianeye_test_runZZZZZZZZ_1")]
    [InlineData("other_test_run0a1b2c3d_1")]
    [InlineData("guardianeye_run0a1b2c3d_1")]
    public void A_database_this_class_did_not_make_is_left_alone(string database) =>
        Assert.Null(ScratchDatabases.RunOf(database, "guardianeye_test"));

    [Fact]
    public void A_role_that_cannot_create_databases_is_told_what_to_do()
    {
        var message = ScratchDatabases.CannotCreate("guardianeye_test", "permission denied to create database");

        Assert.Contains("permission denied to create database", message);
        Assert.Contains("CREATEDB", message);
        Assert.Contains("create-test-database.ps1 -Run", message);
    }
}

/// <summary>Each test class gets its own migrated database, and it is gone afterwards.</summary>
public sealed class ScratchDatabaseTests(DbFixture fx) : IClassFixture<DbFixture>
{
    [DbFact]
    public async Task Another_fixture_shares_no_rows_and_its_database_is_dropped()
    {
        var (personId, _, _) = fx.NewPerson();
        var other = new DbFixture();
        var otherDatabase = new NpgsqlConnectionStringBuilder(other.ConnectionString).Database!;
        try
        {
            Assert.NotEqual(
                new NpgsqlConnectionStringBuilder(fx.ConnectionString).Database,
                otherDatabase
            );
            await using var core = other.Core();
            Assert.Null(await core.DataSubjects.FindAsync(personId));
            // Migrations came with the clone.
            await using var health = other.Health();
            Assert.Empty(health.Resources);
            Assert.NotEqual(Guid.Empty, other.HouseholdId);
        }
        finally
        {
            other.Dispose();
        }

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM pg_database WHERE datname = @name";
        command.Parameters.AddWithValue("name", otherDatabase);
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }
}
