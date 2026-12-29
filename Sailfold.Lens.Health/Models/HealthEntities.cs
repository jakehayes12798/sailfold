namespace Sailfold.Lens.Health.Models;

/// <summary>The sensitivity tiers a health record can have.</summary>
public static class Sensitivity
{
    /// <summary>The ordinary tier.</summary>
    public const string Standard = "standard";
    /// <summary>The tier that needs explicit permission to share.</summary>
    public const string Sensitive = "sensitive";

    /// <summary>Whether a value is a known tier.</summary>
    /// <param name="s">The value to check.</param>
    /// <returns>Whether it is <c>standard</c> or <c>sensitive</c>.</returns>
    public static bool IsValid(string? s) => s is Standard or Sensitive;

    /// <summary>The more sensitive of two tiers, so a record is never silently downgraded.</summary>
    public static string Max(string a, string b) =>
        a == Sensitive || b == Sensitive ? Sensitive : Standard;
}

/// <summary>An organization that produced records. Its default sensitivity applies to what it supplies.</summary>
public class Provider
{
    /// <summary>The provider's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The provider's name.</summary>
    public string Name { get; set; } = "";
    /// <summary>The kind of organization, when recorded.</summary>
    public string? Kind { get; set; }
    /// <summary>The sensitivity applied to what this provider supplies.</summary>
    public string DefaultSensitivity { get; set; } = Sensitivity.Standard;
    /// <summary>Free-text notes.</summary>
    public string? Notes { get; set; }
    /// <summary>When the provider was added.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A person's standing sign-in to one health system's patient portal, so their record can be refreshed without signing in
/// again. The refresh token itself is not stored here: it lives in Secrets Manager and this row holds only that secret's id.
/// </summary>
public class HealthConnection
{
    /// <summary>The connection works and is synced.</summary>
    public const string Active = "active";
    /// <summary>The person must sign in again.</summary>
    public const string NeedsReconnect = "needs-reconnect";
    /// <summary>A disconnection has started; the connection is no longer used and a repeat call finishes removing it.</summary>
    public const string Disconnecting = "disconnecting";

    /// <summary>The connection's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person whose record is synced.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The provider the record comes from.</summary>
    public Guid ProviderId { get; set; }
    /// <summary>The base address of the FHIR server.</summary>
    public string FhirBase { get; set; } = "";
    /// <summary>The person's patient id on that server.</summary>
    public string PatientFhirId { get; set; } = "";
    /// <summary>The Secrets Manager id of the refresh token; the token itself is not stored here.</summary>
    public string RefreshTokenSecretId { get; set; } = "";

    /// <summary>The Secrets Manager id of this health system's client secret. Null means the default one in configuration.</summary>
    public string? ClientSecretId { get; set; }

    /// <summary>The public OAuth client id used for this connection; null uses the configured default.</summary>
    public string? ClientId { get; set; }

    /// <summary>True when this connection uses a public PKCE client and must never send a client secret.</summary>
    public bool PublicClient { get; set; }

    /// <summary>An explicitly trusted OAuth host for servers whose SMART endpoints are hosted separately from FHIR.</summary>
    public string? TrustedAuthorizationHost { get; set; }
    /// <summary>The connection's status.</summary>
    public string Status { get; set; } = Active;
    /// <summary>When the connection was made.</summary>
    public DateTimeOffset ConnectedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the last successful sync finished.</summary>
    public DateTimeOffset? LastSyncedAt { get; set; }
    /// <summary>Why the last sync failed or was only partial, or null after a complete success.</summary>
    public string? LastError { get; set; }
}

/// <summary>One FHIR R4 resource version with its provenance (ADR-0013).</summary>
public class HealthResource
{
    /// <summary>The row's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person the record is about.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The FHIR resource type.</summary>
    public string ResourceType { get; set; } = "";
    /// <summary>The resource's FHIR id.</summary>
    public string FhirId { get; set; } = "";
    /// <summary>The version number, starting at 1.</summary>
    public int Version { get; set; } = 1;
    /// <summary>Whether this is the current version.</summary>
    public bool IsCurrent { get; set; } = true;

    /// <summary>Provider or self_reported, for Health Lens interpretation.</summary>
    public string SourceKind { get; set; } = "provider";

    /// <summary>Portal, document or user, for shared provenance across Lenses.</summary>
    public string SourceType { get; set; } = "document";

    /// <summary>Person who made the assertion; distinct from <see cref="SubjectId">SubjectId</see> for guardian reports.</summary>
    public Guid? ReporterId { get; set; }

    /// <summary>When this source asserted the resource, independent of clinical effective time.</summary>
    public DateTimeOffset AssertedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Current or stopped; stopping updates this row and adds a new claim, so the earlier claim is kept.</summary>
    public string ClaimStatus { get; set; } = "current";

    /// <summary>Shared core claim row for this assertion.</summary>
    public Guid? FactClaimId { get; set; }

    /// <summary>The resource exactly as the source sent it (jsonb).</summary>
    public string Resource { get; set; } = "{}";
    /// <summary>The clinical date of the record, when it has one.</summary>
    public DateTimeOffset? EffectiveAt { get; set; }
    /// <summary>The code system of the main code.</summary>
    public string? CodeSystem { get; set; }
    /// <summary>The main code.</summary>
    public string? Code { get; set; }
    /// <summary>The readable name of the record.</summary>
    public string? Display { get; set; }
    /// <summary>The record's sensitivity tier.</summary>
    public string Sensitivity { get; set; } = Models.Sensitivity.Standard;
    /// <summary>The provider that supplied the record, when known.</summary>
    public Guid? ProviderId { get; set; }
    /// <summary>The document the record was imported from, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
    /// <summary>The import run that stored this version.</summary>
    public Guid? IngestRunId { get; set; }
    /// <summary>The source's own identifier for the record.</summary>
    public string? SourceRecordId { get; set; }
    /// <summary>A hash of the content, used to detect changes and duplicates.</summary>
    public string ContentHash { get; set; } = "";
    /// <summary>The version of the mapping that produced the record.</summary>
    public string MappingVersion { get; set; } = "";
    /// <summary>When this version was stored.</summary>
    public DateTimeOffset IngestedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When this version was replaced, or null while it is current.</summary>
    public DateTimeOffset? SupersededAt { get; set; }
}

/// <summary>One import of health data.</summary>
public class IngestRun
{
    /// <summary>The run's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The person the import was for.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The provider the data came from, when known.</summary>
    public Guid? ProviderId { get; set; }
    /// <summary>The imported document, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
    /// <summary>When the run started.</summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the run ended, or null while it is running.</summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>The result of the run.</summary>
    public string Outcome { get; set; } = "running";
    /// <summary>Records added.</summary>
    public int Added { get; set; }
    /// <summary>Records updated.</summary>
    public int Updated { get; set; }
    /// <summary>Records skipped because nothing changed.</summary>
    public int Skipped { get; set; }
    /// <summary>Entries that could not be converted.</summary>
    public int Unsupported { get; set; }

    /// <summary>JSON array of warning strings.</summary>
    public string Warnings { get; set; } = "[]";
    /// <summary>The version of the mapper that ran.</summary>
    public string MapperVersion { get; set; } = "";
    /// <summary>The login or process that started the run.</summary>
    public string Actor { get; set; } = "";
}

/// <summary>Append-only audit of health writes (a database trigger rejects update and delete).</summary>
public class HealthChangeLogEntry
{
    /// <summary>The entry's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>When the change happened.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>What was done.</summary>
    public string Action { get; set; } = "";
    /// <summary>The kind of record that changed.</summary>
    public string Kind { get; set; } = "";
    /// <summary>The record that changed.</summary>
    public Guid RecordId { get; set; }
    /// <summary>The person the record is about, when known.</summary>
    public Guid? SubjectId { get; set; }
    /// <summary>The record before the change.</summary>
    public string? Before { get; set; }
    /// <summary>The record after the change.</summary>
    public string? After { get; set; }
    /// <summary>The login or process that made the change.</summary>
    public string Actor { get; set; } = "local";
    /// <summary>The surface the request came through.</summary>
    public string Origin { get; set; } = "local";
    /// <summary>Correlates the entries written for one request.</summary>
    public string RequestId { get; set; } = "";
}

/// <summary>
/// One committed deletion of a person's Health Lens data: who asked, when, how much, and what outside the database still has to be
/// removed. It holds no record content.
/// </summary>
public class HealthDataDeletion
{
    /// <summary>Gets or sets the deletion identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();


    /// <summary>Gets or sets the person whose data was deleted.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Gets or sets the person who confirmed the deletion.</summary>
    public Guid RequestedBy { get; set; }

    /// <summary>Gets or sets when the database deletion was committed.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets when the last stored file and saved sign-in were removed, or null while any remain.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Gets or sets the JSON counts per category.</summary>
    public string Counts { get; set; } = "{}";

    /// <summary>Gets or sets the JSON list of files and saved sign-ins still to be removed.</summary>
    public string Pending { get; set; } = "[]";
}
