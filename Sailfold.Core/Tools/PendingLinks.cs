namespace Sailfold.Core.Tools;

/// <summary>
/// One-use, expiring links waiting to be finished, held in memory and keyed by their state value. Each store keeps its own
/// lifetime, cap, attempt limit and replacement rule; this holds only what they share. Safe to call from several threads.
/// </summary>
/// <typeparam name="T">What a pending link remembers.</typeparam>
/// <param name="clock">The clock that decides when a link has expired.</param>
/// <param name="expiresAt">Reads when a link expires. It is live only strictly before that moment.</param>
public sealed class PendingLinks<T>(TimeProvider clock, Func<T, DateTimeOffset> expiresAt)
    where T : class
{
    private sealed class Entry(T value)
    {
        public T Value { get; } = value;
        public int Attempts { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>Drops expired and replaced links, then adds one if there is room.</summary>
    /// <param name="state">The new link's state value.</param>
    /// <param name="value">What the link remembers.</param>
    /// <param name="replaces">Which waiting links the new one supersedes. None when null.</param>
    /// <param name="capacity">The most links that may wait at once.</param>
    /// <returns>False when the store is full, in which case nothing was added.</returns>
    public bool TryAdd(string state, T value, Func<T, bool>? replaces = null, int capacity = int.MaxValue)
    {
        lock (_lock)
        {
            var now = clock.GetUtcNow();
            RemoveEntries(v => expiresAt(v) <= now || replaces?.Invoke(v) == true);
            if (_entries.Count >= capacity)
                return false;
            _entries[state] = new Entry(value);
            return true;
        }
    }

    /// <summary>A live link, without consuming it.</summary>
    /// <param name="state">The link's state value.</param>
    /// <returns>The link, or null when it is unknown, used or expired.</returns>
    public T? Peek(string? state)
    {
        lock (_lock)
            return Live(state)?.Value;
    }

    /// <summary>A live link, counting this as one attempt against it.</summary>
    /// <param name="state">The link's state value.</param>
    /// <param name="maxAttempts">How many attempts succeed.</param>
    /// <param name="dropWhenExceeded">Whether the link is removed once the limit is passed, or only refused here.</param>
    /// <returns>The link, or null when it is unknown, used, expired or over the limit.</returns>
    public T? Attempt(string? state, int maxAttempts, bool dropWhenExceeded)
    {
        lock (_lock)
        {
            var entry = Live(state);
            if (entry is null)
                return null;
            if (++entry.Attempts <= maxAttempts)
                return entry.Value;
            if (dropWhenExceeded)
                _entries.Remove(state!);
            return null;
        }
    }

    /// <summary>Consumes a link. It is removed even when it has expired.</summary>
    /// <param name="state">The link's state value.</param>
    /// <returns>The link, or null when it is unknown, used or expired.</returns>
    public T? Take(string? state)
    {
        if (string.IsNullOrEmpty(state))
            return null;
        lock (_lock)
            return _entries.Remove(state, out var entry) && expiresAt(entry.Value) > clock.GetUtcNow()
                ? entry.Value
                : null;
    }

    /// <summary>Uses up a link the caller already looked at, whether or not it has since expired.</summary>
    /// <param name="state">The link's state value.</param>
    /// <returns>False when something else already removed it.</returns>
    public bool Remove(string? state)
    {
        if (string.IsNullOrEmpty(state))
            return false;
        lock (_lock)
            return _entries.Remove(state);
    }

    /// <summary>Cancels every waiting link that matches.</summary>
    /// <param name="match">Which links to cancel.</param>
    public void RemoveWhere(Func<T, bool> match)
    {
        lock (_lock)
            RemoveEntries(match);
    }

    private Entry? Live(string? state) =>
        !string.IsNullOrEmpty(state)
        && _entries.TryGetValue(state, out var entry)
        && expiresAt(entry.Value) > clock.GetUtcNow()
            ? entry
            : null;

    private void RemoveEntries(Func<T, bool> match)
    {
        foreach (var state in _entries.Where(e => match(e.Value.Value)).Select(e => e.Key).ToList())
            _entries.Remove(state);
    }
}
