namespace Sailfold.Data;

/// <summary>The ownership and administration boundary (ADR-0006, ADR-0002).</summary>
public class Household
{
    /// <summary>The household's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The household's name.</summary>
    public string Name { get; set; } = "";
    /// <summary>When the record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>What kind of thing a data subject is.</summary>
public enum DataSubjectKind
{
    /// <summary>A person.</summary>
    Person,
    /// <summary>A pet.</summary>
    Pet,
    /// <summary>The household as a whole.</summary>
    Household,
}

/// <summary>
/// The person, pet, or household a record belongs to (ADR-0006). Domain Lenses hang their own
/// detail tables off this row, e.g. <c>pets.pet</c> shares its primary key with a Pet-kind subject.
/// </summary>
public class DataSubject
{
    /// <summary>The subject's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Whether the subject is a person, a pet or the household.</summary>
    public DataSubjectKind Kind { get; set; }
    /// <summary>The name shown to members.</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>When the record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// An original source document (e.g. a vet PDF) retained on disk, with provenance (ADR-0010).
/// Deduplicated per household by content hash.
/// </summary>
public class SourceDocument
{
    /// <summary>The document's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The subject the document is about, when known.</summary>
    public Guid? SubjectId { get; set; }
    /// <summary>The Lens domain that imported the document.</summary>
    public string Domain { get; set; } = "";
    /// <summary>The original file name.</summary>
    public string FileName { get; set; } = "";
    /// <summary>The media type of the file.</summary>
    public string ContentType { get; set; } = "";
    /// <summary>The SHA-256 hash of the content.</summary>
    public string Sha256 { get; set; } = "";
    /// <summary>The size of the content in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Path relative to the configured document-store root.</summary>
    public string StoragePath { get; set; } = "";
    /// <summary>When the document was imported.</summary>
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Free-text notes.</summary>
    public string? Notes { get; set; }
}

/// <summary>Links a login (issuer-qualified subject, or "local" for the PC's own Lens) to a Person (ADR-0006).</summary>
public class PersonAccount
{
    /// <summary>The account link's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The sign-in name the person uses.</summary>
    public string Login { get; set; } = "";
    /// <summary>The person the login belongs to.</summary>
    public Guid PersonId { get; set; }
    /// <summary>When the record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>An explicit guardian-to-child relationship; active when today is within StartsOn..EndsOn (ADR-0006).</summary>
public class Guardianship
{
    /// <summary>The guardianship's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The adult who is guardian.</summary>
    public Guid GuardianId { get; set; }
    /// <summary>The child being looked after.</summary>
    public Guid ChildId { get; set; }
    /// <summary>The first day the guardianship applies.</summary>
    public DateOnly StartsOn { get; set; }
    /// <summary>The last day the guardianship applies, or null while it is open-ended.</summary>
    public DateOnly? EndsOn { get; set; }
    /// <summary>When the record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A data subject lets another person see a domain. Revoked or expired grants have no effect (ADR-0006).</summary>
public class AccessGrant
{
    /// <summary>The grant's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The subject whose records are shared.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The person given access.</summary>
    public Guid GranteeId { get; set; }
    /// <summary>The Lens domain the grant covers.</summary>
    public string Domain { get; set; } = "";
    /// <summary>Whether sensitive records are included.</summary>
    public bool IncludesSensitive { get; set; }
    /// <summary>The level of access, such as <c>read</c>.</summary>
    public string Level { get; set; } = "read";
    /// <summary>When the record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>The person who created the grant.</summary>
    public Guid? CreatedBy { get; set; }
    /// <summary>When the grant stops applying, or null when it does not expire.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
    /// <summary>When the grant was revoked, or null while it has not been.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
    /// <summary>The person who revoked the grant.</summary>
    public Guid? RevokedBy { get; set; }
    /// <summary>Free-text note about the grant.</summary>
    public string? Note { get; set; }

    /// <summary>Whether the grant is neither revoked nor expired at the given time.</summary>
    /// <param name="now">The time to check against.</param>
    public bool IsActive(DateTimeOffset now) =>
        RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);
}

/// <summary>Append-only: one row per grant created or revoked.</summary>
public class GrantEvent
{
    /// <summary>The event's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>When the change happened.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>The grant that changed.</summary>
    public Guid GrantId { get; set; }
    /// <summary>What was done to the grant.</summary>
    public string Action { get; set; } = "";
    /// <summary>The subject whose records the grant covers.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The person given access.</summary>
    public Guid GranteeId { get; set; }
    /// <summary>The Lens domain the grant covers.</summary>
    public string Domain { get; set; } = "";
    /// <summary>Whether sensitive records are included.</summary>
    public bool IncludesSensitive { get; set; }
    /// <summary>The person who made the change, when known.</summary>
    public Guid? ActorPersonId { get; set; }
    /// <summary>The login or process that made the change.</summary>
    public string Actor { get; set; } = "";
    /// <summary>The surface the request came through.</summary>
    public string Origin { get; set; } = "";
    /// <summary>Correlates the entries written for one request.</summary>
    public string RequestId { get; set; } = "";
    /// <summary>Free-text note about the change.</summary>
    public string? Note { get; set; }
}

/// <summary>Append-only: every read of a person's data by someone else, and every denial.</summary>
public class AccessLogEntry
{
    /// <summary>The entry's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>When the access happened.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;


    /// <summary>The person who made the request, when known.</summary>
    public Guid? CallerPersonId { get; set; }
    /// <summary>The login or process that made the request.</summary>
    public string Actor { get; set; } = "";
    /// <summary>The subject whose records were accessed, when there is one.</summary>
    public Guid? SubjectId { get; set; }
    /// <summary>The Lens domain that was accessed.</summary>
    public string Domain { get; set; } = "";
    /// <summary>The tool that was called.</summary>
    public string Tool { get; set; } = "";
    /// <summary>The result of the access check.</summary>
    public string Outcome { get; set; } = "";
    /// <summary>How many records were involved.</summary>
    public int Count { get; set; }
    /// <summary>The surface the request came through.</summary>
    public string Origin { get; set; } = "";
    /// <summary>Correlates the entries written for one request.</summary>
    public string RequestId { get; set; } = "";
}

/// <summary>A sourced assertion about one fact in any Lens. Claims are append-only; corrections create new rows.</summary>
public class FactClaim
{
    /// <summary>Gets or sets the unique claim identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();


    /// <summary>Gets or sets the subject whose fact is asserted.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Gets or sets the Lens that owns the fact.</summary>
    public string Lens { get; set; } = "";

    /// <summary>Gets or sets the stable key identifying the asserted fact.</summary>
    public string FactKey { get; set; } = "";

    /// <summary>Gets or sets the JSON value asserted by this claim.</summary>
    public string Value { get; set; } = "";

    /// <summary>Gets or sets whether the source is a portal, document, or user.</summary>
    public string SourceKind { get; set; } = "document";

    /// <summary>Gets or sets whether this is a fact, correction, or self-reported assertion.</summary>
    public string ClaimType { get; set; } = "fact";

    /// <summary>Gets or sets the claim lifecycle status, such as active or stopped.</summary>
    public string ClaimStatus { get; set; } = "active";

    /// <summary>Gets or sets the source identifier or description.</summary>
    public string Source { get; set; } = "";

    /// <summary>Gets or sets when the source asserted the value.</summary>
    public DateTimeOffset AssertedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the person who entered or corrected the claim, when known.</summary>
    public Guid? ActorSubjectId { get; set; }

    /// <summary>Gets or sets the linked source document, when one exists.</summary>
    public Guid? SourceDocumentId { get; set; }

    /// <summary>Gets or sets whether this claim currently provides the effective value.</summary>
    public bool IsEffective { get; set; }

    /// <summary>Gets or sets the earlier claim this assertion supersedes.</summary>
    public Guid? SupersedesId { get; set; }
}

/// <summary>An unresolved disagreement between claims, retained until a household member resolves it.</summary>
public class FactConflict
{
    /// <summary>Gets or sets the unique conflict identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();


    /// <summary>Gets or sets the subject whose claims disagree.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>Gets or sets the Lens that owns the fact.</summary>
    public string Lens { get; set; } = "";

    /// <summary>Gets or sets the key identifying the disagreeing fact.</summary>
    public string FactKey { get; set; } = "";

    /// <summary>Gets or sets the retained existing claim identifier.</summary>
    public Guid ExistingClaimId { get; set; }

    /// <summary>Gets or sets the newly received competing claim identifier.</summary>
    public Guid IncomingClaimId { get; set; }

    /// <summary>Gets or sets when the conflict was recorded.</summary>
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets when the conflict was resolved, or null while it is open.</summary>
    public DateTimeOffset? ResolvedAt { get; set; }

    /// <summary>Gets or sets the recorded resolution decision.</summary>
    public string? Resolution { get; set; }

    /// <summary>Gets or sets the claim selected as effective after resolution.</summary>
    public Guid? ResolvedClaimId { get; set; }

    /// <summary>Gets or sets the person who resolved the conflict.</summary>
    public Guid? ResolvedBy { get; set; }
}
