using Npgsql;

namespace Sailfold.Tests;

/// <summary>Checks against a migrated database what keeps a failed gateway install from changing it.</summary>
public sealed class GatewayInstallDatabaseTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>A statement that fails late in <c>gateway-role.sql</c> leaves the role's password and grants as they were.</summary>
    /// <returns>A task that completes when the checks have run.</returns>
    [DbFact]
    public async Task A_failing_role_statement_changes_neither_the_password_nor_a_grant()
    {
        await using var connection = await Open(fx.ConnectionString!);
        await GatewayRoleGrantTests.RequireCreateRole(connection);

        var role = "gateway_test_" + Guid.NewGuid().ToString("N")[..12];
        var oldPassword = Guid.NewGuid().ToString("N");
        var newPassword = Guid.NewGuid().ToString("N");
        var script = File.ReadAllText(Path.Combine(TestRepository.Root(), "scripts", "sql", "gateway-role.sql"))
            // Only a superuser may also reset the role's attributes, so the test sets the password alone.
            .Replace("ALTER ROLE __ROLE__ LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD", "ALTER ROLE __ROLE__ PASSWORD")
            .Replace("__ROLE__", role)
            .Replace("__DB__", connection.Database);
        try
        {
            await Execute(connection, script.Replace("__PASSWORD__", oldPassword));
            // A grant the script would put back if any of it were kept.
            await Execute(connection, $"REVOKE SELECT ON core.source_document FROM {role}");

            var failing = script.Replace("__PASSWORD__", newPassword)
                .Replace("\nCOMMIT;", "\nGRANT SELECT ON finance.table_from_a_pending_migration TO " + role + ";\nCOMMIT;");
            await using (var installer = await Open(fx.ConnectionString!))
            {
                var refused = await Assert.ThrowsAsync<PostgresException>(() => Execute(installer, failing));
                Assert.Equal(PostgresErrorCodes.UndefinedTable, refused.SqlState);
            }

            await using var check = new NpgsqlCommand($"SELECT has_table_privilege('{role}', 'core.source_document', 'SELECT')", connection);
            Assert.False((bool)(await check.ExecuteScalarAsync())!);

            var login = new NpgsqlConnectionStringBuilder(fx.ConnectionString) { Username = role, Password = oldPassword };
            await using (await Open(login.ConnectionString!)) { }
            login.Password = newPassword;
            var rejected = await Record.ExceptionAsync(async () => await (await Open(login.ConnectionString!)).DisposeAsync());
            Assert.True(
                rejected is not null,
                "The test server accepted the password that the failed script tried to set. It is most likely using 'trust' "
                    + "authentication, which accepts any password. Next step: set scram-sha-256 for this host in pg_hba.conf, reload the server and rerun."
            );
            Assert.Equal(PostgresErrorCodes.InvalidPassword, Assert.IsType<PostgresException>(rejected).SqlState);
        }
        finally
        {
            await Execute(
                connection,
                $"""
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

    /// <summary>
    /// The installers' list of migrations in the checkout matches what a fully migrated database records, so an up-to-date
    /// database is never refused and a missing migration is seen.
    /// </summary>
    /// <returns>A task that completes when the checks have run.</returns>
    [DbFact]
    public async Task Installer_migration_check_matches_a_migrated_database()
    {
        var root = TestRepository.Root();
        var helper = Path.Combine(root, "scripts", "gateway-install-steps.ps1").Replace("'", "''");
        var wrapper = Path.Combine(Path.GetTempPath(), $"sailfold-migrations-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(
            wrapper,
            $"""
            . '{helper}'
            Get-SailfoldExpectedMigration -RepoRoot '{root.Replace("'", "''")}'
            '-- query'
            Get-SailfoldAppliedMigrationSql
            """,
            TestContext.Current.CancellationToken
        );
        try
        {
            var (exitCode, output, error) = await PwshScript.RunAsync(wrapper);
            Assert.True(exitCode == 0, error);
            var parts = output.ReplaceLineEndings("\n").Split("-- query\n");
            var expected = parts[0].Split('\n', StringSplitOptions.RemoveEmptyEntries);

            await using var connection = await Open(fx.ConnectionString!);
            var applied = new List<string>();
            await using (var command = new NpgsqlCommand(parts[1], connection))
            await using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
            {
                while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                    applied.Add(reader.GetString(0));
            }

            Assert.Equal(expected.Order(StringComparer.Ordinal), applied.Order(StringComparer.Ordinal));
        }
        finally
        {
            File.Delete(wrapper);
        }
    }

    private static async Task<NpgsqlConnection> Open(string connectionString)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
