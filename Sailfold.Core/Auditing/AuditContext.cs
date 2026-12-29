namespace Sailfold.Core.Auditing;

/// <summary>Ambient identity for one write operation; local stdio calls receive a local identity by default.</summary>
public static class AuditContext
{
    /// <summary>Who is making the current change and through what.</summary>
    /// <param name="Actor">The login or process name responsible.</param>
    /// <param name="Origin">The surface the request came through.</param>
    /// <param name="RequestId">Correlates the entries written for one request.</param>
    public sealed record Identity(string Actor, string Origin, string RequestId);

    private static readonly AsyncLocal<Identity?> Ambient = new();

    /// <summary>The identity in effect for the current asynchronous flow.</summary>
    public static Identity Current =>
        Ambient.Value ?? new Identity("local", "local", Guid.NewGuid().ToString("N"));

    /// <summary>Sets the identity for the current asynchronous flow until the returned scope is disposed.</summary>
    /// <param name="actor">The login or process name responsible.</param>
    /// <param name="origin">The surface the request came through.</param>
    /// <param name="requestId">Correlates the entries written for one request.</param>
    /// <returns>A scope that restores the previous identity when disposed.</returns>
    public static IDisposable Begin(string actor, string origin, string requestId)
    {
        var previous = Ambient.Value;
        Ambient.Value = new Identity(actor, origin, requestId);
        return new Scope(() => Ambient.Value = previous);
    }

    private sealed class Scope(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
