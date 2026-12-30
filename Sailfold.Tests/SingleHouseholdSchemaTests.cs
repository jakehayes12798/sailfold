using Sailfold.Data;
using Sailfold.Lens.Bills.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// One database belongs to one household (ADR-0025): no table but <c>household</c> may carry a household key or a household
/// policy.
/// </summary>
public sealed class SingleHouseholdSchemaTests(DbFixture fx) : IClassFixture<DbFixture>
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
