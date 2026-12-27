using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>A link to the page where a person confirms. Nothing has changed yet.</summary>
/// <param name="OpenThisLink">The one-use confirmation page.</param>
/// <param name="ExpiresAt">When the link stops working.</param>
/// <param name="WillDo">What confirming does.</param>
public sealed record SmartHomeConfirmationLink(string OpenThisLink, DateTimeOffset ExpiresAt, string WillDo);

/// <summary>A device with control on, as one caller may see it.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="Name">The friendly name.</param>
/// <param name="MayControl">The names of the people who may ask to switch it.</param>
public sealed record SmartHomeControlledDevice(string EntityId, string Name, IReadOnlyList<string> MayControl);

/// <summary>One line of the control log, as one caller may see it.</summary>
/// <param name="At">When (UTC).</param>
/// <param name="Person">Who.</param>
/// <param name="EntityId">The entity id.</param>
/// <param name="Action">One of the <see cref="SmartHomeControlEvent">control actions</see>.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Detail">Why, when it did not succeed.</param>
public sealed record SmartHomeControlLogLine(
    DateTimeOffset At,
    string Person,
    string EntityId,
    string Action,
    string Outcome,
    string? Detail
);

/// <summary>What the caller may control and what happened recently.</summary>
/// <param name="Devices">Devices with control on.</param>
/// <param name="Recent">The newest log lines first.</param>
public sealed record SmartHomeControlStatus(
    IReadOnlyList<SmartHomeControlledDevice> Devices,
    IReadOnlyList<SmartHomeControlLogLine> Recent
);

/// <summary>What a confirmation page shows.</summary>
/// <param name="WillDo">What confirming does.</param>
/// <param name="RequestedBy">Who asked.</param>
public sealed record SmartHomePendingControl(string WillDo, string RequestedBy);

/// <summary>What happened on the confirmation page.</summary>
/// <param name="Done">Whether the change was made, or cancelling succeeded.</param>
/// <param name="Message">What happened and what to do next.</param>
public sealed record SmartHomeControlResult(bool Done, string Message);

/// <summary>
/// Opt-in control of lights and plugs (ADR-0023). Control is off for every entity until the owner names who may switch it. No
/// method changes a device or turns control on by itself: each returns a one-use link, and the change happens only when a person
/// confirms on that page, after everything is checked again. Turning control off takes effect at once.
/// </summary>
public sealed class SmartHomeControl(
    IDbContextFactory<SmartHomeDbContext> factory,
    SmartHomeAccess access,
    SmartHomeOptions options,
    HomeAssistantClient reader,
    HomeAssistantControlClient writer,
    ISecretStore secrets,
    SmartHomeGate gate,
    TimeProvider clock
)
{
    /// <summary>How long a confirmation link works.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(5);

    private const string EnableTool = "enable_smart_home_control";
    private const string DisableTool = "disable_smart_home_control";
    private const string RequestTool = "request_smart_home_action";
    private const string StatusTool = "get_smart_home_control";
    private const string ConfirmTool = "confirm_smart_home_control";
    private const int RecentLines = 20;

    private readonly Lock _pendingLock = new();

    // Lost on restart, which only means asking again. One per person, entity and kind, so the list stays small.
    private readonly Dictionary<string, Pending> _pending = new(StringComparer.Ordinal);

    private sealed record Pending(
        Guid RequestId,
        string Action,
        Guid EntityRowId,
        string EntityId,
        string Name,
        string Login,
        Guid PersonId,
        IReadOnlyList<Guid> Controllers,
        DateTimeOffset AllowedAt,
        DateTimeOffset? ControlEnabledAt,
        string WillDo,
        DateTimeOffset ExpiresAt
    );

    /// <summary>Why control cannot apply to a device, or null when it is a light or a plug.</summary>
    /// <param name="state">The hub's current state of the entity.</param>
    /// <returns>The reason, or null.</returns>
    internal static string? NotControllable(HomeAssistantState state)
    {
        const string only = "Only lights and plugs can be controlled; locks, garage doors, alarms and everything else cannot.";
        switch (state.EntityId.Split('.')[0])
        {
            case "light":
                return null;
            case "switch":
                using (var attributes = JsonDocument.Parse(state.Attributes))
                    return attributes.RootElement.TryGetProperty("device_class", out var value)
                        && value.ValueKind == JsonValueKind.String
                        && value.GetString() == "outlet"
                        ? null
                        : $"'{state.EntityId}' is a switch that Home Assistant does not mark as a plug, and a switch can drive anything, including a garage door. {only} If it really is a plug, set it to show as Outlet in Home Assistant and try again.";
            default:
                return $"'{state.EntityId}' is not a light or a plug. {only}";
        }
    }

    /// <summary>Asks to turn control of one device on for the named people. It takes effect only once the owner confirms.</summary>
    /// <param name="entityId">An allowlisted light or plug.</param>
    /// <param name="people">Who may switch it: <c>me</c>, person ids or exact display names. Replaces any earlier list.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The confirmation link.</returns>
    /// <exception cref="ArgumentException">The entity, device type or people are not acceptable.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not the owner.</exception>
    public async Task<SmartHomeConfirmationLink> EnableAsync(
        string entityId,
        IReadOnlyList<string> people,
        CancellationToken ct = default
    )
    {
        var viewer = await access.OwnerAsync(EnableTool);
        var id = entityId?.Trim() ?? "";
        // Held until the request is waiting, so that turning control off either comes first or cancels it.
        using var held = await gate.EnterAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var (connection, entity) = await EntityAsync(db, id, ct);
        if (entity is null)
            throw new ArgumentException(
                "That entity is not being read, so control cannot be turned on for it. Allow it first with allow_smart_home_entity."
            );
        var chosen = new List<Guid>();
        foreach (var person in people ?? [])
        {
            if (person?.Trim().Equals("household", StringComparison.OrdinalIgnoreCase) == true)
                throw new ArgumentException(
                    "Control cannot be given to the whole household. Name each person who may switch this device."
                );
            chosen.Add((await access.AudienceAsync(person, viewer))!.Value);
        }
        chosen = [.. chosen.Distinct()];
        if (chosen.Count == 0)
            throw new ArgumentException(
                "Name at least one person who may switch this device ('me' or a household person's exact name or id). Nobody is included by default, not even the owner."
            );
        await RequireAudienceAsync(entity, chosen);
        await RequireControllableAsync(connection, id, ct);
        var names = await access.PeopleAsync();
        return await AddPendingAsync(
            viewer,
            entity,
            SmartHomeControlEvent.Enable,
            chosen,
            $"Let {string.Join(" and ", chosen.Select(p => names[p]))} switch {Label(entity)} on and off"
        );
    }

    /// <summary>Asks to switch a device. Nothing is sent to the hub until a person confirms.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="action"><c>on</c> or <c>off</c>.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The confirmation link.</returns>
    /// <exception cref="ArgumentException">The action is not on or off, or the device is not a light or plug.</exception>
    /// <exception cref="UnauthorizedAccessException">Control is off, or the caller may not use it.</exception>
    public async Task<SmartHomeConfirmationLink> RequestAsync(
        string entityId,
        string action,
        CancellationToken ct = default
    )
    {
        var viewer = await access.ViewerAsync(RequestTool);
        var wanted = action?.Trim().ToLowerInvariant() switch
        {
            "on" => SmartHomeControlEvent.TurnOn,
            "off" => SmartHomeControlEvent.TurnOff,
            _ => throw new ArgumentException("Say 'on' or 'off'. No other action is available."),
        };
        var id = entityId?.Trim() ?? "";
        await using var db = await factory.CreateDbContextAsync(ct);
        var (connection, entity) = await EntityAsync(db, id, ct);
        // An entity the caller may not see is answered like one that does not exist.
        if (entity is null || !viewer.CanSee(entity.SubjectId) || !entity.ControllerIds.Contains(viewer.Caller.PersonId!.Value))
        {
            await access.LogAsync(viewer.Caller, null, RequestTool, "denied", 0);
            if (entity is not null && viewer.CanSee(entity.SubjectId))
                await RecordAsync(Guid.NewGuid(), viewer.Caller.PersonId!.Value, entity, wanted, "refused", "Control is off for this person.");
            throw new UnauthorizedAccessException(
                "Control of that device is not turned on for you, so nothing was sent. The smart home owner can turn it on for a light or plug with enable_smart_home_control."
            );
        }
        try
        {
            await RequireControllableAsync(connection, id, ct);
        }
        catch (Exception ex) when (ex is ArgumentException or ToolException)
        {
            await RecordAsync(Guid.NewGuid(), viewer.Caller.PersonId!.Value, entity, wanted, "refused", ex.Message);
            throw;
        }
        return await AddPendingAsync(
            viewer,
            entity,
            wanted,
            [],
            $"Turn {(wanted == SmartHomeControlEvent.TurnOn ? "on" : "off")} {Label(entity)}"
        );
    }

    /// <summary>
    /// Turns control of one device off for everyone and cancels what is waiting for confirmation. It needs no confirmation and
    /// does not contact the hub.
    /// </summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is neither the owner nor someone who may switch the device.</exception>
    public async Task<string> DisableAsync(string entityId, CancellationToken ct = default)
    {
        var viewer = await access.ViewerAsync(DisableTool);
        var me = viewer.Caller.PersonId!.Value;
        var id = entityId?.Trim() ?? "";
        // Waits for a change that is being sent, so that nothing is sent after this returns.
        using var held = await gate.EnterAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, entity) = await EntityAsync(db, id, ct, requireConnected: false);
        var owner = access.IsOwner(viewer.Caller);
        if (!owner && entity?.ControllerIds.Contains(me) != true)
        {
            await access.LogAsync(viewer.Caller, null, DisableTool, "denied", 0);
            throw new UnauthorizedAccessException(
                "Only the smart home owner or someone who may switch that device can turn its control off. Ask the owner to do it."
            );
        }
        lock (_pendingLock)
            foreach (var state in _pending.Where(p => p.Value.EntityId == id).Select(p => p.Key).ToList())
                _pending.Remove(state);
        if (entity is null || entity.ControllerIds.Count == 0)
            return "Control of that device is already off; nothing changed.";
        entity.ControllerIds = [];
        entity.ControlEnabledAt = null;
        await db.SaveChangesAsync(ct);
        await access.LogAsync(viewer.Caller, entity.SubjectId, DisableTool, "allowed", 1);
        await RecordAsync(Guid.NewGuid(), me, entity, SmartHomeControlEvent.Disable, "done", null);
        return $"Control of {id} is off for everyone. Anything waiting for confirmation was cancelled.";
    }

    /// <summary>The devices with control on that concern the caller, and the recent control log. The owner sees all of it.</summary>
    /// <returns>The status.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<SmartHomeControlStatus> StatusAsync()
    {
        var viewer = await access.ViewerAsync(StatusTool);
        var me = viewer.Caller.PersonId!.Value;
        var owner = access.IsOwner(viewer.Caller);
        await using var db = await factory.CreateDbContextAsync();
        var names = await access.PeopleAsync();
        var entities = await db
            .Entities.AsNoTracking()
            .Where(e => e.Active && e.ControllerIds.Count > 0)
            .OrderBy(e => e.ExternalId)
            .ToListAsync();
        var devices = entities
            .Where(e => owner || (e.ControllerIds.Contains(me) && viewer.CanSee(e.SubjectId)))
            .Select(e => new SmartHomeControlledDevice(
                e.ExternalId,
                // The owner manages control but does not read another adult's entities.
                viewer.CanSee(e.SubjectId) ? e.Name : e.ExternalId,
                [.. e.ControllerIds.Select(p => names.GetValueOrDefault(p, "a removed person"))]
            ))
            .ToList();
        var events = db.ControlEvents.AsNoTracking();
        if (!owner)
            events = events.Where(e => e.PersonId == me);
        var recent = await events.OrderByDescending(e => e.At).Take(RecentLines).ToListAsync();
        await access.LogAsync(viewer.Caller, null, StatusTool, "allowed", devices.Count);
        return new SmartHomeControlStatus(
            devices,
            [
                .. recent.Select(e => new SmartHomeControlLogLine(
                    e.At,
                    names.GetValueOrDefault(e.PersonId, "a removed person"),
                    e.ExternalId,
                    e.Action,
                    e.Outcome,
                    e.Detail
                )),
            ]
        );
    }

    /// <summary>What a live confirmation link would do, or null when the link is unknown, used or expired.</summary>
    /// <param name="state">The link's state value.</param>
    /// <returns>The description.</returns>
    public async Task<SmartHomePendingControl?> PendingAsync(string? state)
    {
        Pending? pending;
        lock (_pendingLock)
            pending = Peek(state);
        if (pending is null)
            return null;
        using var scope = AuditContext.Begin(pending.Login, "web", Guid.NewGuid().ToString("N"));
        var names = await access.PeopleAsync();
        return new SmartHomePendingControl(pending.WillDo, names.GetValueOrDefault(pending.PersonId, "a removed person"));
    }

    /// <summary>Confirms or cancels from the gateway page. Everything is checked again, and the link works once.</summary>
    /// <param name="state">The link's state value.</param>
    /// <param name="approve">True to make the change, false to cancel.</param>
    /// <returns>What happened.</returns>
    public async Task<SmartHomeControlResult> ConfirmAsync(string? state, bool approve)
    {
        var gone = new SmartHomeControlResult(
            false,
            "This link has expired, was already used or was cancelled, so nothing changed. Ask your assistant for a new one."
        );
        Pending? pending;
        lock (_pendingLock)
            pending = Peek(state);
        if (pending is null)
            return gone;

        using var scope = AuditContext.Begin(pending.Login, "web", Guid.NewGuid().ToString("N"));
        SmartHomeEntity? entity = null;
        try
        {
            var viewer = await access.ViewerAsync(ConfirmTool);
            using var held = await gate.EnterAsync();
            // Used up only under the gate that turning control off holds, so one of the two always sees the other.
            lock (_pendingLock)
                if (!_pending.Remove(state!))
                    return gone;
            await using var db = await factory.CreateDbContextAsync();
            (var connection, entity) = await EntityAsync(db, pending.EntityId, CancellationToken.None);
            if (
                entity is null
                || entity.Id != pending.EntityRowId
                || entity.AllowedAt != pending.AllowedAt
                || entity.ControlEnabledAt != pending.ControlEnabledAt
            )
                return await RefuseAsync(viewer, pending, entity, "The device's sharing or control settings changed after you asked, so nothing was sent. Ask again.");
            if (!approve)
            {
                await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, "cancelled", null);
                return new(true, "Cancelled. Nothing changed.");
            }
            return pending.Action == SmartHomeControlEvent.Enable
                ? await ApplyEnableAsync(db, viewer, pending, connection, entity)
                : await ApplySwitchAsync(viewer, pending, connection, entity);
        }
        catch (Exception ex) when (ex is ToolException or ArgumentException or UnauthorizedAccessException)
        {
            var message = ex.Message + " Nothing was changed.";
            if (entity is not null)
                await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, "refused", message);
            return new(false, message);
        }
        catch (Exception ex)
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            Log.Error(ex, "Smart home confirmation failed (reference {Reference})", reference);
            return new(
                false,
                $"The request failed ({ex.GetType().Name}). The detail is in the gateway log under reference {reference}. Check the device itself before asking again."
            );
        }
    }

    private async Task<SmartHomeControlResult> ApplyEnableAsync(
        SmartHomeDbContext db,
        SmartHomeViewer viewer,
        Pending pending,
        SmartHomeConnection connection,
        SmartHomeEntity entity
    )
    {
        if (!access.IsOwner(viewer.Caller))
            return await RefuseAsync(viewer, pending, entity, "Only the smart home owner can turn control on.");
        await RequireAudienceAsync(entity, pending.Controllers);
        await RequireControllableAsync(connection, entity.ExternalId, CancellationToken.None);
        entity.ControllerIds = [.. pending.Controllers];
        entity.ControlEnabledAt = HomeAssistantClient.Microseconds(clock.GetUtcNow());
        await db.SaveChangesAsync();
        await access.LogAsync(viewer.Caller, entity.SubjectId, EnableTool, "allowed", 1);
        await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, "done", null);
        return new(true, "Control is on. Each switch still has to be confirmed. Turn it off at any time with disable_smart_home_control.");
    }

    private async Task<SmartHomeControlResult> ApplySwitchAsync(
        SmartHomeViewer viewer,
        Pending pending,
        SmartHomeConnection connection,
        SmartHomeEntity entity
    )
    {
        if (!viewer.CanSee(entity.SubjectId) || !entity.ControllerIds.Contains(pending.PersonId))
            return await RefuseAsync(viewer, pending, entity, "Control of this device is no longer turned on for you, so nothing was sent.");
        // A refusal here is logged and reported by ConfirmAsync; nothing has been sent yet.
        var token = await RequireControllableAsync(connection, entity.ExternalId, CancellationToken.None);
        // The attempt is recorded before anything is sent: if it cannot be recorded, nothing is sent.
        await access.LogAsync(viewer.Caller, entity.SubjectId, ConfirmTool, "allowed", 1);
        await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, "sending", null);
        try
        {
            await writer.SwitchAsync(connection.Origin, token, entity.ExternalId, pending.Action == SmartHomeControlEvent.TurnOn);
        }
        catch (HomeAssistantControlException ex)
        {
            Log.Warning(ex, "Home Assistant did not confirm a change to {EntityId}", entity.ExternalId);
            var message = ex.Message
                + (ex.MayHaveChanged
                    ? " The device may or may not have changed: check it before asking again."
                    : " The device was not changed.");
            await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, ex.MayHaveChanged ? "unknown" : "failed", message);
            return new(false, message);
        }
        await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, "done", null);
        return new(true, $"Home Assistant accepted the request to turn {(pending.Action == SmartHomeControlEvent.TurnOn ? "on" : "off")} {entity.Name}.");
    }

    private async Task<SmartHomeControlResult> RefuseAsync(
        SmartHomeViewer viewer,
        Pending pending,
        SmartHomeEntity? entity,
        string message
    )
    {
        await access.LogAsync(viewer.Caller, null, ConfirmTool, "denied", 0);
        if (entity is not null)
            await RecordAsync(pending.RequestId, pending.PersonId, entity, pending.Action, "refused", message);
        return new(false, message);
    }

    private async Task<(SmartHomeConnection, SmartHomeEntity?)> EntityAsync(
        SmartHomeDbContext db,
        string entityId,
        CancellationToken ct,
        bool requireConnected = true
    )
    {
        var connection = await db.Connections.SingleOrDefaultAsync(c => c.Status != SmartHomeConnection.Disconnected, ct);
        if (connection is null || (requireConnected && connection.Status != SmartHomeConnection.Connected))
        {
            if (!requireConnected)
                return (new SmartHomeConnection(), null);
            throw new ToolException(
                "Home Assistant is not connected, so nothing can be controlled. The owner can connect it with start_home_assistant_connection."
            );
        }
        return (
            connection,
            await db.Entities.SingleOrDefaultAsync(
                e => e.ConnectionId == connection.Id && e.ExternalId == entityId && e.Active,
                ct
            )
        );
    }

    // Asks the hub what the device is now, because it can be retyped or removed after being allowlisted.
    private async Task<string> RequireControllableAsync(SmartHomeConnection connection, string entityId, CancellationToken ct)
    {
        HomeAssistantAddress.Approve(connection.Origin, options.AllowedOrigins);
        var token = await secrets.ReadAsync(connection.TokenSecretId!, ct);
        var state = await reader.GetStateAsync(connection.Origin, token, entityId, ct)
            ?? throw new ArgumentException($"Home Assistant no longer has '{entityId}'. Check the hub.");
        if (NotControllable(state) is { } reason)
            throw new ArgumentException(reason);
        if (state.State == "unavailable")
            throw new ArgumentException($"Home Assistant reports '{entityId}' as unavailable. Check its power and connection, then ask again.");
        return token;
    }

    private async Task RequireAudienceAsync(SmartHomeEntity entity, IReadOnlyList<Guid> people)
    {
        if (entity.SubjectId is not { } subject)
            return;
        var allowed = await access.SeersAsync(subject);
        if (!people.All(allowed.Contains))
            throw new ArgumentException(
                "Someone named cannot see this device, so they cannot be given control of it. Name only the person it is shared with or their guardians, or share it with the household first."
            );
    }

    private async Task<SmartHomeConfirmationLink> AddPendingAsync(
        SmartHomeViewer viewer,
        SmartHomeEntity entity,
        string action,
        IReadOnlyList<Guid> controllers,
        string willDo
    )
    {
        var me = viewer.Caller.PersonId!.Value;
        var pending = new Pending(
            Guid.NewGuid(),
            action,
            entity.Id,
            entity.ExternalId,
            entity.Name,
            viewer.Caller.Login,
            me,
            controllers,
            entity.AllowedAt,
            entity.ControlEnabledAt,
            willDo,
            clock.GetUtcNow() + LinkLifetime
        );
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        await RecordAsync(pending.RequestId, me, entity, action, "requested", null);
        lock (_pendingLock)
        {
            var enable = action == SmartHomeControlEvent.Enable;
            foreach (
                var old in _pending
                    .Where(p =>
                        p.Value.ExpiresAt <= clock.GetUtcNow()
                        || (p.Value.PersonId == me && p.Value.EntityRowId == entity.Id && p.Value.Action == SmartHomeControlEvent.Enable == enable)
                    )
                    .Select(p => p.Key)
                    .ToList()
            )
                _pending.Remove(old);
            _pending[state] = pending;
        }
        return new SmartHomeConfirmationLink(
            $"{options.PublicUrl.TrimEnd('/')}/smarthome/confirm?state={state}",
            pending.ExpiresAt,
            willDo
        );
    }

    private Pending? Peek(string? state) =>
        !string.IsNullOrEmpty(state)
        && _pending.TryGetValue(state, out var p)
        && p.ExpiresAt > clock.GetUtcNow()
            ? p
            : null;

    private async Task RecordAsync(
        Guid requestId,
        Guid personId,
        SmartHomeEntity entity,
        string action,
        string outcome,
        string? detail
    )
    {
        await using var db = await factory.CreateDbContextAsync();
        db.ControlEvents.Add(
            new SmartHomeControlEvent
            {
                HouseholdId = entity.HouseholdId,
                RequestId = requestId,
                PersonId = personId,
                ExternalId = entity.ExternalId,
                Action = action,
                Outcome = outcome,
                Detail = detail is { Length: > 1000 } ? detail[..1000] : detail,
                At = HomeAssistantClient.Microseconds(clock.GetUtcNow()),
            }
        );
        await db.SaveChangesAsync();
    }

    private static string Label(SmartHomeEntity entity) => $"{entity.Name} ({entity.ExternalId})";
}
