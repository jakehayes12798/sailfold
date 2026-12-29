using System.Text.RegularExpressions;
using Sailfold.Data;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Applies <c>scripts/sql/gateway-role.sql</c> to a migrated database and checks what the role it makes can do.</summary>
public sealed partial class GatewayRoleGrantTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly string[] Schemas =
        [.. DatabaseSchemas.Household.Append("bills").Order(StringComparer.Ordinal)];

    private static readonly string[] AppendOnly =
    [
        "calls.audit", "commitments.event", "core.access_log", "core.attachment_audit", "core.grant_event",
        "finance.change_log", "health.change_log", "mobile.monitor_event", "pets.change_log",
    ];

    private static readonly string[] ReadOnly =
        ["bills.observations", "core.guardianship", "core.household", "core.person_account"];

    private static readonly string[] Deletable =
    [
        "calls.recording", "core.access_grant", "core.attachment", "core.care_reminder", "core.fact_claim", "core.fact_conflict",
        "core.source_document", "finance.credit_report", "finance.liability", "health.connection", "health.ingest_run",
        "health.provider", "health.resource", "mail.mailbox", "media.watch_list_entry", "notifications.host_alert_delivery",
        "notifications.push_delivery", "notifications.push_registration", "pets.pet_alias", "vehicles.vehicle_driver",
        "weather.location", "wellness.usage_app", "wellness.usage_day",
    ];

    private static readonly string[] Functions =
    [
        "core.prune_old_records(text)",
        "health.blank_deleted_person_log_content(uuid)",
    ];

    [GeneratedRegex(@"^ALTER ROLE __ROLE__ [^\r\n]*PASSWORD '__PASSWORD__';", RegexOptions.Multiline)]
    private static partial Regex PasswordStatement();

    /// <summary>Every table and log function gives the role exactly the rights listed here, also after the script runs twice.</summary>
    /// <returns>A task that completes when the checks have run.</returns>
    [DbFact]
    public async Task Role_script_grants_exactly_the_expected_privileges()
    {
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(fx.ConnectionString) { Pooling = false }.ConnectionString
        );
        await connection.OpenAsync();
        await RequireCreateRole(connection);

        // The Bills Lens makes its schema outside the migrations the fixture runs.
        await Execute(connection, "CREATE SCHEMA IF NOT EXISTS bills; CREATE TABLE IF NOT EXISTS bills.observations (id bigint)");

        var role = "gateway_test_" + Guid.NewGuid().ToString("N")[..12];
        try
        {
            var script = File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "scripts", "sql", "gateway-role.sql")
            );
            // Only a superuser may run the statement that resets the role's attributes and password.
            Assert.Single(PasswordStatement().Matches(script));
            script = PasswordStatement()
                .Replace(script, "")
                .Replace("__ROLE__", role)
                .Replace("__DB__", connection.Database);
            await Execute(connection, script);
            await Execute(connection, script);

            await AssertSchemas(connection, role);
            await AssertTables(connection, role);
            await AssertColumnsAndFunctions(connection, role);
            await AssertStatements(connection, role);
        }
        finally
        {
            await Execute(
                connection,
                $"""
                RESET ROLE;
                DO $$ BEGIN
                    IF EXISTS (SELECT FROM pg_roles WHERE rolname = '{role}') THEN
                        GRANT {role} TO CURRENT_USER WITH INHERIT TRUE, SET TRUE;
                        DROP OWNED BY {role};
                        DROP ROLE {role};
                    END IF;
                END $$;
                """
            );
        }
    }

    private static async Task RequireCreateRole(NpgsqlConnection connection)
    {
        var canCreate = await Scalar(connection, "SELECT rolcreaterole OR rolsuper FROM pg_roles WHERE rolname = current_user");
        var message =
            $"The login in {DbFactAttribute.Variable} may not create roles, so scripts/sql/gateway-role.sql cannot be applied. Next step: give the scratch test login CREATEROLE (never the application's role), as .github/workflows/ci.yml does.";
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            Assert.True(canCreate, message);
        else
            Assert.SkipUnless(canCreate, message);
    }

    /// <summary>A schema added by a migration but not named in the script would leave the installed gateway without it.</summary>
    private static async Task AssertSchemas(NpgsqlConnection connection, string role)
    {
        var found = await Rows(
            connection,
            """
            SELECT nspname FROM pg_namespace
            WHERE nspname NOT LIKE 'pg\_%' AND nspname NOT IN ('information_schema', 'public')
            ORDER BY nspname COLLATE "C"
            """
        );
        Assert.Equal(Schemas, found);
        foreach (var schema in Schemas)
        {
            Assert.True(await Scalar(connection, $"SELECT has_schema_privilege('{role}', '{schema}', 'USAGE')"), schema);
            Assert.False(await Scalar(connection, $"SELECT has_schema_privilege('{role}', '{schema}', 'CREATE')"), schema);
        }
    }

    private static async Task AssertTables(NpgsqlConnection connection, string role)
    {
        var tables = await Rows(
            connection,
            """
            SELECT schemaname || '.' || tablename FROM pg_tables
            WHERE schemaname NOT IN ('pg_catalog', 'information_schema')
            """
        );
        // A table the database guards against updates and deletes must be one this test treats as append-only.
        var guarded = await Rows(
            connection,
            """
            SELECT DISTINCT n.nspname || '.' || c.relname FROM pg_trigger t
            JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE t.tgname LIKE '%no\_update\_or\_delete'
            """
        );
        Assert.Empty(guarded.Except(AppendOnly));
        Assert.Empty(AppendOnly.Concat(ReadOnly).Concat(Deletable).Except(tables));

        var wrong = new List<string>();
        foreach (var table in tables)
        {
            var expected =
                ReadOnly.Contains(table) || table.Contains(".__ef_migrations", StringComparison.OrdinalIgnoreCase) ? "SELECT"
                : AppendOnly.Contains(table) ? "SELECT,INSERT"
                : "SELECT,INSERT,UPDATE" + (Deletable.Contains(table) ? ",DELETE" : "");
            var quoted = "\"" + table.Replace(".", "\".\"") + "\"";
            var actual = await Rows(
                connection,
                $"""
                SELECT p FROM unnest(ARRAY['SELECT','INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER']) WITH ORDINALITY AS u(p, n)
                WHERE has_table_privilege('{role}', '{quoted}', p) ORDER BY n
                """
            );
            if (string.Join(",", actual) != expected)
                wrong.Add($"{table}: expected {expected}, got {string.Join(",", actual)}");
        }
        Assert.True(wrong.Count == 0, "gateway-role.sql grants differ: " + string.Join("; ", wrong));
    }

    private static async Task AssertColumnsAndFunctions(NpgsqlConnection connection, string role)
    {
        var writable = await Rows(
            connection,
            $"""
            SELECT table_schema || '.' || table_name || '.' || column_name FROM information_schema.columns
            WHERE table_schema || '.' || table_name IN ('core.guardianship', 'core.household', 'core.person_account')
              AND (has_column_privilege('{role}', format('%I.%I', table_schema, table_name), column_name, 'UPDATE')
                OR has_column_privilege('{role}', format('%I.%I', table_schema, table_name), column_name, 'INSERT'))
            """
        );
        Assert.Equal(["core.person_account.updated_at"], writable);

        foreach (var function in Functions)
        {
            Assert.True(await Scalar(connection, $"SELECT has_function_privilege('{role}', '{function}', 'EXECUTE')"), function);
            Assert.False(await Scalar(connection, $"SELECT has_function_privilege('public', '{function}', 'EXECUTE')"), function);
        }
    }

    private static async Task AssertStatements(NpgsqlConnection connection, string role)
    {
        await Execute(connection, $"GRANT {role} TO CURRENT_USER WITH INHERIT TRUE, SET TRUE");
        await Execute(connection, $"SET ROLE {role}");

        // The lock MonitorTools takes before it changes a member's reminder monitor.
        await Execute(connection, "SELECT * FROM core.person_account FOR UPDATE");

        foreach (var statement in new[]
        {
            "UPDATE core.person_account SET login = login",
            "UPDATE core.person_account SET person_id = person_id",
            "INSERT INTO core.guardianship DEFAULT VALUES",
            "UPDATE core.household SET name = name",
            "DELETE FROM core.access_log",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, statement));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        await Execute(connection, "RESET ROLE");
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<bool> Scalar(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> Rows(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }
}
