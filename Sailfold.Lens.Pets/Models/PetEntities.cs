using Sailfold.Data;

namespace Sailfold.Lens.Pets.Models;

/// <summary>
/// Species-agnostic pet profile. Shares its key with a Pet-kind <see cref="DataSubject">DataSubject</see>, so a dog, rabbit,
/// or anything else is just another row; nothing here is cat-specific.
/// Species, breed and reproductive status mirror the HL7 FHIR R4 <c>patient-animal</c> extension: free text
/// plus an optional code (SNOMED CT Veterinary Extension where known), so a FHIR export is a direct mapping.
/// </summary>
public class Pet
{
    /// <summary>The pet's data subject id.</summary>
    public Guid SubjectId { get; set; }
    /// <summary>The shared record that holds the pet's name.</summary>
    public DataSubject? Subject { get; set; }
    /// <summary>The species, such as cat or dog.</summary>
    public string Species { get; set; } = "";

    /// <summary>Other names the household uses for this pet (nicknames, the name on a clinic record). Matched like the main name.</summary>
    public List<PetAlias> Aliases { get; set; } = [];
    /// <summary>The optional code for the species.</summary>
    public string? SpeciesCode { get; set; }
    /// <summary>The breed.</summary>
    public string? Breed { get; set; }
    /// <summary>The optional code for the breed.</summary>
    public string? BreedCode { get; set; }

    /// <summary>Neutered or Intact (FHIR genderStatus).</summary>
    public string? ReproductiveStatus { get; set; }
    /// <summary>The pet's sex.</summary>
    public string? Sex { get; set; }
    /// <summary>The pet's colour or markings.</summary>
    public string? Color { get; set; }
    /// <summary>The date of birth.</summary>
    public DateOnly? BirthDate { get; set; }
    /// <summary>Whether the date of birth is an estimate.</summary>
    public bool BirthDateApproximate { get; set; }
    /// <summary>When the household got the pet.</summary>
    public DateOnly? AcquiredOn { get; set; }

    /// <summary>Active, Deceased, or Missing. Only Active pets appear in default queries.</summary>
    public string Status { get; set; } = "Active";

    /// <summary>Date of death or of going missing, when Status is not Active.</summary>
    public DateOnly? StatusDate { get; set; }
    /// <summary>The microchip number.</summary>
    public string? Microchip { get; set; }
    /// <summary>Free-text notes.</summary>
    public string? Notes { get; set; }
}

/// <summary>A visit to a veterinarian.</summary>
public class Visit
{
    /// <summary>The visit's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The pet seen.</summary>
    public Guid PetId { get; set; }
    /// <summary>The date of the visit.</summary>
    public DateOnly Date { get; set; }
    /// <summary>The clinic visited.</summary>
    public string? Clinic { get; set; }
    /// <summary>Who saw the pet.</summary>
    public string? Veterinarian { get; set; }
    /// <summary>Why the pet was seen.</summary>
    public string? Reason { get; set; }
    /// <summary>What happened at the visit.</summary>
    public string? Summary { get; set; }
    /// <summary>What the visit cost.</summary>
    public decimal? Cost { get; set; }
    /// <summary>The document the record came from, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
}

/// <summary>A vaccine given to a pet.</summary>
public class Vaccination
{
    /// <summary>The vaccination's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The pet vaccinated.</summary>
    public Guid PetId { get; set; }
    /// <summary>The vaccine's name.</summary>
    public string Vaccine { get; set; } = "";
    /// <summary>The date it was given.</summary>
    public DateOnly AdministeredOn { get; set; }
    /// <summary>The date the next dose is due.</summary>
    public DateOnly? NextDueOn { get; set; }
    /// <summary>The vaccine lot number.</summary>
    public string? LotNumber { get; set; }
    /// <summary>The vaccine's manufacturer.</summary>
    public string? Manufacturer { get; set; }
    /// <summary>The visit at which it was given, when recorded.</summary>
    public Guid? VisitId { get; set; }
    /// <summary>The document the record came from, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
}

/// <summary>A medication a pet takes or took.</summary>
public class Medication
{
    /// <summary>The medication's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The pet it is for.</summary>
    public Guid PetId { get; set; }
    /// <summary>The medication's name.</summary>
    public string Name { get; set; } = "";
    /// <summary>The dose.</summary>
    public string? Dose { get; set; }
    /// <summary>How it is given.</summary>
    public string? Route { get; set; }
    /// <summary>How often it is given.</summary>
    public string? Frequency { get; set; }
    /// <summary>The date the course started.</summary>
    public DateOnly? StartedOn { get; set; }
    /// <summary>The date the course ended, or null while it continues.</summary>
    public DateOnly? EndedOn { get; set; }

    /// <summary>An explicitly recorded date when the medication needs review or renewal.</summary>
    public DateOnly? NextDueOn { get; set; }
    /// <summary>Why it was prescribed.</summary>
    public string? Reason { get; set; }
    /// <summary>The document the record came from, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
}

/// <summary>A health condition of a pet.</summary>
public class Condition
{
    /// <summary>The condition's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The pet that has it.</summary>
    public Guid PetId { get; set; }
    /// <summary>The condition's name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Active, Resolved, or Chronic.</summary>
    public string Status { get; set; } = "Active";
    /// <summary>The date it started.</summary>
    public DateOnly? OnsetOn { get; set; }
    /// <summary>The date it was resolved.</summary>
    public DateOnly? ResolvedOn { get; set; }
    /// <summary>Free-text notes.</summary>
    public string? Notes { get; set; }
    /// <summary>The document the record came from, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
}

/// <summary>A single observed value: weight, a lab result, temperature, etc. Units are UCUM where known.</summary>
public class Measurement
{
    /// <summary>The measurement's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The pet measured.</summary>
    public Guid PetId { get; set; }
    /// <summary>What was measured, such as weight.</summary>
    public string Kind { get; set; } = "";
    /// <summary>The measured value.</summary>
    public decimal Value { get; set; }
    /// <summary>The unit of the value.</summary>
    public string? Unit { get; set; }
    /// <summary>The date it was observed.</summary>
    public DateOnly ObservedOn { get; set; }
    /// <summary>The normal range given for the value.</summary>
    public string? ReferenceRange { get; set; }

    /// <summary>Optional LOINC (or other) code, kept alongside the plain-text <see cref="Kind">Kind</see>.</summary>
    public string? Code { get; set; }
    /// <summary>The visit at which it was measured, when recorded.</summary>
    public Guid? VisitId { get; set; }
    /// <summary>The document the record came from, when there is one.</summary>
    public Guid? SourceDocumentId { get; set; }
}

/// <summary>An additional name for a pet. Unique across the household, case-insensitively.</summary>
public class PetAlias
{
    /// <summary>The alias's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The pet the alias names.</summary>
    public Guid PetId { get; set; }
    /// <summary>The other name.</summary>
    public string Alias { get; set; } = "";

    /// <summary>Lowercased alias, computed by the database, used for the uniqueness constraint.</summary>
    public string AliasKey { get; private set; } = "";
}

/// <summary>Audit trail of changes to and access to pet records, with what a record looked like before and after.</summary>
public class ChangeLogEntry
{
    /// <summary>The entry's identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>When the change happened.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;


    /// <summary>What happened: create, update, delete, approve, reject, extract, revoke, read, denied, imported or deduplicated.</summary>
    public string Action { get; set; } = "";

    /// <summary>visit, vaccination, medication, condition, measurement, pet, clinic, care_share, source_document, extraction or extraction_candidate.</summary>
    public string Kind { get; set; } = "";
    /// <summary>The record that was changed or accessed.</summary>
    public Guid RecordId { get; set; }
    /// <summary>The pet the record is about, when there is one.</summary>
    public Guid? PetId { get; set; }

    /// <summary>JSON of the record before the change; an empty object when there was none.</summary>
    public string Before { get; set; } = "";

    /// <summary>JSON of the record after the change; null for deletions.</summary>
    public string? After { get; set; }
    /// <summary>The login or process responsible.</summary>
    public string Actor { get; set; } = "local";
    /// <summary>The surface the request came through.</summary>
    public string Origin { get; set; } = "local";
    /// <summary>Correlates the entries written for one request.</summary>
    public string RequestId { get; set; } = "";
}

/// <summary>
/// A medical fact proposed from a clinic PDF, held for human review. It is not a domain record: nothing reaches the visit, vaccination,
/// medication, condition or measurement tables until the user approves it, and the candidate keeps its source page and excerpt afterwards
/// as the provenance of the record it became.
/// </summary>
public class ExtractionCandidate
{
    /// <summary>Candidate id, passed to the approve and reject tools.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The pet the document was extracted for.</summary>
    public Guid PetId { get; set; }

    /// <summary>The retained original PDF the candidate was read from.</summary>
    public Guid SourceDocumentId { get; set; }

    /// <summary>visit, vaccination, medication, condition or measurement: the record this would become.</summary>
    public string Kind { get; set; } = "";

    /// <summary>Hash of the kind and proposed values, so extracting the same document again stages nothing twice.</summary>
    public string CandidateKey { get; set; } = "";

    /// <summary>1-based PDF page the values were read from.</summary>
    public int Page { get; set; }

    /// <summary>Position of the line in the document, so candidates are reviewed in reading order.</summary>
    public int Sequence { get; set; }

    /// <summary>The line of the document the values were read from, kept so the user can compare it with the candidate.</summary>
    public string Excerpt { get; set; } = "";

    /// <summary>JSON object of the values the extractor proposed; never changed after extraction.</summary>
    public string ProposedJson { get; set; } = "{}";

    /// <summary>JSON object of the values saved when the candidate was approved (the proposal plus the user's corrections).</summary>
    public string? ReviewedJson { get; set; }

    /// <summary>JSON array of <see cref="ExtractionFlag">flags</see> for missing, ambiguous or conflicting values.</summary>
    public string FlagsJson { get; set; } = "[]";

    /// <summary>Pending, Approved, Rejected or Duplicate (the household already holds this record).</summary>
    public string Status { get; set; } = ExtractionStatus.Pending;

    /// <summary>The domain record created on approval.</summary>
    public Guid? RecordId { get; set; }

    /// <summary>The existing record this candidate duplicates or conflicts with, when there is one.</summary>
    public Guid? MatchedRecordId { get; set; }

    /// <summary>When the candidate was staged.</summary>
    public DateTimeOffset ExtractedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When the user approved or rejected it.</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>The caller who approved or rejected it.</summary>
    public string? DecidedBy { get; set; }

    /// <summary>The reason the user gave for rejecting it, if any.</summary>
    public string? DecisionNote { get; set; }
}

/// <summary>The lifecycle states of an <see cref="ExtractionCandidate">ExtractionCandidate</see>.</summary>
public static class ExtractionStatus
{
    /// <summary>Waiting for the user to approve, correct or reject it.</summary>
    public const string Pending = "Pending";

    /// <summary>Approved and saved as a domain record.</summary>
    public const string Approved = "Approved";

    /// <summary>Rejected; no domain record was created.</summary>
    public const string Rejected = "Rejected";

    /// <summary>The household already holds this record, so nothing is proposed.</summary>
    public const string Duplicate = "Duplicate";
}

/// <summary>Something the user must look at before a candidate can be saved.</summary>
/// <param name="Code">missing, ambiguous, conflict-in-document, conflict-existing or patient-mismatch.</param>
/// <param name="Field">The field the flag is about; <see langword="null"/> when it concerns the whole candidate.</param>
/// <param name="Message">What was found and what the user can do.</param>
/// <param name="Blocking">True when the candidate cannot be approved until the field is corrected; false when approval needs the user's confirmation.</param>
public sealed record ExtractionFlag(string Code, string? Field, string Message, bool Blocking);

/// <summary>
/// A veterinary clinic the household uses, with the address of its online pet portal so an assistant asked to sync vet records knows
/// where to send the owner. Only the link is stored: never a login, and the portal is never fetched by Sailfold.
/// </summary>
public class Clinic
{
    /// <summary>The clinic's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();


    /// <summary>The clinic's name as the household writes it.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name reduced to lower-case letters and digits, so "Example Vet, Inc." and "example vet inc" are the same clinic.</summary>
    public string NameKey { get; set; } = "";

    /// <summary>The portal's https address, checked by <c>ClinicPortalAddress</c> before it is saved.</summary>
    public string PortalAddress { get; set; } = "";

    /// <summary>The kind of portal, such as Shepherd; <see langword="null"/> when not known.</summary>
    public string? PortalKind { get; set; }

    /// <summary>When the clinic was added.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When the clinic was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
