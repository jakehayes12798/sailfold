using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>The outcome of one read of the hub.</summary>
/// <param name="Outcome"><c>ok</c>, <c>partial</c>, <c>failed</c> or <c>skipped</c>.</param>
/// <param name="Added">History rows added.</param>
/// <param name="Message">What happened and, when it failed, what to do.</param>
public sealed record SmartHomeSyncResult(string Outcome, int Added, string Message);

/// <summary>
/// Reads the allowlisted entities, and only them, by REST polling (ADR-0020). Each run records the current state and fills in the
/// changes recorded by the hub since the last run, so an outage or restart leaves no gap as long as the hub still has the history.
/// A record is identified by entity and the hub's last-updated time, so reading it twice stores it once. All times are the hub's,
/// converted to UTC.
/// </summary>
public sealed class SmartHomeSync(
    IDbContextFactory<SmartHomeDbContext> factory,
    SmartHomeOptions options,
    HomeAssistantClient client,
    ISecretStore secrets,
    SmartHomeGate gate,
    TimeProvider clock
)
{
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Backfill = TimeSpan.FromDays(30);
    private static readonly TimeSpan Window = TimeSpan.FromDays(7);
    private static readonly TimeSpan SmallestWindow = TimeSpan.FromMinutes(1);

    /// <summary>Reads the hub once. A failure is recorded and returned, not thrown, and imported data is kept.</summary>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The outcome.</returns>
    public async Task<SmartHomeSyncResult> RunAsync(CancellationToken ct = default)
    {
        using var held = await gate.EnterAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var connection = await db.Connections.SingleOrDefaultAsync(
            c => c.Status == SmartHomeConnection.Connected,
            ct
        );
        if (connection?.TokenSecretId is not { } secretId)
            return new(
                "skipped",
                0,
                "No connected Home Assistant to read. Check get_smart_home_status."
            );

        var run = new SmartHomeSyncRun
        {
            HouseholdId = connection.HouseholdId,
            ConnectionId = connection.Id,
            Actor = AuditContext.Current.Actor,
            StartedAt = Now(),
            FinishedAt = Now(),
            Outcome = "failed",
        };
        db.SyncRuns.Add(run);
        connection.LastSyncAt = run.StartedAt;
        await db.SaveChangesAsync(ct);

        var errors = new List<string>();
        var read = 0;
        try
        {
            // The approval can be withdrawn after connecting.
            HomeAssistantAddress.Approve(connection.Origin, options.AllowedOrigins);
            var token = await secrets.ReadAsync(secretId, ct);
            var info = await client.GetInfoAsync(connection.Origin, token, ct);
            connection.HubVersion = info.Version;
            connection.HubTimeZone = info.TimeZone;

            var entities = await db
                .Entities.Where(e => e.ConnectionId == connection.Id && e.Active)
                .OrderBy(e => e.ExternalId)
                .ToListAsync(ct);
            foreach (var entity in entities)
            {
                try
                {
                    if (
                        await ReadEntityAsync(db, connection, token, entity, run, ct) is { } problem
                    )
                        errors.Add(problem);
                    else
                        read++;
                }
                catch (HomeAssistantException ex)
                    when (ex.Failure == HomeAssistantFailure.BadResponse)
                {
                    errors.Add(ex.Message);
                }
            }
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (ex is HomeAssistantException { Failure: HomeAssistantFailure.Unauthorized })
            {
                connection.Status = SmartHomeConnection.NeedsReconnect;
                gate.NotifyChanged();
            }
            if (ex is ToolException or ArgumentException or InvalidOperationException)
                errors.Add(ex.Message);
            else
            {
                var reference = Guid.NewGuid().ToString("N")[..8];
                Log.Error(ex, "Smart home sync failed (reference {Reference})", reference);
                errors.Add(
                    $"The sync failed ({ex.GetType().Name}); see the gateway log under reference {reference}."
                );
            }
        }

        run.FinishedAt = Now();
        run.Outcome =
            errors.Count == 0 ? "ok"
            : read > 0 || run.Added > 0 ? "partial"
            : "failed";
        var message = string.Join(" ", errors.Distinct());
        if (message.Length > 1000)
            message = message[..1000];
        run.Error = errors.Count == 0 ? null : message;
        connection.LastError = run.Error;
        if (errors.Count == 0)
            connection.LastSuccessAt = run.FinishedAt;
        await db.SaveChangesAsync(ct);
        return new(
            run.Outcome,
            run.Added,
            errors.Count == 0 ? $"Read {read} entities; {run.Added} new history records." : message
        );
    }

    /// <summary>Puts a read state on the entity's current snapshot.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="state">The state read.</param>
    /// <param name="readAt">When it was read.</param>
    internal static void Apply(
        SmartHomeEntity entity,
        HomeAssistantState state,
        DateTimeOffset readAt
    )
    {
        entity.Name = state.Name;
        entity.State = state.State;
        entity.Attributes = state.Attributes;
        entity.SourceChangedAt = state.ChangedAt;
        entity.SourceUpdatedAt = state.UpdatedAt;
        entity.SourceReportedAt = state.ReportedAt;
        entity.RefreshedAt = readAt;
        entity.Missing = false;
    }

    // Returns why this entity's history could not be read, so that the other entities are still read; null on success.
    private async Task<string?> ReadEntityAsync(
        SmartHomeDbContext db,
        SmartHomeConnection connection,
        string token,
        SmartHomeEntity entity,
        SmartHomeSyncRun run,
        CancellationToken ct
    )
    {
        var current = await client.GetStateAsync(connection.Origin, token, entity.ExternalId, ct);
        var now = Now();
        if (current is null)
        {
            // Removed or renamed on the hub: keep the last reading, say it is missing, and invent nothing.
            entity.Missing = true;
            entity.RefreshedAt = now;
            await db.SaveChangesAsync(ct);
            return null;
        }
        if (current.HasLocation)
            throw new HomeAssistantException(
                HomeAssistantFailure.BadResponse,
                $"'{entity.ExternalId}' now reports a location, so it was not read. Remove it with remove_smart_home_entity."
            );
        if (current.UpdatedAt < entity.BaselineUpdatedAt)
        {
            // The hub's clock moved back: restart history from what it says now.
            entity.BaselineUpdatedAt = current.UpdatedAt;
            entity.HistorySyncedThrough = null;
        }
        Apply(entity, current, now);

        var from = entity.HistorySyncedThrough - Overlap ?? entity.BaselineUpdatedAt;
        if (current.UpdatedAt < from)
            from = current.UpdatedAt;
        from = Latest(from, entity.BaselineUpdatedAt, now - Backfill);
        var to = Latest(now, current.UpdatedAt, current.UpdatedAt) + TimeSpan.FromDays(1);

        // The current state counts as history too: the hub's recorder may be set to skip this entity.
        // It does not move the history cursor: only a history reply shows that the changes before it were read.
        await StoreAsync(db, entity, run, [current], null, ct);
        try
        {
            for (var start = from; start < to; start += Window)
            {
                var end = start + Window < to ? start + Window : to;
                await ReadWindowAsync(start, end);
            }
        }
        catch (HomeAssistantException ex)
            when (ex.Failure
                    is HomeAssistantFailure.Unreachable
                        or HomeAssistantFailure.BadResponse
                        or HomeAssistantFailure.TooLarge
            )
        {
            return $"History for '{entity.ExternalId}' was not fully read and is tried again on the next sync. {ex.Message}";
        }
        return null;

        async Task ReadWindowAsync(DateTimeOffset start, DateTimeOffset end)
        {
            IReadOnlyList<HomeAssistantState> changes;
            try
            {
                changes = await client.GetHistoryAsync(
                    connection.Origin,
                    token,
                    entity.ExternalId,
                    start,
                    end,
                    ct
                );
            }
            catch (HomeAssistantException ex)
                when (ex.Failure == HomeAssistantFailure.TooLarge && end - start > SmallestWindow)
            {
                var middle = start + (end - start) / 2;
                await ReadWindowAsync(start, middle);
                await ReadWindowAsync(middle, end);
                return;
            }
            // Read through the newest change returned, or else the window's end, but never past the state just read: the
            // window reaches into the future, where changes are still to come.
            var covered = end < current.UpdatedAt ? end : current.UpdatedAt;
            foreach (var change in changes)
                if (change.UpdatedAt > covered)
                    covered = change.UpdatedAt;
            await StoreAsync(db, entity, run, changes, covered, ct);
        }
    }

    /// <summary>
    /// Stores the states of one entity that are newer than its audience and not stored yet, and saves the context. Polling and
    /// the live subscription both come through here, so a change seen by both is stored once.
    /// </summary>
    /// <param name="db">The context tracking <paramref name="entity">entity</paramref> and <paramref name="run">run</paramref>.</param>
    /// <param name="entity">The allowlisted entity.</param>
    /// <param name="run">The run the new records belong to.</param>
    /// <param name="states">The states read.</param>
    /// <param name="historyReadThrough">How far the hub's history was read, or null when these states are not from its history.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>A task that completes when saved.</returns>
    internal async Task StoreAsync(
        SmartHomeDbContext db,
        SmartHomeEntity entity,
        SmartHomeSyncRun run,
        IReadOnlyList<HomeAssistantState> states,
        DateTimeOffset? historyReadThrough,
        CancellationToken ct
    )
    {
        var candidates = states
            .Where(s => s.UpdatedAt > entity.BaselineUpdatedAt && !s.HasLocation)
            .GroupBy(s => s.UpdatedAt)
            .Select(g => g.Last())
            .ToList();
        if (candidates.Count > 0)
        {
            var times = candidates.Select(s => s.UpdatedAt).ToList();
            var existing = (
                await db
                    .States.Where(s => s.EntityId == entity.Id && times.Contains(s.SourceUpdatedAt))
                    .Select(s => s.SourceUpdatedAt)
                    .ToListAsync(ct)
            ).ToHashSet();
            var recordedAt = Now();
            foreach (var state in candidates.Where(s => !existing.Contains(s.UpdatedAt)))
            {
                db.States.Add(
                    new SmartHomeStateChange
                    {
                        HouseholdId = entity.HouseholdId,
                        EntityId = entity.Id,
                        SubjectId = entity.SubjectId,
                        State = state.State,
                        Attributes = state.Attributes,
                        SourceChangedAt = state.ChangedAt,
                        SourceUpdatedAt = state.UpdatedAt,
                        RecordedAt = recordedAt,
                        SyncRunId = run.Id,
                    }
                );
                run.Added++;
            }
        }
        if (historyReadThrough > (entity.HistorySyncedThrough ?? DateTimeOffset.MinValue))
            entity.HistorySyncedThrough = historyReadThrough;
        await db.SaveChangesAsync(ct);
    }

    private static DateTimeOffset Latest(DateTimeOffset a, DateTimeOffset b, DateTimeOffset c)
    {
        var max = a > b ? a : b;
        return max > c ? max : c;
    }

    private DateTimeOffset Now() => HomeAssistantClient.Microseconds(clock.GetUtcNow());
}

/// <summary>Reads the hub on a timer. After an outage the next tick simply tries again and backfills what it missed.</summary>
public sealed class SmartHomeSyncWorker(SmartHomeSync sync, SmartHomeOptions options)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.SyncInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = AuditContext.Begin(
                        "smarthome-sync",
                        "system",
                        Guid.NewGuid().ToString("N")
                    );
                    var result = await sync.RunAsync(stoppingToken);
                    if (result.Outcome is "failed" or "partial")
                        Log.Warning(
                            "Smart home sync {Outcome}: {Message}",
                            result.Outcome,
                            result.Message
                        );
                }
                // Only shutdown may end the loop: anything escaping ExecuteAsync stops the whole gateway.
                catch (Exception ex)
                    when (ex is not OperationCanceledException
                        || !stoppingToken.IsCancellationRequested
                    )
                {
                    Log.Error(
                        ex,
                        "Smart home sync could not run ({ExceptionType}: {Cause}). Check the database connection and that the smarthome migrations are applied; it is tried again in {Interval}.",
                        ex.GetType().Name,
                        ex.Message,
                        options.SyncInterval
                    );
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
