using Firely.Fhir.Validation;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Hl7.Fhir.Specification.Source;
using Hl7.Fhir.Specification.Terminology;

namespace Sailfold.Lens.Health.Services;

/// <summary>FHIR R4 parsing at the import boundary. Source JSON is stored separately, unchanged.</summary>
public static class FhirR4
{
    private static readonly Lazy<Validator> Validator = new(CreateValidator);

    // Keep structurally valid but incomplete provider records; the explicit R4 validator
    // reports missing cardinalities without discarding the source resource.
    /// <summary>Parses FHIR R4 JSON, keeping records that are structurally valid but incomplete.</summary>
    /// <param name="json">The resource's JSON.</param>
    /// <returns>The parsed resource.</returns>
    public static Resource Parse(string json) =>
        FhirJsonDeserializer.SYNTAXONLY.DeserializeResource(json);

    /// <summary>Points a resource at the patient when its type has a subject and none is set.</summary>
    /// <param name="resource">The resource to change.</param>
    /// <param name="patientId">The patient's id.</param>
    public static void AssignSubjectIfMissing(Resource resource, string patientId)
    {
        var subject = new ResourceReference("Patient/" + patientId);
        switch (resource)
        {
            case Condition condition when condition.Subject is null:
                condition.Subject = subject;
                break;
            case DiagnosticReport report when report.Subject is null:
                report.Subject = subject;
                break;
            case Observation observation when observation.Subject is null:
                observation.Subject = subject;
                break;
            case MedicationStatement medication when medication.Subject is null:
                medication.Subject = subject;
                break;
            case AllergyIntolerance allergy when allergy.Patient is null:
                allergy.Patient = subject;
                break;
            case MedicationRequest medication when medication.Subject is null:
                medication.Subject = subject;
                break;
            case MedicationAdministration administration when administration.Subject is null:
                administration.Subject = subject;
                break;
            case Encounter encounter when encounter.Subject is null:
                encounter.Subject = subject;
                break;
            case Procedure procedure when procedure.Subject is null:
                procedure.Subject = subject;
                break;
            case Immunization immunization when immunization.Patient is null:
                immunization.Patient = subject;
                break;
        }
    }

    // Firely builds and caches schemas lazily, including profiles shared by different resources.
    private static readonly Lock ValidationLock = new();

    /// <summary>Validates a resource without overlapping access to the shared R4 schema cache.</summary>
    public static OperationOutcome Validate(Resource resource)
    {
        lock (ValidationLock)
            return Validator.Value.Validate(resource);
    }

    private static Validator CreateValidator()
    {
        var resolver = new CachedResolver(ZipSource.CreateValidationSource());
        var terminology = new LocalTerminologyService(resolver);
        return new Validator(resolver, terminology);
    }

    /// <summary>Builds the JSON of a FHIR Provenance resource linking a resource to its source document.</summary>
    /// <param name="resourceType">The target resource's type.</param>
    /// <param name="resourceId">The target resource's id.</param>
    /// <param name="sourceDocumentId">The source document's id.</param>
    /// <param name="sourceHash">The hash of the source document.</param>
    /// <param name="recordedAt">When the record was stored.</param>
    /// <returns>The Provenance resource as JSON.</returns>
    public static string ProvenanceFor(
        string resourceType,
        string resourceId,
        string sourceDocumentId,
        string sourceHash,
        DateTimeOffset recordedAt
    )
    {
        var provenance = new Provenance
        {
            Id = "source-" + sourceHash[..32],
            Target = [new ResourceReference(resourceType + "/" + resourceId)],
            Recorded = recordedAt,
            Agent =
            [
                new Provenance.AgentComponent
                {
                    Who = new ResourceReference
                    {
                        Identifier = new Identifier("urn:sailfold", "health-importer"),
                        Display = "Sailfold health importer",
                    },
                },
            ],
            Entity =
            [
                new Provenance.EntityComponent
                {
                    Role = Provenance.ProvenanceEntityRole.Source,
                    What = new ResourceReference("DocumentReference/" + sourceDocumentId),
                },
            ],
        };
        return FhirJsonSerializer.Default.SerializeToString(provenance);
    }
}
