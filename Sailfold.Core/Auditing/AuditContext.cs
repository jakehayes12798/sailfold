namespace Sailfold.Core.Auditing;

/// <summary>Ambient identity for one write operation; local stdio calls receive a local identity by default.</summary>
public static class AuditContext
{
    /// <summary>Who is calling, from where, and whether that call may change stored state.</summary>
    /// <param name="Actor">The caller's identity.</param>
    /// <param name="Origin">Where the call came from.</param>
    /// <param name="RequestId">The request identifier.</param>
    /// <param name="MayWrite">False when the caller's access level only allows reading.</param>
    public sealed record Identity(
        string Actor,
        string Origin,
        string RequestId,
        bool MayWrite = true
    );

    private static readonly AsyncLocal<Identity?> Ambient = new();

    /// <summary>The identity in effect for the current asynchronous flow.</summary>
    public static Identity Current =>
        Ambient.Value ?? new Identity("local", "local", Guid.NewGuid().ToString("N"));

    /// <summary>Sets the identity for the current call until the returned scope is disposed.</summary>
    /// <param name="actor">The caller's identity.</param>
    /// <param name="origin">Where the call came from.</param>
    /// <param name="requestId">The request identifier.</param>
    /// <param name="mayWrite">False when the caller's access level only allows reading.</param>
    /// <returns>A scope that restores the previous identity.</returns>
    public static IDisposable Begin(
        string actor,
        string origin,
        string requestId,
        bool mayWrite = true
    )
    {
        var previous = Ambient.Value;
        Ambient.Value = new Identity(actor, origin, requestId, mayWrite);
        return new Scope(() => Ambient.Value = previous);
    }

    private sealed class Scope(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
