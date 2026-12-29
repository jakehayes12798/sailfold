using System.Diagnostics;
using System.Threading.Channels;
using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>
/// Stores changes to allowlisted entities as the hub pushes them (ADR-0023). Polling stays as the catch-up path: it runs each
/// time the subscription opens and on its timer, and a change seen by both is stored once. A pushed change never moves the
/// history cursor, so polling still reads anything the subscription missed.
/// </summary>
public sealed class SmartHomeLive(
    IDbContextFactory<SmartHomeDbContext> factory,
    SmartHomeOptions options,
    HomeAssistantLiveClient client,
    SmartHomeSync sync,
    ISecretStore secrets,
    SmartHomeGate gate,
    TimeProvider clock
)
{
    private const int MaxQueued = 10_000;

    private sealed record Target(
        Guid ConnectionId,
        string Origin,
        string SecretId,
        HashSet<string> Entities
    );

    private int _idleSessions;

    /// <summary>How many sessions have found nothing to read, so that a test can wait for that instead of sleeping.</summary>
    internal int IdleSessions => Volatile.Read(ref _idleSessions);

    /// <summary>
    /// Runs one subscription: waits until there is something to read, subscribes, catches up by polling, then stores what is
    /// pushed. Returns when the connection or allowlist changes, which closes the subscription; call it again to follow the change.
    /// </summary>
    /// <param name="subscribed">Called once the hub accepted the subscription.</param>
    /// <param name="ct">Shutdown.</param>
    /// <returns>A task that completes when the subscription is closed because something changed.</returns>
    /// <exception cref="HomeAssistantException">The subscription could not be opened or was lost.</exception>
    public async Task RunSessionAsync(Action? subscribed, CancellationToken ct)
    {
        var (target, changed) = await LoadAsync(ct);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct, changed);
        try
        {
            if (target is null)
            {
                // Nothing connected or allowlisted, so there is no reason to receive anything from the hub.
                Interlocked.Increment(ref _idleSessions);
                await Task.Delay(options.SyncInterval, session.Token);
                return;
            }
            await FollowAsync(target, changed, subscribed, session, ct);
        }
        catch (OperationCanceledException)
            when (changed.IsCancellationRequested && !ct.IsCancellationRequested) { }
    }

    private async Task FollowAsync(
        Target target,
        CancellationToken changed,
        Action? subscribed,
        CancellationTokenSource session,
        CancellationToken ct
    )
    {
        // The approval can be withdrawn after connecting.
        HomeAssistantAddress.RequireSavedOrigin(target.Origin, options.AllowedOrigins);
        var token = await secrets.ReadAsync(target.SecretId, session.Token);
        HomeAssistantSubscription subscription;
        try
        {
            subscription = await client.OpenAsync(
                target.Origin,
                token,
                target.Entities,
                session.Token
            );
        }
        catch (HomeAssistantException ex) when (ex.Failure == HomeAssistantFailure.Unauthorized)
        {
            // Polling gets the same answer and marks the connection as needing a new token.
            await sync.RunAsync(ct);
            throw;
        }
        using var _ = subscription;
        subscribed?.Invoke();

        // Read while catching up, so that the hub is not left waiting and nothing is missed in between.
        var queue = Channel.CreateBounded<HomeAssistantChange>(MaxQueued);
        var reading = ReadAsync(subscription, queue.Writer, session.Token);
        try
        {
            // Shutdown only: a change must not abandon a catch-up halfway.
            await sync.RunAsync(ct);
            var run = await StartRunAsync(target, session.Token);
            await foreach (var change in queue.Reader.ReadAllAsync(session.Token))
                await StoreAsync(target, run, change, changed, session.Token);
        }
        finally
        {
            await session.CancelAsync();
            await reading;
        }
    }

    // Never throws: what ended the subscription reaches the consumer through the queue.
    private static async Task ReadAsync(
        HomeAssistantSubscription subscription,
        ChannelWriter<HomeAssistantChange> queue,
        CancellationToken ct
    )
    {
        try
        {
            while (true)
                await queue.WriteAsync(await subscription.ReadAsync(ct), ct);
        }
        catch (Exception ex)
        {
            queue.TryComplete(ex);
        }
    }

    private async Task<(Target?, CancellationToken)> LoadAsync(CancellationToken ct)
    {
        using var held = await gate.EnterAsync(ct);
        var changed = gate.Changed;
        await using var db = await factory.CreateDbContextAsync(ct);
        var connection = await db
            .Connections.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Status == SmartHomeConnection.Connected, ct);
        if (connection?.TokenSecretId is not { } secretId)
            return (null, changed);
        var entities = await db
            .Entities.Where(e => e.ConnectionId == connection.Id && e.Active)
            .Select(e => e.ExternalId)
            .ToListAsync(ct);
        return entities.Count == 0
            ? (null, changed)
            : (
                new Target(
                    connection.Id,
                    connection.Origin,
                    secretId,
                    entities.ToHashSet(StringComparer.Ordinal)
                ),
                changed
            );
    }

    // One sync history row for the whole subscription, which counts what it added.
    private async Task<SmartHomeSyncRun> StartRunAsync(Target target, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var run = new SmartHomeSyncRun
        {
            ConnectionId = target.ConnectionId,
            Actor = AuditContext.Current.Actor,
            StartedAt = Now(),
            FinishedAt = Now(),
            Outcome = "ok",
        };
        db.SyncRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return run;
    }

    private async Task StoreAsync(
        Target target,
        SmartHomeSyncRun run,
        HomeAssistantChange change,
        CancellationToken changed,
        CancellationToken ct
    )
    {
        using var held = await gate.EnterAsync(ct);
        // The allowlist or audience may have changed while this waited; the next subscription's catch-up covers it.
        if (changed.IsCancellationRequested)
            return;
        await using var db = await factory.CreateDbContextAsync(ct);
        var entity = await db.Entities.SingleOrDefaultAsync(
            e =>
                e.ConnectionId == target.ConnectionId
                && e.ExternalId == change.EntityId
                && e.Active,
            ct
        );
        // A state with a location is never kept; the next poll says which entity to remove.
        if (entity is null || change.State is { HasLocation: true })
            return;
        var now = Now();
        if (change.State is not { } state)
        {
            entity.Missing = true;
            entity.RefreshedAt = now;
            await db.SaveChangesAsync(ct);
            return;
        }
        // A queued change can be older than what the catch-up just read.
        if (entity.SourceUpdatedAt is not { } latest || state.UpdatedAt >= latest)
            SmartHomeSync.Apply(entity, state, now);
        db.SyncRuns.Attach(run);
        run.FinishedAt = now;
        await sync.StoreAsync(db, entity, run, [state], null, ct);
    }

    private DateTimeOffset Now() => HomeAssistantClient.Microseconds(clock.GetUtcNow());
}

/// <summary>Keeps the live subscription open, reopening it after a change or a failure with a growing pause.</summary>
public sealed class SmartHomeLiveWorker(SmartHomeLive live, SmartHomeGate gate) : BackgroundService
{
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(1);

    /// <summary>The pause after the first failure; it doubles up to one minute.</summary>
    internal TimeSpan FirstPause { get; init; } = TimeSpan.FromSeconds(1);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pause = FirstPause;
        var failing = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var changed = gate.Changed;
            long? subscribedAt = null;
            try
            {
                using var scope = AuditContext.Begin(
                    "smarthome-live",
                    "system",
                    Guid.NewGuid().ToString("N")
                );
                await live.RunSessionAsync(
                    () => subscribedAt = Stopwatch.GetTimestamp(),
                    stoppingToken
                );
            }
            // Only shutdown may end the loop: anything escaping ExecuteAsync stops the whole gateway.
            catch (Exception ex)
                when (ex is not OperationCanceledException
                    || !stoppingToken.IsCancellationRequested
                )
            {
                // A subscription that held for a while ends the outage. One that drops straight away keeps the longer pause.
                if (subscribedAt is { } at && Stopwatch.GetElapsedTime(at) >= LongestPause)
                {
                    pause = FirstPause;
                    failing = false;
                }
                // One warning per outage; the retries in between are debug detail.
                var level = failing ? LogEventLevel.Debug : LogEventLevel.Warning;
                failing = true;
                if (ex is ToolException or ArgumentException)
                    Log.Write(
                        level,
                        "Smart home live updates stopped, retrying in {Pause}: {Cause}",
                        pause,
                        ex.Message
                    );
                else
                    Log.Write(
                        level,
                        ex,
                        "Smart home live updates stopped ({ExceptionType}: {Cause}). Check the database connection, Secrets Manager access and the hub; retrying in {Pause}, and polling continues.",
                        ex.GetType().Name,
                        ex.Message,
                        pause
                    );
                await WaitAsync(pause, changed, stoppingToken);
                pause = pause * 2 < LongestPause ? pause * 2 : LongestPause;
            }
            catch (OperationCanceledException) { }
        }
    }

    // A change, such as a new token, is worth trying at once.
    private static async Task WaitAsync(
        TimeSpan pause,
        CancellationToken changed,
        CancellationToken stoppingToken
    )
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(changed, stoppingToken);
        await Task.Delay(pause, either.Token)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
