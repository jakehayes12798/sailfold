using Sailfold.Lens.SmartHome;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

public sealed class SmartHomeWorkerTests
{
    /// <summary>Fails every sync the way a timed-out dependency does: a cancellation nobody asked for.</summary>
    private sealed class TimingOutFactory : IDbContextFactory<SmartHomeDbContext>
    {
        private int _calls;

        public TaskCompletionSource SecondCall { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SmartHomeDbContext CreateDbContext()
        {
            if (Interlocked.Increment(ref _calls) == 2)
                SecondCall.TrySetResult();
            throw new TaskCanceledException("synthetic timeout");
        }
    }

    [Fact]
    public async Task The_worker_survives_a_cancellation_that_is_not_shutdown_and_still_stops_cleanly()
    {
        var factory = new TimingOutFactory();
        var options = new SmartHomeOptions { SyncInterval = TimeSpan.FromMilliseconds(20) };
        using var client = FakeHomeAssistant.Client();
        var sync = new SmartHomeSync(
            factory,
            options,
            client,
            null!,
            new SmartHomeGate(),
            TimeProvider.System
        );
        using var worker = new SmartHomeSyncWorker(sync, options);

        await worker.StartAsync(CancellationToken.None);
        var first = await Task.WhenAny(
            factory.SecondCall.Task,
            worker.ExecuteTask!,
            Task.Delay(TimeSpan.FromSeconds(10))
        );

        Assert.Same(factory.SecondCall.Task, first);
        await worker.StopAsync(CancellationToken.None);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }
}
