using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Sailfold.Gateway;

/// <summary>
/// Browser sessions held in the Gateway's memory. The cookie carries only an unguessable key, so removing the entry (sign-out, expiry or a
/// restart) ends the session even for someone who copied the cookie.
/// </summary>
/// <param name="clock">Clock used to expire sessions.</param>
/// <param name="options">The idle and absolute lifetimes.</param>
internal sealed class WebSessionStore(TimeProvider clock, GatewayOptions options) : ITicketStore
{
    /// <summary>The most sessions held at once. Only allow-listed members can create one, so this only bounds memory.</summary>
    internal const int Capacity = 500;

    private readonly ConcurrentDictionary<string, Session> sessions = new(StringComparer.Ordinal);

    private sealed record Session(
        AuthenticationTicket Ticket,
        DateTimeOffset Created,
        DateTimeOffset LastSeen
    );

    private bool Expired(Session session, DateTimeOffset now) =>
        now - session.LastSeen >= TimeSpan.FromMinutes(options.Web.IdleMinutes)
        || now - session.Created >= TimeSpan.FromHours(options.Web.AbsoluteHours);

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var now = clock.GetUtcNow();
        foreach (var (stale, session) in sessions)
            if (Expired(session, now))
                sessions.TryRemove(stale, out _);
        while (sessions.Count >= Capacity)
            sessions.TryRemove(sessions.MinBy(pair => pair.Value.LastSeen).Key, out _);
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        sessions[key] = new(ticket, now, now);
        return Task.FromResult(key);
    }

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!sessions.TryGetValue(key, out var session))
            return Task.FromResult<AuthenticationTicket?>(null);
        var now = clock.GetUtcNow();
        if (Expired(session, now))
        {
            sessions.TryRemove(key, out _);
            return Task.FromResult<AuthenticationTicket?>(null);
        }
        // TryUpdate, not an assignment, so a request in flight cannot bring back a session that was just signed out.
        sessions.TryUpdate(key, session with { LastSeen = now }, session);
        return Task.FromResult<AuthenticationTicket?>(session.Ticket);
    }

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (sessions.TryGetValue(key, out var session))
            sessions.TryUpdate(key, session with { Ticket = ticket }, session);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key)
    {
        sessions.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}
