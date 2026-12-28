using System.Text.RegularExpressions;
using Npgsql;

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

    /// <summary>The guide's command to end restored sessions and links matches the current schema.</summary>
    /// <returns>A task that completes when the command has run.</returns>
    [DbFact]
    public async Task Restore_guide_access_command_runs_against_the_schema()
    {
        var command = Regex.Match(Read("docs", "restore-and-migrate.md"), "-c \"(UPDATE core\\.mobile_session[^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(command);

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await Execute(connection, command);
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", .. path]));
}
