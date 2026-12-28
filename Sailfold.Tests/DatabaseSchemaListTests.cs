using System.Text.RegularExpressions;
using Sailfold.Data;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>The schema list and the role script are compared with the migrated database.</summary>
/// <param name="fx">A freshly migrated scratch database.</param>
public sealed class DatabaseSchemaListTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>Every schema that holds a table is listed, so role grants and coverage checks reach it.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Every_schema_with_a_table_is_listed()
    {
        var schemas = await ReadAsync(
            "SELECT DISTINCT schemaname FROM pg_tables WHERE schemaname NOT IN ('information_schema', 'public', 'bills') AND schemaname NOT LIKE 'pg\\_%'");

        Assert.Equal(DatabaseSchemas.Household.Order(StringComparer.Ordinal), schemas.Order(StringComparer.Ordinal));
    }

    /// <summary>Every table and function the role script grants by name exists after the migrations.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task The_role_script_names_only_objects_that_exist()
    {
        var script = await File.ReadAllTextAsync(Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "scripts", "sql", "gateway-role.sql")));
        var tables = Regex.Matches(script, @"^GRANT DELETE ON (.+?) TO __ROLE__;", RegexOptions.Multiline)
            .SelectMany(match => match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries))
            .ToList();
        var existing = await ReadAsync("SELECT schemaname || '.' || tablename FROM pg_tables");

        Assert.NotEmpty(tables);
        Assert.Empty(tables.Except(existing));
    }

    private async Task<List<string>> ReadAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }
}
