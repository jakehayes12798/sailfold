using System.Text.RegularExpressions;
using Npgsql;
using Sailfold.Data;

namespace Sailfold.Tests;

/// <summary>What the role scripts and the restore guide put right on a database restored without its privileges.</summary>
public sealed class RestoreHardeningTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly string[] Functions =
    [
        "core.prune_old_records(text)",
        "health.blank_deleted_person_log_content(uuid)",
    ];

    /// <summary>Both role scripts take the default right to run the log maintenance functions away again.</summary>
    /// <param name="script">The role script under <c>scripts/sql</c>.</param>
    /// <returns>A task that completes when the check has run.</returns>
    [DbTheory]
    [InlineData("gateway-role.sql")]
    [InlineData("backup-role.sql")]
    public async Task Role_script_limits_the_log_functions_again(string script)
    {
        var sql = Read("scripts", "sql", script);
        // Only the function statements: creating roles needs rights the test login does not have.
        var statements = script == "backup-role.sql"
            ? Regex.Match(sql, @"DO \$\$ BEGIN\s+IF to_regprocedure.*?END \$\$;", RegexOptions.Singleline).Value
            : string.Concat(Regex.Matches(sql, @"^REVOKE ALL ON FUNCTION [^\r\n]+;", RegexOptions.Multiline).Select(m => m.Value));
        Assert.NotEmpty(statements);

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        foreach (var function in Functions)
            await Execute(connection, $"GRANT EXECUTE ON FUNCTION {function} TO PUBLIC");

        await Execute(connection, statements);

        foreach (var function in Functions)
        {
            await using var check = new NpgsqlCommand($"SELECT has_function_privilege('public', '{function}', 'EXECUTE')", connection);
            Assert.False((bool)(await check.ExecuteScalarAsync())!, $"Any role can still run {function} after {script}.");
        }
    }

    /// <summary>The guide's command to end restored sessions, shares and links matches the current schema.</summary>
    /// <returns>A task that completes when the command has run.</returns>
    [DbFact]
    public async Task Restore_guide_access_command_runs_against_the_schema()
    {
        var command = Regex.Match(Read("docs", "restore-and-migrate.md"), "-c \"(UPDATE core\\.mobile_session[^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(command);

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();

        Guid owner = Guid.NewGuid(), grantee = Guid.NewGuid(), goal = Guid.NewGuid(), vehicle = Guid.NewGuid();
        await using (var db = fx.Core())
        {
            db.Add(new DataSubject { Id = owner, DisplayName = "Synthetic Owner" });
            db.Add(new DataSubject { Id = grantee, DisplayName = "Synthetic Grantee" });
            await db.SaveChangesAsync();
        }
        await Execute(connection, $"""
            INSERT INTO core.access_grant (id, subject_id, grantee_id, domain, includes_sensitive, level, created_at, updated_at)
            VALUES (gen_random_uuid(), '{owner}', '{grantee}', 'finance', false, 'read', now(), now());
            INSERT INTO core.goal (id, owner_person_id, title, title_key, target, unit, period, weekdays, time_zone, starts_on, created_at, created_by, updated_at)
            VALUES ('{goal}', '{owner}', 'Synthetic goal', 'synthetic goal', 1, 'times', 'day', 127, 'UTC', current_date, now(), 'test', now());
            INSERT INTO core.goal_share (id, goal_id, grantee_person_id, created_at, created_by, updated_at)
            VALUES (gen_random_uuid(), '{goal}', '{grantee}', now(), '{owner}', now());
            INSERT INTO core.commitment (id, owner_person_id, title, title_key, status, visibility, shared_with, created_at, updated_at)
            VALUES (gen_random_uuid(), '{owner}', 'Synthetic task', 'synthetic task', 'open', 'selected', ARRAY['{grantee}']::uuid[], now(), now());
            INSERT INTO core.connected_mailbox (id, owner_person_id, alias, is_shared, token_secret_id, connected_at, created_at, updated_at)
            VALUES (gen_random_uuid(), '{owner}', 'synthetic', true, 'synthetic-secret-id', now(), now(), now());
            INSERT INTO vehicles.vehicle (id, owner_person_id, name, name_key, distance_unit, created_at, updated_at)
            VALUES ('{vehicle}', '{owner}', 'Synthetic car', 'synthetic car', 'mi', now(), now());
            INSERT INTO vehicles.vehicle_driver (vehicle_id, person_id, created_at, updated_at)
            VALUES ('{vehicle}', '{grantee}', now(), now());
            INSERT INTO core.named_location (id, owner_person_id, name, latitude, longitude, is_shared, created_at, updated_at)
            VALUES (gen_random_uuid(), '{owner}', 'place {vehicle.ToString()[..8]}', 0, 0, true, now(), now());
            """);

        await Execute(connection, command);

        await using var check = new NpgsqlCommand($"""
            SELECT (SELECT count(*) FROM core.access_grant WHERE revoked_at IS NULL)
                 + (SELECT count(*) FROM core.goal_share WHERE revoked_at IS NULL)
                 + (SELECT count(*) FROM core.commitment WHERE visibility <> 'private' OR shared_with <> ARRAY[]::uuid[])
                 + (SELECT count(*) FROM core.connected_mailbox WHERE is_shared)
                 + (SELECT count(*) FROM vehicles.vehicle_driver)
                 + (SELECT count(*) FROM core.named_location WHERE is_shared)
            """, connection);
        Assert.Equal(0L, (long)(await check.ExecuteScalarAsync())!);
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", .. path]));
}
