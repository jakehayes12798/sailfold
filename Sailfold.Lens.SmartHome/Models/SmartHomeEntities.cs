namespace Sailfold.Lens.SmartHome.Models;

/// <summary>The household's link to one Home Assistant instance. Holds no token, only the id of the secret that does.</summary>
public sealed class SmartHomeConnection
{
    /// <summary>The status of a connection that is read from.</summary>
    public const string Connected = "connected";

    /// <summary>The status of a connection whose token the hub rejected; reading stops until a new token is entered.</summary>
    public const string NeedsReconnect = "needs_reconnect";

    /// <summary>The status of a connection the household ended.</summary>
    public const string Disconnected = "disconnected";

    /// <summary>The row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that owns the connection.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The operator-approved origin, such as <c>http://homeassistant.local:8123</c>.</summary>
    public string Origin { get; set; } = "";

    /// <summary>The Secrets Manager id of the access token; null once the token has been deleted.</summary>
    public string? TokenSecretId { get; set; }

    /// <summary>One of <see cref="Connected">Connected</see>, <see cref="NeedsReconnect">NeedsReconnect</see> or <see cref="Disconnected">Disconnected</see>.</summary>
    public string Status { get; set; } = Connected;

    /// <summary>The time zone the hub reports, such as <c>America/New_York</c>. Stored times are UTC.</summary>
    public string? HubTimeZone { get; set; }

    /// <summary>The Home Assistant version last reported.</summary>
    public string? HubVersion { get; set; }

    /// <summary>The login that connected the hub.</summary>
    public string ConnectedBy { get; set; } = "";

    /// <summary>When the hub was connected (UTC).</summary>
    public DateTimeOffset ConnectedAt { get; set; }

    /// <summary>When the hub was disconnected (UTC).</summary>
    public DateTimeOffset? DisconnectedAt { get; set; }

    /// <summary>When reading was last attempted (UTC).</summary>
    public DateTimeOffset? LastSyncAt { get; set; }

    /// <summary>When every selected entity was last read successfully (UTC).</summary>
    public DateTimeOffset? LastSuccessAt { get; set; }

    /// <summary>Why the last attempt failed, with the next step; null after a success. Holds no token.</summary>
    public string? LastError { get; set; }
}

/// <summary>One allowlisted Home Assistant entity and the last state read for it. Only allowlisted entities have a row.</summary>
public sealed class SmartHomeEntity
{
    /// <summary>The row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that owns the row.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The connection the entity belongs to.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>The Home Assistant entity id, such as <c>sensor.hallway_temperature</c>.</summary>
    public string ExternalId { get; set; } = "";

    /// <summary>The one person who may see it (with their guardians); null means every linked household member.</summary>
    public Guid? SubjectId { get; set; }

    /// <summary>False once removed from the allowlist or disconnected; the entity is then no longer read.</summary>
    public bool Active { get; set; } = true;

    /// <summary>The entity's friendly name.</summary>
    public string Name { get; set; } = "";

    /// <summary>The Home Assistant domain, such as <c>sensor</c>.</summary>
    public string Domain { get; set; } = "";

    /// <summary>The last state read, or null before the first read and after removal.</summary>
    public string? State { get; set; }

    /// <summary>The kept attributes of the last state, as a JSON object.</summary>
    public string? Attributes { get; set; }

    /// <summary>The hub's time the state value last changed (UTC).</summary>
    public DateTimeOffset? SourceChangedAt { get; set; }

    /// <summary>The hub's time the state or its attributes last changed (UTC).</summary>
    public DateTimeOffset? SourceUpdatedAt { get; set; }

    /// <summary>The hub's time the entity last reported, even without a change (UTC).</summary>
    public DateTimeOffset? SourceReportedAt { get; set; }

    /// <summary>When GuardianEye last read the entity from the hub (UTC).</summary>
    public DateTimeOffset? RefreshedAt { get; set; }

    /// <summary>True when the hub no longer has the entity.</summary>
    public bool Missing { get; set; }

    /// <summary>
    /// The hub's last-updated time of the state at the moment this audience was set. Only later changes become history, so a new
    /// audience never receives what happened before it was chosen. It is a hub time, so GuardianEye's own clock does not matter.
    /// </summary>
    public DateTimeOffset BaselineUpdatedAt { get; set; }

    /// <summary>How far history has been read (hub time, UTC).</summary>
    public DateTimeOffset? HistorySyncedThrough { get; set; }

    /// <summary>When the entity was allowlisted with its current audience (GuardianEye time, UTC).</summary>
    public DateTimeOffset AllowedAt { get; set; }

    /// <summary>The people who may ask to switch the device (ADR-0023). Empty, the default, means control is off.</summary>
    public List<Guid> ControllerIds { get; set; } = [];

    /// <summary>When control was last turned on (UTC); null while it is off.</summary>
    public DateTimeOffset? ControlEnabledAt { get; set; }
}

/// <summary>
/// One line of the control log (ADR-0023): a request to turn control on or off, or to switch a device, and what came of it. Rows
/// are only added. It holds no token.
/// </summary>
public sealed class SmartHomeControlEvent
{
    /// <summary>The action of turning control on.</summary>
    public const string Enable = "enable_control";

    /// <summary>The action of turning control off.</summary>
    public const string Disable = "disable_control";

    /// <summary>The action of turning a device on.</summary>
    public const string TurnOn = "turn_on";

    /// <summary>The action of turning a device off.</summary>
    public const string TurnOff = "turn_off";

    /// <summary>The row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that owns the row.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Ties the lines of one request together.</summary>
    public Guid RequestId { get; set; }

    /// <summary>The person who asked.</summary>
    public Guid PersonId { get; set; }

    /// <summary>The Home Assistant entity id.</summary>
    public string ExternalId { get; set; } = "";

    /// <summary><see cref="Enable">Enable</see>, <see cref="Disable">Disable</see>, <see cref="TurnOn">TurnOn</see> or <see cref="TurnOff">TurnOff</see>.</summary>
    public string Action { get; set; } = "";

    /// <summary><c>requested</c>, <c>refused</c>, <c>cancelled</c>, <c>sending</c>, <c>done</c>, <c>failed</c> or <c>unknown</c>.</summary>
    public string Outcome { get; set; } = "";

    /// <summary>Why it did not succeed; null otherwise.</summary>
    public string? Detail { get; set; }

    /// <summary>When (UTC).</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>One state of an allowlisted entity as the hub reported it: the history, with its provenance.</summary>
public sealed class SmartHomeStateChange
{
    /// <summary>The row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that owns the row.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The allowlisted entity.</summary>
    public Guid EntityId { get; set; }

    /// <summary>The audience in force when the row was captured; changing the entity's audience later does not change it.</summary>
    public Guid? SubjectId { get; set; }

    /// <summary>The state value, including <c>unavailable</c> and <c>unknown</c>.</summary>
    public string State { get; set; } = "";

    /// <summary>The kept attributes, as a JSON object.</summary>
    public string Attributes { get; set; } = "{}";

    /// <summary>The hub's time the state value last changed (UTC).</summary>
    public DateTimeOffset SourceChangedAt { get; set; }

    /// <summary>The hub's time of this record (UTC). Unique per entity, so repeats are ignored.</summary>
    public DateTimeOffset SourceUpdatedAt { get; set; }

    /// <summary>When GuardianEye stored it (UTC).</summary>
    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>The sync run that stored it.</summary>
    public Guid SyncRunId { get; set; }
}

/// <summary>One attempt to read the hub (ADR-0010 sync history).</summary>
public sealed class SmartHomeSyncRun
{
    /// <summary>The row id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The household that owns the row.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The connection read.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Who started it: a login, or <c>smarthome-sync</c> for the timer.</summary>
    public string Actor { get; set; } = "";

    /// <summary>Start time (UTC).</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>End time (UTC).</summary>
    public DateTimeOffset FinishedAt { get; set; }

    /// <summary><c>ok</c>, <c>partial</c> or <c>failed</c>.</summary>
    public string Outcome { get; set; } = "";

    /// <summary>How many history rows were added.</summary>
    public int Added { get; set; }

    /// <summary>Why it was not fully successful; holds no token.</summary>
    public string? Error { get; set; }
}
