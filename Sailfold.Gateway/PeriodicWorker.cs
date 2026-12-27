namespace Sailfold.Gateway;

/// <summary>Runs one pass at start and then on a fixed interval, so a failed pass never stops the schedule.</summary>
internal abstract class PeriodicWorker(TimeProvider time, ILogger logger, TimeSpan interval)
    : BackgroundService
{
    /// <summary>Gets the clock the schedule runs on.</summary>
    protected TimeProvider Clock => time;

    /// <summary>Gets what a failed pass could not do and what the operator should check.</summary>
    protected abstract string FailureHelp { get; }

    /// <summary>Does one pass of the work.</summary>
    /// <param name="cancellationToken">Signalled when the Gateway is stopping.</param>
    protected abstract Task RunPassAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval, time);
        try
        {
            do
            {
                try
                {
                    await RunPassAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(
                        ex,
                        "{Worker} pass failed. {FailureHelp} It is retried in {Interval}.",
                        GetType().Name,
                        FailureHelp,
                        interval
                    );
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
