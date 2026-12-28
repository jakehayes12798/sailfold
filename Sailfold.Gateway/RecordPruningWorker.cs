using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>Removes operational records past their retention period at start and then daily (ADR-0024).</summary>
internal sealed class RecordPruningWorker(
    RecordPruning pruning,
    TimeProvider time,
    ILogger<RecordPruningWorker> logger
) : PeriodicWorker(time, logger, TimeSpan.FromDays(1))
{
    /// <inheritdoc />
    protected override string FailureHelp =>
        "Old records were not removed. Check the database connection and that the database migrations are applied.";

    /// <inheritdoc />
    protected override async Task RunPassAsync(CancellationToken cancellationToken)
    {
        var result = await pruning.PruneAsync(cancellationToken);
        foreach (var failure in result.Failures)
            logger.LogError(
                failure.Error,
                "Old records in {Table} were not removed: {Cause} {NextStep} It is retried in a day.",
                failure.Table,
                failure.Cause,
                failure.NextStep
            );
        foreach (var (table, count) in result.Removed)
            if (count > 0)
                logger.LogInformation("Removed {Count} rows past their retention period from {Table}.", count, table);
    }
}
