using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>Keeps only a few private recording previews in memory, bound to the creating native session.</summary>
internal sealed class MobileRecordingDrafts : BackgroundService
{
    private readonly Dictionary<Guid, Draft> pending = [];
    private readonly object sync = new();
    private readonly TimeProvider time;

    internal const int Capacity = 3;
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Creates the bounded draft store with the host clock.</summary>
    public MobileRecordingDrafts()
        : this(TimeProvider.System) { }

    internal MobileRecordingDrafts(TimeProvider time) => this.time = time;

    internal sealed record Draft(
        Guid Id,
        MobileSession Session,
        RecordingUpload Upload,
        DateTimeOffset ExpiresAt
    )
    {
        internal bool Busy { get; set; }
    }

    internal Draft? Add(MobileSession session, RecordingUpload upload)
    {
        lock (sync)
        {
            Sweep();
            if (pending.Count >= Capacity)
                return null;
            var draft = new Draft(Guid.NewGuid(), session, upload, time.GetUtcNow() + Lifetime);
            pending.Add(draft.Id, draft);
            return draft;
        }
    }

    internal (Draft? Draft, bool Busy) Begin(Guid id, MobileSession session)
    {
        lock (sync)
        {
            Sweep();
            if (
                !pending.TryGetValue(id, out var draft)
                || draft.Session != session
                || draft.ExpiresAt <= time.GetUtcNow()
            )
                return (null, false);
            if (draft.Busy)
                return (null, true);
            draft.Busy = true;
            return (draft, false);
        }
    }

    internal void Finish(Draft draft, bool saved)
    {
        lock (sync)
        {
            draft.Busy = false;
            if (saved || draft.ExpiresAt <= time.GetUtcNow())
                Remove(draft);
        }
    }

    internal bool Discard(Guid id, MobileSession session)
    {
        lock (sync)
        {
            Sweep();
            if (!pending.TryGetValue(id, out var draft) || draft.Session != session || draft.Busy)
                return false;
            Remove(draft);
            return true;
        }
    }

    private void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var draft in pending.Values.Where(d => !d.Busy && d.ExpiresAt <= now).ToArray())
            Remove(draft);
    }

    private void Remove(Draft draft)
    {
        if (pending.Remove(draft.Id))
            draft.Upload.Dispose();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                lock (sync)
                    Sweep();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            lock (sync)
                foreach (var draft in pending.Values.Where(d => !d.Busy).ToArray())
                    Remove(draft);
        }
    }
}
