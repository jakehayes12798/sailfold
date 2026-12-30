using System.Text.RegularExpressions;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// Gives each database test class its own database, so classes run in parallel and never see each other's rows. One
/// template per test process is migrated once and cloned for each class. Every database made here is named
/// <c>&lt;scratch database&gt;_run&lt;run id&gt;_&lt;t or number&gt;</c>, and only databases with that shape are ever dropped.
/// </summary>
/// <remarks>
/// A process holds an advisory lock on its run id for as long as it lives. A later process drops the databases of any
/// run whose lock it can take, which removes what a killed or crashed run left behind without touching a live one.
/// </remarks>
internal static partial class ScratchDatabases
{
    private static readonly string RunId = Guid.NewGuid().ToString("N")[..8];
    private static readonly Lock Gate = new();
    private static NpgsqlConnection? _runLock;
    private static string? _template;
    private static int _clones;

    [GeneratedRegex("^(?<stem>.+)_run(?<run>[0-9a-f]{8})_(t|[0-9]+)$")]
    private static partial Regex ScratchName();

    /// <summary>The name of one database of a run. The scratch name is cut so the result fits PostgreSQL's 63 characters.</summary>
    /// <param name="scratch">The database named by SAILFOLD_TEST_DB.</param>
    /// <param name="runId">Eight hexadecimal characters that identify the test process.</param>
    /// <param name="suffix"><c>t</c> for the template, otherwise the clone's number.</param>
    /// <returns>A name that still contains "test" whenever <paramref name="scratch"/> does within its first 40 characters.</returns>
    internal static string Name(string scratch, string runId, string suffix) =>
        $"{Stem(scratch)}_run{runId}_{suffix}";

    /// <summary>The run id in <paramref name="database"/> if this class made it for <paramref name="scratch"/>, otherwise null.</summary>
    /// <param name="database">A database name found on the server.</param>
    /// <param name="scratch">The database named by SAILFOLD_TEST_DB.</param>
    /// <returns>The run id, or null for any database that must be left alone.</returns>
    internal static string? RunOf(string database, string scratch)
    {
        var match = ScratchName().Match(database);
        return match.Success && match.Groups["stem"].Value == Stem(scratch)
            ? match.Groups["run"].Value
            : null;
    }

    /// <summary>The locale of scripts/database-locale.ps1, so tests sort and compare as a host does.</summary>
    private const string Locale = "TEMPLATE template0 ENCODING 'UTF8' LOCALE_PROVIDER builtin BUILTIN_LOCALE 'C.UTF-8'";

    private static string Stem(string scratch) => scratch.Length > 40 ? scratch[..40] : scratch;

    /// <summary>Creates a migrated, empty database for one test class.</summary>
    /// <param name="scratchConnectionString">The connection string named by SAILFOLD_TEST_DB.</param>
    /// <param name="migrate">Applies every migration to the database at the given connection string.</param>
    /// <returns>A connection string for the new database.</returns>
    /// <exception cref="InvalidOperationException">The role cannot create databases.</exception>
    public static string Create(string scratchConnectionString, Action<string> migrate)
    {
        var scratch = new NpgsqlConnectionStringBuilder(scratchConnectionString).Database!;
        // Cloning needs the template to have no other session, so clones are made one at a time.
        lock (Gate)
        {
            try
            {
                if (_runLock is null)
                    TakeRunLock(scratchConnectionString, scratch);
                if (_template is null)
                {
                    var template = Name(scratch, RunId, "t");
                    Execute($"CREATE DATABASE {Quote(template)} {Locale}");
                    var templateConnectionString = For(scratchConnectionString, template);
                    migrate(templateConnectionString);
                    ClearPool(templateConnectionString);
                    _template = template;
                }

                var clone = Name(scratch, RunId, (++_clones).ToString());
                Execute($"CREATE DATABASE {Quote(clone)} TEMPLATE {Quote(_template)}");
                return For(scratchConnectionString, clone);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                throw new InvalidOperationException(CannotCreate(scratch, ex.MessageText), ex);
            }
        }
    }

    /// <summary>Creates a database with no tables, for a test that applies migrations itself. Drop it with <see cref="Drop">Drop</see>.</summary>
    /// <param name="scratchConnectionString">The connection string named by SAILFOLD_TEST_DB.</param>
    /// <returns>A connection string for the new database.</returns>
    /// <exception cref="InvalidOperationException">The role cannot create databases.</exception>
    public static string CreateEmpty(string scratchConnectionString)
    {
        var scratch = new NpgsqlConnectionStringBuilder(scratchConnectionString).Database!;
        lock (Gate)
        {
            try
            {
                if (_runLock is null)
                    TakeRunLock(scratchConnectionString, scratch);
                var name = Name(scratch, RunId, (++_clones).ToString());
                Execute($"CREATE DATABASE {Quote(name)} {Locale}");
                return For(scratchConnectionString, name);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                throw new InvalidOperationException(CannotCreate(scratch, ex.MessageText), ex);
            }
        }
    }

    /// <summary>What to tell someone whose test role may not create databases.</summary>
    /// <param name="scratch">The database named by SAILFOLD_TEST_DB.</param>
    /// <param name="cause">PostgreSQL's message.</param>
    /// <returns>The error message.</returns>
    internal static string CannotCreate(string scratch, string cause) =>
        $"Could not create a database for a test class from '{scratch}': {cause}. Each database test class gets its own database, so the role in {DbFactAttribute.Variable} needs CREATEDB (and not SUPERUSER). Next step: run scripts/create-test-database.ps1 -Run, which sets up such a role, or point {DbFactAttribute.Variable} at one. Never add CREATEDB to the application's role.";

    /// <summary>Drops a database made by <see cref="Create">Create</see>.</summary>
    /// <param name="connectionString">The connection string <see cref="Create">Create</see> returned.</param>
    public static void Drop(string connectionString)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database!;
        ClearPool(connectionString);
        lock (Gate)
        {
            try
            {
                // A plain drop stops an autovacuum worker by itself. FORCE cannot: a role that is not a superuser may not
                // terminate one, and the whole statement fails.
                Execute($"DROP DATABASE IF EXISTS {Quote(database)}");
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ObjectInUse)
            {
                // FORCE only ends sessions on this run's own clone, such as a pool a test opened with other settings.
                Execute($"DROP DATABASE IF EXISTS {Quote(database)} WITH (FORCE)");
            }
        }
    }

    private static void TakeRunLock(string scratchConnectionString, string scratch)
    {
        var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(scratchConnectionString) { Pooling = false }.ConnectionString
        );
        connection.Open();
        _runLock = connection;
        Execute($"SELECT pg_advisory_lock(hashtextextended('{RunId}', 0))");

        var found = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT datname FROM pg_database WHERE pg_get_userbyid(datdba) = current_user";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                found.Add(reader.GetString(0));
        }

        foreach (var run in found.GroupBy(d => RunOf(d, scratch)).Where(g => g.Key is not null && g.Key != RunId))
        {
            using var tryLock = connection.CreateCommand();
            tryLock.CommandText = $"SELECT pg_try_advisory_lock(hashtextextended('{run.Key}', 0))";
            if (tryLock.ExecuteScalar() is not true)
                continue;
            foreach (var database in run)
            {
                try
                {
                    Execute($"DROP DATABASE IF EXISTS {Quote(database)}");
                }
                catch (PostgresException ex)
                {
                    // Someone is looking at a leftover database: it is harmless, so keep it for a later run.
                    Console.WriteLine($"Left the old test database '{database}' in place: {ex.MessageText}");
                }
            }
            Execute($"SELECT pg_advisory_unlock(hashtextextended('{run.Key}', 0))");
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => DropTemplate();
    }

    private static void DropTemplate()
    {
        try
        {
            if (_template is not null)
                Execute($"DROP DATABASE IF EXISTS {Quote(_template)}");
        }
        catch (Exception ex)
        {
            // The next run drops it, so the exit is not worth failing.
            Console.WriteLine($"Could not drop the test template database '{_template}': {ex.Message}. The next test run removes it.");
        }
    }

    private static void Execute(string sql)
    {
        using var command = _runLock!.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string For(string connectionString, string database) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Database = database }.ConnectionString;

    private static void ClearPool(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        NpgsqlConnection.ClearPool(connection);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
