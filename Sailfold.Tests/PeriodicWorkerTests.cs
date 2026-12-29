using Sailfold.Gateway;
using Microsoft.Extensions.Logging;

namespace Sailfold.Tests;

/// <summary>The schedule every Gateway background pass shares: a failed pass is logged and retried. No database.</summary>
public sealed class PeriodicWorkerTests
{
    /// <summary>A clock whose timer fires only when the test says so.</summary>
    private sealed class ManualTimerClock : TimeProvider
    {
        private TimerCallback? _callback;
        private object? _state;

        public TimeSpan Period { get; private set; }

        public void Tick() => _callback!(_state);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            (_callback, _state, Period) = (callback, state, period);
            return new Timer();
        }

        private sealed class Timer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() { }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class Errors : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                Messages.Add(formatter(state, exception) + " | " + exception?.Message);
        }
    }

    private sealed class FailsOnce(TimeProvider time, ILogger logger) : PeriodicWorker(time, logger, TimeSpan.FromHours(1))
    {
        private int _passes;

        public SemaphoreSlim Passed { get; } = new(0);

        protected override string FailureHelp => "Check the synthetic dependency.";

        protected override Task RunPassAsync(CancellationToken cancellationToken)
        {
            Passed.Release();
            return ++_passes == 1 ? throw new InvalidOperationException("synthetic pass failure") : Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_failed_pass_is_logged_with_its_cause_and_the_next_tick_runs_again()
    {
        var clock = new ManualTimerClock();
        var errors = new Errors();
        using var worker = new FailsOnce(clock, errors);
        var limit = TimeSpan.FromSeconds(15);

        await worker.StartAsync(CancellationToken.None);
        Assert.True(await worker.Passed.WaitAsync(limit), "The pass at start did not run.");
        clock.Tick();
        Assert.True(await worker.Passed.WaitAsync(limit), "No pass ran after the failed one.");
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromHours(1), clock.Period);
        var message = Assert.Single(errors.Messages);
        Assert.Contains("FailsOnce pass failed. Check the synthetic dependency. It is retried in 01:00:00.", message);
        Assert.Contains("synthetic pass failure", message);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully, "Stopping did not end the schedule cleanly.");
    }
}
