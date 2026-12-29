using System.Security.Cryptography;
using Sailfold.Core.Tools;

namespace Sailfold.Lens.Finance.Services;

/// <summary>
/// A Plaid Link session the server started and is waiting for the gateway's hosted page to pick up by state. Unlike
/// Epic's OAuth redirect, Plaid Link calls back to the browser directly (<c>onSuccess</c>), so the page needs the real
/// link token served to it; this is the one place it is held before that happens.
/// </summary>
public sealed record PendingPlaidLink(
    string State,
    string LinkToken,
    Guid CallerPersonId,
    string Login,
    Guid SubjectId,
    DateTimeOffset ExpiresAt,
    string? ReconnectItemId = null,
    bool Investments = false
)
{
    /// <summary>The display name of the person the accounts are saved to.</summary>
    public string PersonName { get; init; } = "";
}

/// <summary>
/// Plaid Link sessions waiting to be opened, held in memory (lost on a restart, which only means asking for a new link).
/// A state is good for one use: <see cref="Take">Take</see> removes it, so a second fetch with the same value finds nothing.
/// Mirrors Health's <c>HealthSignInStore</c>.
/// </summary>
public sealed class PlaidLinkStore(TimeProvider? clock = null, int capacity = 50)
{
    /// <summary>How long a pending link stays usable.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly PendingLinks<PendingPlaidLink> _pending = new(clock ?? TimeProvider.System, p => p.ExpiresAt);
    private const int MaxPageAttempts = 10;

    /// <summary>Starts a link session and returns it. Any earlier one for the same person is dropped. Fails when too many are waiting.</summary>
    public PendingPlaidLink Add(
        string linkToken,
        Guid callerPersonId,
        string login,
        Guid subjectId,
        DateTimeOffset expiresAt,
        string? reconnectItemId = null,
        bool investments = false,
        string personName = ""
    )
    {
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var entry = new PendingPlaidLink(
            state,
            linkToken,
            callerPersonId,
            login,
            subjectId,
            expiresAt,
            reconnectItemId,
            investments
        )
        {
            PersonName = personName,
        };
        if (!_pending.TryAdd(state, entry, p => p.SubjectId == subjectId, capacity))
            throw new ToolException("Too many links are waiting. Try again in a few minutes.");
        return entry;
    }

    /// <summary>Looks up a session by state without consuming it (the hosted page may be loaded more than once before Link completes).</summary>
    public PendingPlaidLink? Peek(string? state) => _pending.Peek(state);

    /// <summary>Looks up a pending page state while limiting repeated reads of its link token.</summary>
    public PendingPlaidLink? PeekForPage(string? state) =>
        _pending.Attempt(state, MaxPageAttempts, dropWhenExceeded: false);

    /// <summary>Consumes a state once, on a successful callback. Null when it is unknown, already used or expired.</summary>
    public PendingPlaidLink? Take(string? state) => _pending.Take(state);
}
