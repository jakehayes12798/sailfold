using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Data;

/// <summary>A table that could not be pruned.</summary>
/// <param name="Table">The schema-qualified table.</param>
/// <param name="Cause">What the database or the connection reported.</param>
/// <param name="NextStep">What the operator should do.</param>
/// <param name="Error">The exception, for the log.</param>
public sealed record PruningFailure(string Table, string Cause, string NextStep, Exception Error);

/// <summary>What one pruning pass removed and what it could not.</summary>
/// <param name="Removed">Rows removed, by schema-qualified table.</param>
/// <param name="Failures">The tables that failed.</param>
public sealed record PruningResult(IReadOnlyDictionary<string, long> Removed, IReadOnlyList<PruningFailure> Failures);

/// <summary>
/// Removes operational records past their retention period (ADR-0024). The periods and what is kept are decided by the database
/// function <c>core.prune_old_records</c>, the only way an append-only table loses rows.
/// </summary>
/// <param name="coreFactory">The core database.</param>
public sealed class RecordPruning(IDbContextFactory<CoreDbContext> coreFactory)
{
    /// <summary>The tables the database function prunes.</summary>
    public static IReadOnlyList<string> Tables { get; } =
    [
        "finance.ingest_run",
        "health.ingest_run",
        "smarthome.sync_run",
        "integrations.inbound_event",
        "core.access_log",
        "mobile.monitor_event",
        "core.location_observation",
    ];

    /// <summary>Prunes every table, each in its own transaction, so one failure does not hold back the others.</summary>
    /// <param name="cancellationToken">Cancels the pass.</param>
    /// <returns>The rows removed and the tables that failed.</returns>
    public async Task<PruningResult> PruneAsync(CancellationToken cancellationToken = default)
    {
        var removed = new Dictionary<string, long>();
        var failures = new List<PruningFailure>();
        foreach (var table in Tables)
        {
            try
            {
                await using var db = await coreFactory.CreateDbContextAsync(cancellationToken);
                removed[table] = table == "core.location_observation"
                    ? await db.Database.ExecuteSqlAsync(
                        $"""
                        DELETE FROM core.location_observation o
                        WHERE o.observed_at < now() - interval '24 hours'
                            OR NOT EXISTS (
                                SELECT 1 FROM mobile.session s
                                JOIN core.person_account a ON a.id = s.account_id AND a.person_id = s.person_id
                                WHERE s.id = o.session_id AND s.revoked_at IS NULL
                            )
                        """, cancellationToken)
                    : await db
                    .Database.SqlQuery<long>($"""SELECT core.prune_old_records({table}) AS "Value" """)
                    .SingleAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                var cause = ex.GetBaseException();
                failures.Add(new PruningFailure(table, cause.Message, NextStepFor(cause), ex));
            }
        }
        return new PruningResult(removed, failures);
    }

    private static string NextStepFor(Exception cause) =>
        (cause as PostgresException)?.SqlState switch
        {
            PostgresErrorCodes.UndefinedFunction or PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName =>
                "Apply the database migrations by running the Gateway with --migrate.",
            PostgresErrorCodes.InsufficientPrivilege =>
                "Re-run scripts/install-gateway-service.ps1 (or scripts/linux/install-gateway-service.ps1) so the Gateway's database role gets its grants.",
            null => "Check that PostgreSQL is running and that the Gateway's database connection string is correct.",
            _ => "Read the full error in the Gateway log, fix the cause in PostgreSQL, and restart the Gateway to retry at once.",
        };
}
