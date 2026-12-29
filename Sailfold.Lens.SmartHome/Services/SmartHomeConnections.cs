using System.Security.Cryptography;
using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>
/// Serializes everything that changes what may be read or stored (connect, disconnect, allowlist changes and sync), so a sync that
/// is already running cannot store a reading for an entity or audience the owner has just removed. The gateway is one process.
/// It also tells the live subscription when any of that changed.
/// </summary>
public sealed class SmartHomeGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource _changed = new();
    private int _waiting;

    /// <summary>How many callers are queued for the gate now, so that a test can order them without sleeping.</summary>
    internal int Waiting => Volatile.Read(ref _waiting);

    /// <summary>
    /// Cancelled at the next <see cref="NotifyChanged">NotifyChanged</see>. Read it while holding the gate, so that no change is
    /// missed between loading what to read and watching for changes.
    /// </summary>
    public CancellationToken Changed => Volatile.Read(ref _changed).Token;

    /// <summary>Says that the connection or the allowlist changed, so that a live subscription is closed and reopened.</summary>
    public void NotifyChanged() =>
        // Asynchronously, so that nothing waiting on the change runs on the thread that still holds the gate.
        _ = Interlocked.Exchange(ref _changed, new CancellationTokenSource()).CancelAsync();

    /// <summary>Waits for the gate.</summary>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>Disposing releases the gate.</returns>
    public async Task<IDisposable> EnterAsync(CancellationToken ct = default)
    {
        var entry = _gate.WaitAsync(ct);
        if (!entry.IsCompleted)
        {
            Interlocked.Increment(ref _waiting);
            try
            {
                await entry;
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }
        else
            await entry;
        return new Release(_gate);
    }

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        /// <inheritdoc/>
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}

/// <summary>What happened on the connect page, with a message safe to show there.</summary>
/// <param name="Connected">Whether the hub is now connected.</param>
/// <param name="Message">What happened and what to do next. Never holds the token.</param>
public sealed record SmartHomeConnectResult(bool Connected, string Message);

/// <summary>An entity on the hub that the owner could allowlist. No state value is included.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="Name">The friendly name.</param>
/// <param name="Domain">The domain.</param>
/// <param name="Allowlisted">Whether it is being read now.</param>
public sealed record SmartHomeCandidate(
    string EntityId,
    string Name,
    string Domain,
    bool Allowlisted
);

/// <summary>
/// Connecting, disconnecting and choosing entities (ADR-0023). All of it is limited to the configured owner. The access token is
/// typed into a gateway web page, never into chat, and only its Secrets Manager id is stored in the database.
/// </summary>
public sealed class SmartHomeConnections(
    IDbContextFactory<SmartHomeDbContext> factory,
    SmartHomeAccess access,
    SmartHomeOptions options,
    HomeAssistantClient client,
    ISecretStore secrets,
    SmartHomeGate gate,
    TimeProvider clock
)
{
    /// <summary>How long a connect link works.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);

    private const int MaxAttempts = 5;

    /// <summary>The domains that can be allowlisted. People, device trackers, cameras and media are left out on purpose.</summary>
    public static readonly IReadOnlyList<string> Domains =
    [
        "alarm_control_panel",
        "binary_sensor",
        "climate",
        "cover",
        "fan",
        "humidifier",
        "light",
        "lock",
        "sensor",
        "switch",
        "valve",
        "water_heater",
    ];

    private readonly Lock _pendingLock = new();

    // One hub per household, so one pending link is enough; a new link replaces the old one. Lost on restart, which only means asking again.
    private PendingConnect? _pending;

    private sealed class PendingConnect(
        string state,
        string origin,
        string login,
        DateTimeOffset expiresAt
    )
    {
        public string State { get; } = state;
        public string Origin { get; } = origin;
        public string Login { get; } = login;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public int Attempts { get; set; }
    }

    /// <summary>Creates a one-use link to the page where the owner enters the access token.</summary>
    /// <param name="baseUrl">An approved origin, or null when only one is approved.</param>
    /// <returns>The link, the origin it connects to and when it expires.</returns>
    /// <exception cref="ArgumentException">The origin is not approved.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not the owner.</exception>
    public async Task<(string Url, string Origin, DateTimeOffset ExpiresAt)> StartAsync(
        string? baseUrl
    )
    {
        const string tool = "start_home_assistant_connection";
        var viewer = await access.OwnerAsync(tool);
        var origin = HomeAssistantAddress.Approve(baseUrl, options.AllowedOrigins);
        var pending = new PendingConnect(
            Convert.ToHexString(RandomNumberGenerator.GetBytes(24)),
            origin,
            viewer.Caller.Login,
            clock.GetUtcNow() + LinkLifetime
        );
        lock (_pendingLock)
            _pending = pending;
        await access.LogAsync(viewer.Caller, null, tool, "allowed", 0);
        return (
            $"{options.PublicUrl.TrimEnd('/')}/smarthome/connect?state={pending.State}",
            origin,
            pending.ExpiresAt
        );
    }

    /// <summary>The origin a live link connects to, or null when the link is unknown, used or expired.</summary>
    /// <param name="state">The link's state value.</param>
    /// <returns>The origin.</returns>
    public string? PendingOrigin(string? state) => Peek(state)?.Origin;

    /// <summary>Finishes a connection from the gateway page: proves the token works, stores it in Secrets Manager and saves the connection.</summary>
    /// <param name="state">The link's state value.</param>
    /// <param name="token">The long-lived access token.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>What happened.</returns>
    public async Task<SmartHomeConnectResult> CompleteAsync(
        string? state,
        string? token,
        CancellationToken ct = default
    )
    {
        var expired = new SmartHomeConnectResult(
            false,
            "This link has expired or was already used. Ask your assistant for a new one."
        );
        PendingConnect? pending;
        lock (_pendingLock)
        {
            pending = Peek(state);
            if (pending is null)
                return expired;
            if (++pending.Attempts > MaxAttempts)
            {
                _pending = null;
                return expired;
            }
        }
        token = token?.Trim() ?? "";
        if (token.Length is < 20 or > 4096 || token.Any(c => c is <= ' ' or > '~'))
            return new(
                false,
                "That does not look like a Home Assistant long-lived access token. Copy the whole token, with no spaces, and try again."
            );

        using var scope = AuditContext.Begin(pending.Login, "web", Guid.NewGuid().ToString("N"));
        try
        {
            var viewer = await access.OwnerAsync("connect_home_assistant");
            var info = await client.GetInfoAsync(pending.Origin, token, ct);
            lock (_pendingLock)
            {
                if (!ReferenceEquals(_pending, pending))
                    return expired;
                _pending = null;
            }
            using var held = await gate.EnterAsync(ct);
            await SaveAsync(pending.Origin, token, info, pending.Login, ct);
            gate.NotifyChanged();
            await access.LogAsync(viewer.Caller, null, "connect_home_assistant", "allowed", 0);
            return new(
                true,
                "Home Assistant is connected. Nothing is read yet: ask your assistant to list the entities and choose which to share."
            );
        }
        catch (Exception ex) when (ex is ToolException or UnauthorizedAccessException)
        {
            return new(false, ex.Message);
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            Log.Error(ex, "Home Assistant connection failed (reference {Reference})", reference);
            return new(
                false,
                $"The connection could not be saved ({ex.GetType().Name}). The detail is in the gateway log under reference {reference}. Check Secrets Manager access, then ask for a new link."
            );
        }
    }

    /// <summary>
    /// Stops reading the hub, clears the last-read states and deletes the stored token. History already recorded is kept under the
    /// audience it was recorded with. Calling it again retries a token deletion that failed.
    /// </summary>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>What happened and what is left to do.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not the owner.</exception>
    public async Task<string> DisconnectAsync(CancellationToken ct = default)
    {
        const string tool = "disconnect_home_assistant";
        var viewer = await access.OwnerAsync(tool);
        using var held = await gate.EnterAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var connections = await db
            .Connections.Where(c =>
                c.Status != SmartHomeConnection.Disconnected || c.TokenSecretId != null
            )
            .ToListAsync(ct);
        if (connections.Count == 0)
            return "Home Assistant is not connected, so there is nothing to disconnect.";
        foreach (var connection in connections)
            await DeactivateAsync(db, connection, ct);
        await db.SaveChangesAsync(ct);
        gate.NotifyChanged();
        var deleted = await DeleteTokensAsync(db, connections, ct);
        await access.LogAsync(viewer.Caller, null, tool, "allowed", 0);
        const string revoke =
            " Also delete the long-lived access token in Home Assistant (your profile, Security): Sailfold cannot revoke it there.";
        return deleted
            ? "Home Assistant is disconnected and Sailfold deleted its copy of the token. Recorded history is kept."
                + revoke
            : "Home Assistant is disconnected and is no longer read, but the stored token could not be deleted from Secrets Manager (see the gateway log). Run disconnect_home_assistant again to retry."
                + revoke;
    }

    /// <summary>Lists what the owner could allowlist, straight from the hub. Nothing is stored.</summary>
    /// <param name="domain">Optional domain filter.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The candidates.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not the owner.</exception>
    /// <exception cref="ToolException">The hub is not connected or cannot be read.</exception>
    public async Task<IReadOnlyList<SmartHomeCandidate>> CandidatesAsync(
        string? domain,
        CancellationToken ct = default
    )
    {
        const string tool = "list_home_assistant_entities";
        var viewer = await access.OwnerAsync(tool);
        await using var db = await factory.CreateDbContextAsync(ct);
        var (connection, token) = await ConnectedAsync(db, ct);
        var states = await client.GetStatesAsync(connection.Origin, token, ct);
        var active = await db
            .Entities.Where(e => e.ConnectionId == connection.Id && e.Active)
            .Select(e => e.ExternalId)
            .ToListAsync(ct);
        var result = states
            .Where(s => Domains.Contains(DomainOf(s.EntityId)) && !s.HasLocation)
            .Where(s =>
                string.IsNullOrWhiteSpace(domain)
                || DomainOf(s.EntityId).Equals(domain.Trim(), StringComparison.OrdinalIgnoreCase)
            )
            .OrderBy(s => s.EntityId, StringComparer.Ordinal)
            .Select(s => new SmartHomeCandidate(
                s.EntityId,
                s.Name,
                DomainOf(s.EntityId),
                active.Contains(s.EntityId)
            ))
            .ToList();
        await access.LogAsync(viewer.Caller, null, tool, "allowed", result.Count);
        return result;
    }

    /// <summary>Allowlists one entity for an audience, or changes its audience. Repeating the same choice changes nothing.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="audience"><c>household</c>, <c>me</c>, or a person's name or id.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="ArgumentException">The entity or audience is not acceptable.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not the owner.</exception>
    public async Task<string> AllowAsync(
        string entityId,
        string audience,
        CancellationToken ct = default
    )
    {
        const string tool = "allow_smart_home_entity";
        var viewer = await access.OwnerAsync(tool);
        entityId = entityId?.Trim() ?? "";
        if (!HomeAssistantClient.IsEntityId(entityId) || !Domains.Contains(DomainOf(entityId)))
            throw new ArgumentException(
                $"'{(entityId.Length > 100 ? entityId[..100] : entityId)}' cannot be allowlisted. Use an entity id from list_home_assistant_entities in one of these domains: {string.Join(", ", Domains)}."
            );
        var subject = await access.AudienceAsync(audience, viewer);
        using var held = await gate.EnterAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var (connection, token) = await ConnectedAsync(db, ct);
        var entity = await db.Entities.SingleOrDefaultAsync(
            e => e.ConnectionId == connection.Id && e.ExternalId == entityId,
            ct
        );
        if (entity is { Active: true } && entity.SubjectId == subject)
            return $"{entityId} is already allowlisted for that audience; nothing changed.";
        var state = await client.GetStateAsync(connection.Origin, token, entityId, ct)
            ?? throw new ArgumentException(
                $"Home Assistant has no entity '{entityId}'. Check the id with list_home_assistant_entities."
            );
        if (state.HasLocation)
            throw new ArgumentException(
                $"'{entityId}' reports a location, which Sailfold does not collect. Choose another entity."
            );
        if (entity is null)
        {
            entity = new SmartHomeEntity
            {
                ConnectionId = connection.Id,
                ExternalId = entityId,
                Domain = DomainOf(entityId),
            };
            db.Entities.Add(entity);
        }
        var now = HomeAssistantClient.Microseconds(clock.GetUtcNow());
        // A new choice of audience turns control off: who may switch the device has to be named again.
        entity.ControllerIds = [];
        entity.ControlEnabledAt = null;
        entity.SubjectId = subject;
        entity.Active = true;
        entity.AllowedAt = now;
        // Only changes after this state become history, so the new audience never receives what happened before.
        entity.BaselineUpdatedAt = state.UpdatedAt;
        entity.HistorySyncedThrough = null;
        SmartHomeSync.Apply(entity, state, now);
        await db.SaveChangesAsync(ct);
        gate.NotifyChanged();
        await access.LogAsync(viewer.Caller, subject, tool, "allowed", 1);
        return $"{entityId} is now read for {(subject is null ? "the whole household" : "that person (and their guardians)")}. History starts from the next change.";
    }

    /// <summary>Stops reading an entity. Its recorded history is kept under the audience it was recorded with.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="ArgumentException">The entity is not allowlisted.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not the owner.</exception>
    public async Task<string> RemoveAsync(string entityId, CancellationToken ct = default)
    {
        const string tool = "remove_smart_home_entity";
        var viewer = await access.OwnerAsync(tool);
        using var held = await gate.EnterAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var id = entityId?.Trim() ?? "";
        var entities = await db.Entities.Where(e => e.ExternalId == id && e.Active).ToListAsync(ct);
        if (entities.Count == 0)
            throw new ArgumentException(
                "That entity is not on the allowlist, so nothing changed. See get_smart_home_status for how many are selected."
            );
        entities.ForEach(Clear);
        await db.SaveChangesAsync(ct);
        gate.NotifyChanged();
        await access.LogAsync(
            viewer.Caller,
            entities[0].SubjectId,
            tool,
            "allowed",
            entities.Count
        );
        return $"{id} is no longer read. History already recorded is kept.";
    }

    /// <summary>The connected hub and its token.</summary>
    /// <param name="db">The context.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The connection and token.</returns>
    /// <exception cref="ToolException">No hub is connected, or it needs a new token.</exception>
    private async Task<(SmartHomeConnection, string)> ConnectedAsync(
        SmartHomeDbContext db,
        CancellationToken ct
    )
    {
        var connection = await db.Connections.SingleOrDefaultAsync(
            c => c.Status != SmartHomeConnection.Disconnected,
            ct
        );
        if (
            connection is not { Status: SmartHomeConnection.Connected, TokenSecretId: { } secretId }
        )
            throw new ToolException(
                connection is null
                    ? "Home Assistant is not connected. Use start_home_assistant_connection first."
                    : "Home Assistant rejected the saved token. Use start_home_assistant_connection to enter a new one."
            );
        // The approval can be withdrawn after connecting.
        HomeAssistantAddress.RequireSavedOrigin(connection.Origin, options.AllowedOrigins);
        return (connection, await secrets.ReadAsync(secretId, ct));
    }

    private async Task SaveAsync(
        string origin,
        string token,
        HomeAssistantInfo info,
        string login,
        CancellationToken ct
    )
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var live = await db.Connections.SingleOrDefaultAsync(
            c => c.Status != SmartHomeConnection.Disconnected,
            ct
        );
        var secretId = await secrets.CreateAsync(
            $"sailfold-smarthome-{Guid.NewGuid():N}",
            token,
            ct
        );
        string? replaced = null;
        SmartHomeConnection? ended = null;
        try
        {
            if (live is not null && live.Origin == origin)
            {
                // Same hub with a new token: the allowlist stays.
                replaced = live.TokenSecretId;
            }
            else
            {
                if (live is not null)
                {
                    ended = live;
                    await DeactivateAsync(db, live, ct);
                    await db.SaveChangesAsync(ct);
                }
                live = new SmartHomeConnection
                {
                    Origin = origin,
                };
                db.Connections.Add(live);
            }
            live.TokenSecretId = secretId;
            live.Status = SmartHomeConnection.Connected;
            live.ConnectedBy = login;
            live.ConnectedAt = HomeAssistantClient.Microseconds(clock.GetUtcNow());
            live.HubVersion = info.Version;
            live.HubTimeZone = info.TimeZone;
            live.LastError = null;
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await TryDeleteSecretAsync(secretId, CancellationToken.None);
            throw;
        }
        if (ended is not null)
            await DeleteTokensAsync(db, [ended], ct);
        if (replaced is not null)
            await TryDeleteSecretAsync(replaced, ct);
    }

    private static async Task DeactivateAsync(
        SmartHomeDbContext db,
        SmartHomeConnection connection,
        CancellationToken ct
    )
    {
        if (connection.Status != SmartHomeConnection.Disconnected)
        {
            connection.Status = SmartHomeConnection.Disconnected;
            connection.DisconnectedAt = HomeAssistantClient.Microseconds(DateTimeOffset.UtcNow);
            connection.LastError = null;
        }
        var entities = await db
            .Entities.Where(e => e.ConnectionId == connection.Id && e.Active)
            .ToListAsync(ct);
        entities.ForEach(Clear);
    }

    private static void Clear(SmartHomeEntity entity)
    {
        entity.Active = false;
        entity.State = null;
        entity.Attributes = null;
        entity.SourceChangedAt =
            entity.SourceUpdatedAt =
            entity.SourceReportedAt =
            entity.RefreshedAt =
                null;
        entity.HistorySyncedThrough = null;
        entity.ControllerIds = [];
        entity.ControlEnabledAt = null;
    }

    private async Task<bool> DeleteTokensAsync(
        SmartHomeDbContext db,
        IReadOnlyList<SmartHomeConnection> connections,
        CancellationToken ct
    )
    {
        var all = true;
        foreach (var connection in connections)
            if (connection.TokenSecretId is { } id)
            {
                if (await TryDeleteSecretAsync(id, ct))
                    connection.TokenSecretId = null;
                else
                    all = false;
            }
        await db.SaveChangesAsync(ct);
        return all;
    }

    private async Task<bool> TryDeleteSecretAsync(string secretId, CancellationToken ct)
    {
        try
        {
            await secrets.DeleteAsync(secretId, ct);
            return true;
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warning(
                ex,
                "Could not delete Home Assistant token secret {SecretId}. Delete it in Secrets Manager, or run disconnect_home_assistant again.",
                secretId
            );
            return false;
        }
    }

    private PendingConnect? Peek(string? state) =>
        _pending is { } p
        && !string.IsNullOrEmpty(state)
        && p.State == state
        && p.ExpiresAt > clock.GetUtcNow()
            ? p
            : null;

    private static string DomainOf(string entityId) => entityId.Split('.')[0];
}
