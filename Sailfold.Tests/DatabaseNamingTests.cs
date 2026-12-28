using Sailfold.Data;
using Sailfold.Lens.Bills.Services;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Every table the migrations create follows the naming and timestamp rules of <c>docs/standards/database.md</c>.</summary>
/// <param name="fx">A freshly migrated scratch database.</param>
public sealed class DatabaseNamingTests(DbFixture fx) : IClassFixture<DbFixture>
{
    // One row for each broken rule: what is wrong and where. An append-only table is one whose triggers refuse changes.
    private const string Violations =
        """
        WITH tables AS (
            SELECT c.oid, n.nspname AS schema_name, c.relname AS table_name,
                   n.nspname || '.' || c.relname AS full_name,
                   EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = c.oid AND t.tgname LIKE '%no\_update\_or\_delete') AS append_only
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p', 'v', 'm') AND c.relname <> '__ef_migrations_history'
              AND n.nspname NOT IN ('information_schema', 'public') AND n.nspname NOT LIKE 'pg\_%'
        ), columns AS (
            SELECT t.full_name, a.attname::text AS column_name, format_type(a.atttypid, a.atttypmod) AS type, a.attnotnull
            FROM tables t JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum > 0 AND NOT a.attisdropped
        )
        SELECT 'schema is not snake_case: ' || schema_name FROM tables WHERE schema_name !~ '^[a-z][a-z0-9]*(_[a-z0-9]+)*$'
        UNION SELECT 'table is not snake_case: ' || full_name FROM tables WHERE table_name !~ '^[a-z][a-z0-9]*(_[a-z0-9]+)*$'
        UNION SELECT 'table repeats its schema name: ' || full_name FROM tables
            WHERE table_name = schema_name OR starts_with(table_name, schema_name || '_')
        UNION SELECT 'column is not snake_case: ' || full_name || '.' || column_name FROM columns
            WHERE column_name !~ '^[a-z][a-z0-9]*(_[a-z0-9]+)*$'
        UNION SELECT 'column is not timestamptz: ' || full_name || '.' || column_name FROM columns
            WHERE type LIKE 'timestamp%without time zone'
        UNION SELECT 'table has no required timestamptz created_at: ' || full_name FROM tables t
            WHERE NOT EXISTS (SELECT 1 FROM columns c WHERE c.full_name = t.full_name AND c.column_name = 'created_at'
                                  AND c.type = 'timestamp with time zone' AND c.attnotnull)
        UNION SELECT 'table whose rows change has no required timestamptz updated_at: ' || full_name FROM tables t
            WHERE NOT append_only
              AND NOT EXISTS (SELECT 1 FROM columns c WHERE c.full_name = t.full_name AND c.column_name = 'updated_at'
                                  AND c.type = 'timestamp with time zone' AND c.attnotnull)
        ORDER BY 1
        """;

    /// <summary>No table or column of the migrated database breaks a rule.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task The_migrated_database_follows_the_naming_rules()
    {
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await new BillHistory(source).MigrateAsync();
        await using var connection = await source.OpenConnectionAsync();

        var violations = await ReadAsync(connection);

        Assert.True(
            violations.Count == 0,
            $"The database breaks docs/standards/database.md: {string.Join("; ", violations)}. Next step: rename or add the column in a new migration."
        );
    }

    /// <summary>A deliberately wrong table is reported once for every rule it breaks.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_wrong_table_fails_the_naming_check()
    {
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await using var connection = await source.OpenConnectionAsync();
        // Rolled back, so the other test never sees it.
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var create = new NpgsqlCommand(
            """CREATE TABLE core."core_BadName" ("CreatedAt" timestamptz, seen_at timestamp)""", connection, transaction))
            await create.ExecuteNonQueryAsync();

        var violations = await ReadAsync(connection);

        Assert.Equal(
            [
                "column is not snake_case: core.core_BadName.CreatedAt",
                "column is not timestamptz: core.core_BadName.seen_at",
                "table has no required timestamptz created_at: core.core_BadName",
                "table is not snake_case: core.core_BadName",
                "table repeats its schema name: core.core_BadName",
                "table whose rows change has no required timestamptz updated_at: core.core_BadName",
            ],
            violations.Order(StringComparer.Ordinal)
        );
    }

    /// <summary>A change to a row moves its <c>updated_at</c> and leaves its <c>created_at</c>.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_changed_row_moves_updated_at()
    {
        var person = fx.NewPerson();
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await using var command = source.CreateCommand(
            $"UPDATE core.data_subject SET display_name = display_name || ' renamed' WHERE id = '{person.Id}' RETURNING updated_at > created_at");

        Assert.True((bool)(await command.ExecuteScalarAsync())!);
    }

    /// <summary>The append-only list the model uses matches the tables whose triggers refuse changes.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task The_append_only_tables_are_the_ones_whose_triggers_refuse_changes()
    {
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await using var command = source.CreateCommand(
            """
            SELECT n.nspname || '.' || c.relname FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace WHERE t.tgname LIKE '%no\_update\_or\_delete'
            """);
        var tables = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));

        Assert.Equal(DatabaseNaming.AppendOnlyTables.Order(StringComparer.Ordinal), tables.Order(StringComparer.Ordinal));
    }

    private static async Task<List<string>> ReadAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(Violations, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var violations = new List<string>();
        while (await reader.ReadAsync())
            violations.Add(reader.GetString(0));
        return violations;
    }
}
