using System.Text;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>ADR-0013: C-CDA to FHIR conversion. Fixtures are synthetic; no real record is used.</summary>
public class CcdaTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Header =
        "<?xml version=\"1.0\"?><ClinicalDocument xmlns=\"urn:hl7-org:v3\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><component><structuredBody>";
    private const string Footer = "</structuredBody></component></ClinicalDocument>";

    private static string Section(string loinc, string entries) =>
        $"<component><section><code code=\"{loinc}\"/><text><paragraph ID=\"t1\">Take one tablet daily</paragraph></text>{entries}</section></component>";

    private static string Doc(string suffix, params string[] sections) =>
        Header + string.Concat(sections) + "<!-- " + suffix + " -->" + Footer;

    private static string Problem(string display, string icd, string id) =>
        $"<entry><act><statusCode code=\"active\"/><entryRelationship><observation><id root=\"1.2.3\" extension=\"{id}\"/><effectiveTime><low value=\"20240315\"/></effectiveTime>"
        + $"<value xsi:type=\"CD\" code=\"X1\" codeSystem=\"2.16.840.1.113883.6.96\" displayName=\"{display}\"><translation code=\"{icd}\" codeSystem=\"2.16.840.1.113883.6.90\" displayName=\"{display}\"/></value></observation></entryRelationship></act></entry>";

    private static string Lab(string id, string value, string? unit = "mg/dL") =>
        $"<entry><organizer><code code=\"24323-8\" codeSystem=\"2.16.840.1.113883.6.1\" displayName=\"Metabolic panel\"/><effectiveTime value=\"202403151030-0400\"/><component><observation><id root=\"1.2.3\" extension=\"{id}\"/>"
        + $"<code code=\"2345-7\" codeSystem=\"2.16.840.1.113883.6.1\" displayName=\"Glucose\"/><effectiveTime value=\"202403151030-0400\"/><value xsi:type=\"PQ\" value=\"{value}\"{(unit is null ? "" : $" unit=\"{unit}\"")}/></observation></component></organizer></entry>";

    private static string Med(string id) =>
        $"<entry><substanceAdministration moodCode=\"EVN\"><id root=\"1.2.3\" extension=\"{id}\"/><text><reference value=\"#t1\"/></text><statusCode code=\"active\"/><effectiveTime xsi:type=\"IVL_TS\"><low value=\"20240101\"/></effectiveTime>"
        + "<consumable><manufacturedProduct><manufacturedMaterial><code code=\"197361\" codeSystem=\"2.16.840.1.113883.6.88\" displayName=\"Amlodipine 5 MG\"/></manufacturedMaterial></manufacturedProduct></consumable></substanceAdministration></entry>";

    [Fact]
    public void Problems_labs_and_medications_become_fhir_resources()
    {
        var xml = Doc(
            "a",
            Section("11450-4", Problem("Hypertension", "I10", "p1")),
            Section("30954-2", Lab("l1", "95")),
            Section("10160-0", Med("m1"))
        );
        var result = CcdaConverter.Convert(Encoding.UTF8.GetBytes(xml));
        Assert.Equal(
            new[] { "Condition", "DiagnosticReport", "MedicationStatement", "Observation" },
            result.Resources.Select(r => r.Type).Distinct().Order()
        );
        var cond = JsonDocument
            .Parse(result.Resources.Single(r => r.Type == "Condition").Json)
            .RootElement;
        Assert.Equal("2024-03-15", cond.GetProperty("onsetDateTime").GetString());
        Assert.Equal(
            "http://hl7.org/fhir/sid/icd-10-cm",
            cond.GetProperty("code").GetProperty("coding")[0].GetProperty("system").GetString()
        ); // ICD-10 first
        var obs = JsonDocument
            .Parse(result.Resources.Single(r => r.Type == "Observation").Json)
            .RootElement;
        Assert.Equal(95m, obs.GetProperty("valueQuantity").GetProperty("value").GetDecimal());
        var quantity = obs.GetProperty("valueQuantity");
        Assert.Equal("mg/dL", quantity.GetProperty("unit").GetString());
        Assert.Equal("http://unitsofmeasure.org", quantity.GetProperty("system").GetString());
        Assert.Equal("mg/dL", quantity.GetProperty("code").GetString());
        var sourceCoding = obs.GetProperty("code").GetProperty("coding")[0];
        Assert.Equal("http://loinc.org", sourceCoding.GetProperty("system").GetString());
        Assert.Equal("2345-7", sourceCoding.GetProperty("code").GetString());
        Assert.Equal("Glucose", sourceCoding.GetProperty("display").GetString());
        Assert.Equal("2024-03-15T10:30:00-04:00", obs.GetProperty("effectiveDateTime").GetString());
        var med = JsonDocument
            .Parse(result.Resources.Single(r => r.Type == "MedicationStatement").Json)
            .RootElement;
        Assert.Equal(
            "Take one tablet daily",
            med.GetProperty("dosage")[0].GetProperty("text").GetString()
        ); // narrative reference resolved
    }

    /// <summary>Verifies that a quantity without a source unit receives no invented UCUM values.</summary>
    [Fact]
    public void Ccda_quantity_without_a_unit_does_not_invent_ucum_values()
    {
        var result = CcdaConverter.Convert(
            Encoding.UTF8.GetBytes(
                Doc("no-unit", Section("30954-2", Lab("no-unit-lab", "95", unit: null)))
            )
        );

        var observation = JsonDocument
            .Parse(result.Resources.Single(r => r.Type == "Observation").Json)
            .RootElement;
        var quantity = observation.GetProperty("valueQuantity");
        Assert.False(quantity.TryGetProperty("unit", out _));
        Assert.False(quantity.TryGetProperty("system", out _));
        Assert.False(quantity.TryGetProperty("code", out _));
    }

    /// <summary>Retains unverified source text without adding a UCUM coding.</summary>
    [Theory]
    [InlineData("widgets")]
    [InlineData("mmHg")]
    [InlineData("mg OR mL")]
    [InlineData("mg//dL")]
    [InlineData("mg/")]
    [InlineData("m99999999999999999999")]
    public void Ccda_unverified_units_remain_source_text(string sourceUnit)
    {
        var result = CcdaConverter.Convert(
            Encoding.UTF8.GetBytes(
                Doc("source-unit", Section("30954-2", Lab("source-unit", "95", sourceUnit)))
            )
        );
        using var observation = JsonDocument.Parse(
            Assert.Single(result.Resources, resource => resource.Type == "Observation").Json
        );
        var quantity = observation.RootElement.GetProperty("valueQuantity");

        Assert.Equal(sourceUnit, quantity.GetProperty("unit").GetString());
        Assert.False(quantity.TryGetProperty("system", out _));
        Assert.False(quantity.TryGetProperty("code", out _));
    }

    /// <summary>Keeps the original display and exact code for valid UCUM terms.</summary>
    [Theory]
    [InlineData("mm[Hg]")]
    [InlineData("Cel")]
    [InlineData("10*3/uL")]
    [InlineData("mg/{dose}")]
    public void Ccda_verified_units_retain_original_text_and_coding(string sourceUnit)
    {
        var result = CcdaConverter.Convert(
            Encoding.UTF8.GetBytes(
                Doc("verified-unit", Section("30954-2", Lab("verified-unit", "95", sourceUnit)))
            )
        );
        using var observation = JsonDocument.Parse(
            Assert.Single(result.Resources, resource => resource.Type == "Observation").Json
        );
        var quantity = observation.RootElement.GetProperty("valueQuantity");

        Assert.Equal(sourceUnit, quantity.GetProperty("unit").GetString());
        Assert.Equal("http://unitsofmeasure.org", quantity.GetProperty("system").GetString());
        Assert.Equal(sourceUnit, quantity.GetProperty("code").GetString());
    }

    /// <summary>Checks that both the original unit and its verified coding are retrievable after import.</summary>
    [DbFact]
    public async Task Imported_observations_preserve_source_text_and_only_verified_unit_codes()
    {
        var owner = fx.NewPerson("CcdaUnits");
        var provider = fx.NewHealthProvider("CcdaUnits");
        await using (var setup = fx.Health())
        {
            setup.Providers.Add(provider);
            await setup.SaveChangesAsync();
        }

        var tag = Guid.NewGuid().ToString("N");
        var file = $"units-{tag}.xml";
        var known = Lab("known-" + tag, "95", "mg/dL");
        var unknown = Lab("unknown-" + tag, "96", "synthetic local unit")
            .Replace("202403151030-0400", "202403151130-0400", StringComparison.Ordinal);
        await File.WriteAllTextAsync(
            Path.Combine(fx.DocumentRoot, "Pending", file),
            Doc(tag, Section("30954-2", known + unknown))
        );
        await fx.Get<HealthImporter>()
            .ImportAsync(fx.HouseholdId, owner.Id, provider, "standard", file, null);

        await using var health = fx.Health();
        var observations = await health
            .Resources.Where(record =>
                record.SubjectId == owner.Id && record.ResourceType == "Observation"
            )
            .ToListAsync();
        Assert.Equal(2, observations.Count);

        using var identity = DbFixture.As(owner.Login);
        var tools = fx.Get<Sailfold.Lens.Health.Tools.HealthTools>();
        var quantities = new Dictionary<decimal, JsonElement>();
        foreach (var observed in observations)
        {
            using var response = JsonDocument.Parse(
                await tools.GetHealthRecord(observed.Id.ToString())
            );
            var resource = response.RootElement.GetProperty("resource");
            var sourceCode = resource.GetProperty("code").GetProperty("coding")[0];
            Assert.Equal("2345-7", sourceCode.GetProperty("code").GetString());
            Assert.Equal("Glucose", sourceCode.GetProperty("display").GetString());

            var quantity = resource.GetProperty("valueQuantity");
            quantities.Add(quantity.GetProperty("value").GetDecimal(), quantity.Clone());
        }

        Assert.Equal("mg/dL", quantities[95].GetProperty("unit").GetString());
        Assert.Equal("http://unitsofmeasure.org", quantities[95].GetProperty("system").GetString());
        Assert.Equal("mg/dL", quantities[95].GetProperty("code").GetString());
        Assert.Equal("synthetic local unit", quantities[96].GetProperty("unit").GetString());
        Assert.False(quantities[96].TryGetProperty("system", out _));
        Assert.False(quantities[96].TryGetProperty("code", out _));
    }

    [Fact]
    public void Ccda_mapped_condition_lab_and_medication_resources_pass_R4_validation()
    {
        var xml = Doc(
            "mapping-validation",
            Section("11450-4", Problem("Synthetic hypertension", "I10", "map-p1")),
            Section("30954-2", Lab("map-l1", "95")),
            Section("10160-0", Med("map-m1"))
        );
        var result = CcdaConverter.Convert(Encoding.UTF8.GetBytes(xml));

        Assert.Equal(4, result.Resources.Count);
        foreach (var mapped in result.Resources)
        {
            var resource = FhirR4.Parse(mapped.Json);
            FhirR4.AssignSubjectIfMissing(resource, "synthetic-person");
            var outcome = FhirR4.Validate(resource);
            Assert.True(
                outcome.Success,
                $"{mapped.Type}: {string.Join("; ", outcome.Issue.Select(i => $"{i.Severity}/{i.Code}/{string.Join(",", i.Location)}: {i.Diagnostics} {i.Details?.Text}"))}"
            );
        }
    }

    [Fact]
    public void Mental_health_content_is_flagged_sensitive_and_ids_are_stable()
    {
        var xml = Doc(
            "b",
            Section(
                "11450-4",
                Problem("Major depressive disorder", "F32.9", "p2")
                    + Problem("Hypertension", "I10", "p3")
            )
        );
        var first = CcdaConverter.Convert(Encoding.UTF8.GetBytes(xml));
        Assert.Contains(first.Resources, r => r.Sensitive && r.Json.Contains("F32.9"));
        Assert.Contains(first.Resources, r => !r.Sensitive && r.Json.Contains("I10"));
        var again = CcdaConverter.Convert(
            Encoding.UTF8.GetBytes(
                Doc(
                    "different document, same facts",
                    Section(
                        "11450-4",
                        Problem("Major depressive disorder", "F32.9", "p2")
                            + Problem("Hypertension", "I10", "p3")
                    )
                )
            )
        );
        Assert.Equal(first.Resources.Select(r => r.Json), again.Resources.Select(r => r.Json)); // identical, so they deduplicate on import
    }

    [Fact]
    public void Unrecognised_entries_and_sections_are_counted_not_invented()
    {
        var xml = Doc(
            "c",
            Section("48768-6", "<entry><act><code code=\"x\"/></act></entry>"),
            Section(
                "11450-4",
                "<entry><act><entryRelationship><observation><value xsi:type=\"CD\" nullFlavor=\"NI\"/></observation></entryRelationship></act></entry>"
            )
        );
        var result = CcdaConverter.Convert(Encoding.UTF8.GetBytes(xml));
        Assert.Empty(result.Resources);
        Assert.Equal(2, result.SkippedEntries);
    }

    private const string Drug =
        "<consumable><manufacturedProduct><manufacturedMaterial><code code=\"197361\" codeSystem=\"2.16.840.1.113883.6.88\" displayName=\"Amlodipine 5 MG\"/></manufacturedMaterial></manufacturedProduct></consumable>";

    private static string Negation(bool? negated) =>
        negated is { } n ? $" negationInd=\"{(n ? "true" : "false")}\"" : "";

    /// <summary>One entry of each kind the converter stores a negation for, plus the ones it leaves out.</summary>
    private static (string Loinc, string Entry) Entry(string kind, string id, bool? negated)
    {
        var no = Negation(negated);
        var ident = $"<id root=\"1.2.3\" extension=\"{id}\"/>";
        var when = "<effectiveTime value=\"20240315\"/>";
        var snomed = "codeSystem=\"2.16.840.1.113883.6.96\"";
        var medication =
            $"<entry><substanceAdministration moodCode=\"EVN\"{no}>{ident}<statusCode code=\"completed\"/>{when}{Drug}</substanceAdministration></entry>";
        return kind switch
        {
            "Procedure" => (
                "47519-4",
                $"<entry><procedure moodCode=\"EVN\"{no}>{ident}<code code=\"80146002\" {snomed} displayName=\"Appendectomy\"/>{when}</procedure></entry>"
            ),
            "Encounter" => (
                "46240-8",
                $"<entry><encounter moodCode=\"EVN\"{no}>{ident}<code code=\"185349003\" {snomed} displayName=\"Office visit\"/>{when}</encounter></entry>"
            ),
            "MedicationStatement" => ("10160-0", medication),
            "MedicationAdministration" => ("29549-3", medication),
            "MedicationRequest" => ("66149-6", medication),
            "AllergyIntolerance" => (
                "48765-2",
                $"<entry><act><statusCode code=\"active\"/><entryRelationship><observation{no}>{ident}{when}<participant><participantRole><playingEntity><code code=\"7980\" codeSystem=\"2.16.840.1.113883.6.88\" displayName=\"Penicillin G\"/></playingEntity></participantRole></participant>"
                    + $"<entryRelationship><observation><value xsi:type=\"CD\" code=\"247472004\" {snomed} displayName=\"Hives\"/></observation></entryRelationship></observation></entryRelationship></act></entry>"
            ),
            "Condition" => (
                "11450-4",
                $"<entry><act><statusCode code=\"active\"/><entryRelationship><observation{no}>{ident}{when}<value xsi:type=\"CD\" code=\"38341003\" {snomed} displayName=\"Hypertension\"/></observation></entryRelationship></act></entry>"
            ),
            "Immunization" => (
                "11369-6",
                $"<entry><substanceAdministration moodCode=\"EVN\"{no}>{ident}{when}{Drug}</substanceAdministration></entry>"
            ),
            "Observation" => (
                "30954-2",
                $"<entry><organizer><code code=\"24323-8\" codeSystem=\"2.16.840.1.113883.6.1\" displayName=\"Metabolic panel\"/><component><observation{no}>{ident}<code code=\"2345-7\" codeSystem=\"2.16.840.1.113883.6.1\" displayName=\"Glucose\"/>{when}<value xsi:type=\"PQ\" value=\"95\" unit=\"mg/dL\"/></observation></component></organizer></entry>"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown entry kind."),
        };
    }

    private static CcdaResult ConvertEntry(string kind, bool? negated)
    {
        var (loinc, entry) = Entry(kind, "neg-" + kind, negated);
        return CcdaConverter.Convert(Encoding.UTF8.GetBytes(Doc(kind, Section(loinc, entry))));
    }

    private static JsonElement Parsed(CcdaResult result, string type) =>
        JsonDocument.Parse(result.Resources.Single(r => r.Type == type).Json).RootElement;

    private static void AssertValidR4(CcdaResult result)
    {
        foreach (var mapped in result.Resources)
        {
            var resource = FhirR4.Parse(mapped.Json);
            FhirR4.AssignSubjectIfMissing(resource, "synthetic-person");
            var outcome = FhirR4.Validate(resource);
            Assert.True(
                outcome.Success,
                $"{mapped.Type}: {string.Join("; ", outcome.Issue.Select(i => $"{i.Severity}/{i.Code}/{string.Join(",", i.Location)}: {i.Diagnostics} {i.Details?.Text}"))}"
            );
        }
    }

    /// <summary>A negated entry carries the R4 status that says it did not happen; any other entry is unchanged.</summary>
    [Theory]
    [InlineData("Procedure", "completed", "not-done")]
    [InlineData("Encounter", "finished", "cancelled")]
    [InlineData("MedicationStatement", "completed", "not-taken")]
    [InlineData("MedicationAdministration", "completed", "not-done")]
    public void Ccda_negated_entries_are_stored_as_not_having_happened(
        string type,
        string happened,
        string didNotHappen
    )
    {
        foreach (
            var (negated, status) in new (bool?, string)[]
            {
                (null, happened),
                (false, happened),
                (true, didNotHappen),
            }
        )
        {
            var result = ConvertEntry(type, negated);
            var resource = Parsed(result, type);
            Assert.Equal(status, resource.GetProperty("status").GetString());
            Assert.Equal(negated == true, FhirFields.DidNotHappen(type, resource));
            AssertValidR4(result);
        }
    }

    [Fact]
    public void Ccda_negated_medication_order_forbids_the_medication()
    {
        Assert.False(
            Parsed(ConvertEntry("MedicationRequest", null), "MedicationRequest")
                .TryGetProperty("doNotPerform", out _)
        );
        var result = ConvertEntry("MedicationRequest", true);
        var order = Parsed(result, "MedicationRequest");
        Assert.True(order.GetProperty("doNotPerform").GetBoolean());
        Assert.True(FhirFields.DidNotHappen("MedicationRequest", order));
        AssertValidR4(result);
    }

    [Fact]
    public void Ccda_negated_allergy_is_refuted_and_keeps_no_reaction()
    {
        var real = Parsed(ConvertEntry("AllergyIntolerance", null), "AllergyIntolerance");
        Assert.False(FhirFields.IsRetracted(real));
        Assert.True(real.TryGetProperty("reaction", out _));

        var result = ConvertEntry("AllergyIntolerance", true);
        var refuted = Parsed(result, "AllergyIntolerance");
        Assert.True(FhirFields.IsRetracted(refuted));
        Assert.Equal(
            "inactive",
            refuted
                .GetProperty("clinicalStatus")
                .GetProperty("coding")[0]
                .GetProperty("code")
                .GetString()
        );
        Assert.False(refuted.TryGetProperty("reaction", out _));
        AssertValidR4(result);
    }

    [Theory]
    [InlineData("Condition")]
    [InlineData("Immunization")]
    [InlineData("Observation")]
    public void Ccda_negated_entries_with_no_R4_equivalent_stay_in_the_document(string type)
    {
        Assert.Contains(ConvertEntry(type, false).Resources, r => r.Type == type);
        var result = ConvertEntry(type, true);
        Assert.Empty(result.Resources);
        Assert.Equal(1, result.SkippedEntries);
    }

    /// <summary>One entry of a kind with the given <c>statusCode</c> and <c>moodCode</c>.</summary>
    private static CcdaResult ConvertState(string kind, string? status, string mood = "EVN")
    {
        var (loinc, entry) = Entry(
            kind == "DiagnosticReport" ? "Observation" : kind,
            "state-" + kind,
            null
        );
        var code = status is null ? "" : $"<statusCode code=\"{status}\"/>";
        var moodCode = $"moodCode=\"{mood}\"";
        if (kind == "DiagnosticReport")
            entry = entry.Replace("<organizer>", $"<organizer {moodCode}>{code}", StringComparison.Ordinal);
        else if (kind == "Observation")
            entry = entry
                .Replace("<observation>", $"<observation {moodCode}>{code}", StringComparison.Ordinal);
        else
        {
            entry = entry.Replace("moodCode=\"EVN\"", moodCode, StringComparison.Ordinal);
            var existing = new[] { "<statusCode code=\"completed\"/>", "<statusCode code=\"active\"/>" }
                .FirstOrDefault(c => entry.Contains(c, StringComparison.Ordinal));
            entry = existing is not null
                ? entry.Replace(existing, code, StringComparison.Ordinal)
                : entry.Replace("<effectiveTime", code + "<effectiveTime", StringComparison.Ordinal);
        }
        return CcdaConverter.Convert(Encoding.UTF8.GetBytes(Doc(kind, Section(loinc, entry))));
    }

    /// <summary><c>statusCode</c> decides the R4 status; only a completed or unstated one reads as done.</summary>
    [Theory]
    [InlineData("Procedure", null, "completed", false)]
    [InlineData("Procedure", "completed", "completed", false)]
    [InlineData("Procedure", "active", "in-progress", false)]
    [InlineData("Procedure", "aborted", "stopped", false)]
    [InlineData("Procedure", "cancelled", "not-done", true)]
    [InlineData("Procedure", "suspended", "on-hold", false)]
    [InlineData("Procedure", "held", "preparation", false)]
    [InlineData("Procedure", "new", "preparation", false)]
    [InlineData("Procedure", "obsolete", "unknown", false)]
    [InlineData("Procedure", "nullified", "entered-in-error", false)]
    [InlineData("Encounter", null, "finished", false)]
    [InlineData("Encounter", "completed", "finished", false)]
    [InlineData("Encounter", "active", "finished", false)]
    [InlineData("Encounter", "aborted", "unknown", false)]
    [InlineData("Encounter", "cancelled", "cancelled", true)]
    [InlineData("Encounter", "suspended", "onleave", false)]
    [InlineData("Encounter", "held", "planned", false)]
    [InlineData("Encounter", "new", "unknown", false)]
    [InlineData("Encounter", "nullified", "entered-in-error", false)]
    [InlineData("MedicationStatement", "cancelled", "not-taken", true)]
    [InlineData("MedicationStatement", "aborted", "stopped", false)]
    [InlineData("MedicationStatement", "held", "intended", false)]
    [InlineData("MedicationStatement", "nullified", "entered-in-error", false)]
    [InlineData("MedicationAdministration", "completed", "completed", false)]
    [InlineData("MedicationAdministration", "active", "in-progress", false)]
    [InlineData("MedicationAdministration", "aborted", "stopped", false)]
    [InlineData("MedicationAdministration", "cancelled", "not-done", true)]
    [InlineData("MedicationAdministration", "nullified", "entered-in-error", false)]
    [InlineData("MedicationRequest", "cancelled", "cancelled", true)]
    [InlineData("MedicationRequest", "aborted", "stopped", false)]
    [InlineData("MedicationRequest", "suspended", "on-hold", false)]
    [InlineData("MedicationRequest", "nullified", "entered-in-error", false)]
    [InlineData("Immunization", null, "completed", false)]
    [InlineData("Immunization", "completed", "completed", false)]
    [InlineData("Immunization", "cancelled", "not-done", true)]
    [InlineData("Immunization", "aborted", "not-done", true)]
    [InlineData("Immunization", "nullified", "entered-in-error", false)]
    [InlineData("Observation", "completed", "final", false)]
    [InlineData("Observation", "active", "preliminary", false)]
    [InlineData("Observation", "cancelled", "cancelled", true)]
    [InlineData("Observation", "aborted", "cancelled", true)]
    [InlineData("Observation", "nullified", "entered-in-error", false)]
    [InlineData("DiagnosticReport", "completed", "final", false)]
    [InlineData("DiagnosticReport", "active", "registered", false)]
    [InlineData("DiagnosticReport", "cancelled", "cancelled", true)]
    [InlineData("DiagnosticReport", "aborted", "cancelled", true)]
    public void Ccda_status_code_decides_the_stored_status(
        string type,
        string? sourceStatus,
        string expected,
        bool didNotHappen
    )
    {
        var result = ConvertState(type, sourceStatus);
        var resource = Parsed(result, type);
        Assert.Equal(expected, resource.GetProperty("status").GetString());
        Assert.Equal(didNotHappen, FhirFields.DidNotHappen(type, resource));
        AssertValidR4(result);
    }

    /// <summary>A mood other than event is a plan, request or appointment, which did not happen as far as this entry says.</summary>
    [Theory]
    [InlineData("Procedure", "INT", "preparation")]
    [InlineData("Procedure", "RQO", "preparation")]
    [InlineData("Procedure", "PRMS", "preparation")]
    [InlineData("Procedure", "PRP", "preparation")]
    [InlineData("Procedure", "APT", "preparation")]
    [InlineData("Procedure", "ARQ", "preparation")]
    [InlineData("Encounter", "INT", "planned")]
    [InlineData("Encounter", "APT", "planned")]
    [InlineData("Encounter", "RQO", "planned")]
    [InlineData("MedicationStatement", "PRP", "intended")]
    [InlineData("MedicationAdministration", "INT", "not-done")]
    [InlineData("Immunization", "INT", "not-done")]
    [InlineData("Observation", "INT", "registered")]
    [InlineData("Observation", "GOL", "registered")]
    [InlineData("DiagnosticReport", "INT", "registered")]
    public void Ccda_planned_entries_are_not_stored_as_done(string type, string mood, string expected)
    {
        var result = ConvertState(type, "completed", mood);
        Assert.Equal(expected, Parsed(result, type).GetProperty("status").GetString());
        AssertValidR4(result);
    }

    /// <summary>An encounter inside an act that was cancelled, aborted or nullified is not stored as finished.</summary>
    [Theory]
    [InlineData("cancelled", null, "cancelled")]
    [InlineData("cancelled", "completed", "cancelled")]
    [InlineData("aborted", "completed", "unknown")]
    [InlineData("nullified", "completed", "entered-in-error")]
    [InlineData("cancelled", "nullified", "entered-in-error")]
    [InlineData("completed", "completed", "finished")]
    [InlineData("active", "completed", "finished")]
    public void Ccda_status_of_an_act_wrapping_an_encounter_is_honored(
        string wrapperStatus,
        string? encounterStatus,
        string expected
    )
    {
        var (loinc, entry) = Entry("Encounter", "wrapped", null);
        if (encounterStatus is not null)
            entry = entry.Replace("<effectiveTime", $"<statusCode code=\"{encounterStatus}\"/><effectiveTime", StringComparison.Ordinal);
        entry = entry
            .Replace("<entry>", $"<entry><act moodCode=\"EVN\"><statusCode code=\"{wrapperStatus}\"/><entryRelationship>", StringComparison.Ordinal)
            .Replace("</entry>", "</entryRelationship></act></entry>", StringComparison.Ordinal);
        var result = CcdaConverter.Convert(Encoding.UTF8.GetBytes(Doc("wrapped", Section(loinc, entry))));
        Assert.Equal(expected, Parsed(result, "Encounter").GetProperty("status").GetString());
        AssertValidR4(result);
    }

    /// <summary>C-CDA portals list current medications with the intent mood, so their status still follows the status code.</summary>
    [Theory]
    [InlineData("active", "active")]
    [InlineData("completed", "completed")]
    public void Ccda_intent_mood_medications_in_a_medication_list_follow_their_status(
        string sourceStatus,
        string expected
    ) =>
        Assert.Equal(
            expected,
            Parsed(ConvertState("MedicationStatement", sourceStatus, "INT"), "MedicationStatement")
                .GetProperty("status")
                .GetString()
        );

    /// <summary>A result that was cancelled or is only a goal states no value as measured.</summary>
    [Theory]
    [InlineData("cancelled", "EVN")]
    [InlineData("completed", "GOL")]
    public void Ccda_unperformed_observations_carry_no_value(string status, string mood) =>
        Assert.False(
            Parsed(ConvertState("Observation", status, mood), "Observation")
                .TryGetProperty("valueQuantity", out _)
        );

    /// <summary>An entry created in error is retracted and is not named in the current list.</summary>
    [Theory]
    [InlineData("Condition")]
    [InlineData("AllergyIntolerance")]
    [InlineData("MedicationStatement")]
    public void Ccda_nullified_list_entries_are_retracted(string type)
    {
        var result = ConvertState(type, "nullified");
        Assert.True(FhirFields.IsRetracted(Parsed(result, type)));
        AssertValidR4(result);
        var dated = Encoding.UTF8.GetBytes(
            Doc(type, Section(Entry(type, "n-" + type, null).Loinc, Entry(type, "n-" + type, null).Entry
                    .Replace("code=\"active\"", "code=\"nullified\"", StringComparison.Ordinal)
                    .Replace("code=\"completed\"", "code=\"nullified\"", StringComparison.Ordinal)))
                .Replace("<component><structuredBody>", "<effectiveTime value=\"20240601\"/><component><structuredBody>", StringComparison.Ordinal)
        );
        using var list = JsonDocument.Parse(
            CcdaConverter.Convert(dated).Resources.Single(r => r.Type == "List").Json
        );
        Assert.False(list.RootElement.TryGetProperty("entry", out _));
    }

    /// <summary>A cancelled problem concern is not an active problem.</summary>
    [Fact]
    public void Ccda_cancelled_problem_is_not_active() =>
        Assert.Contains(
            "inactive",
            FhirFields.Codes(Parsed(ConvertState("Condition", "cancelled"), "Condition"), "clinicalStatus")
        );

    /// <summary>A document imported before its negations were read is corrected when it is imported again.</summary>
    [DbFact]
    public async Task Reimporting_negated_entries_supersedes_what_was_stored_as_fact()
    {
        var owner = fx.NewPerson("CcdaUnits");
        var provider = fx.NewHealthProvider("CcdaUnits");
        await using (var setup = fx.Health())
        {
            setup.Providers.Add(provider);
            await setup.SaveChangesAsync();
        }
        var tag = Guid.NewGuid().ToString("N")[..10];
        string[] kinds = ["AllergyIntolerance", "MedicationStatement", "Procedure", "Encounter"];
        // The first import stands for what the earlier mapper stored: the same entries read without their negation.
        async Task Import(bool negated)
        {
            var file = $"negation-{negated}-{tag}.xml";
            var sections = kinds
                .Select(k => Entry(k, k + tag, negated))
                .Select(e => Section(e.Loinc, e.Entry));
            var header =
                $"<id root=\"9.9\" extension=\"{tag}\"/><effectiveTime value=\"20240601\"/><component><structuredBody>";
            await File.WriteAllTextAsync(
                Path.Combine(fx.DocumentRoot, "Pending", file),
                Doc(file, [.. sections])
                    .Replace("<component><structuredBody>", header, StringComparison.Ordinal)
            );
            await fx.Get<HealthImporter>()
                .ImportAsync(fx.HouseholdId, owner.Id, provider, "standard", file, null);
        }
        await Import(negated: false);
        await Import(negated: true);

        await using var health = fx.Health();
        var current = await health
            .Resources.Where(r => r.SubjectId == owner.Id && r.IsCurrent)
            .ToListAsync();
        foreach (
            var (type, value) in new[]
            {
                ("AllergyIntolerance", "refuted"),
                ("MedicationStatement", "not-taken"),
                ("Procedure", "not-done"),
                ("Encounter", "cancelled"),
            }
        )
            Assert.Contains(value, Assert.Single(current, r => r.ResourceType == type).Resource);

        using var identity = DbFixture.As(owner.Login);
        var tools = fx.Get<Sailfold.Lens.Health.Tools.HealthTools>();
        foreach (var kind in new[] { "allergies", "medications" })
        {
            using var list = JsonDocument.Parse(await tools.GetCurrentHealthList(kind));
            Assert.All(list.RootElement.GetProperty("sources").EnumerateArray(), source =>
                Assert.Equal(0, source.GetProperty("count").GetInt32())
            );
        }
    }

    /// <summary>A document imported before its status and mood codes were read is corrected when it is imported again.</summary>
    [DbFact]
    public async Task Reimporting_cancelled_and_planned_entries_supersedes_completed_records()
    {
        var owner = fx.NewPerson("CcdaUnits");
        var provider = fx.NewHealthProvider("CcdaUnits");
        await using (var setup = fx.Health())
        {
            setup.Providers.Add(provider);
            await setup.SaveChangesAsync();
        }
        var tag = Guid.NewGuid().ToString("N")[..10];
        async Task Import(bool corrected)
        {
            var file = $"status-{corrected}-{tag}.xml";
            var procedure = Entry("Procedure", "p-" + tag, null).Entry;
            var encounter = Entry("Encounter", "e-" + tag, null).Entry;
            // The first import stands for what the earlier mapper stored: the same entries read as performed.
            if (corrected)
            {
                procedure = procedure.Replace("moodCode=\"EVN\"", "moodCode=\"INT\"", StringComparison.Ordinal);
                encounter = encounter.Replace("<effectiveTime", "<statusCode code=\"cancelled\"/><effectiveTime", StringComparison.Ordinal);
            }
            await File.WriteAllTextAsync(
                Path.Combine(fx.DocumentRoot, "Pending", file),
                Doc(file, Section("47519-4", procedure), Section("46240-8", encounter))
            );
            await fx.Get<HealthImporter>()
                .ImportAsync(fx.HouseholdId, owner.Id, provider, "standard", file, null);
        }
        await Import(corrected: false);
        await Import(corrected: true);
        await Import(corrected: true);

        await using var health = fx.Health();
        var records = await health
            .Resources.Where(r =>
                r.SubjectId == owner.Id
                && (r.ResourceType == "Procedure" || r.ResourceType == "Encounter")
            )
            .ToListAsync();
        Assert.Equal(4, records.Count); // one old and one corrected version each; the repeat adds nothing
        Assert.Contains("preparation", Assert.Single(records, r => r.IsCurrent && r.ResourceType == "Procedure").Resource);
        Assert.Contains("cancelled", Assert.Single(records, r => r.IsCurrent && r.ResourceType == "Encounter").Resource);
    }

    [Fact]
    public void Doctype_is_refused()
    {
        var evil =
            "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><ClinicalDocument xmlns=\"urn:hl7-org:v3\">&e;</ClinicalDocument>";
        Assert.False(CcdaConverter.IsClinicalDocument(Encoding.UTF8.GetBytes(evil)));
    }

    [DbFact]
    public async Task Importing_a_ccda_stores_resources_once_and_keeps_the_document()
    {
        var owner = fx.NewPerson();
        Provider prov;
        await using (var db = fx.Health())
        {
            prov = new Provider
            {
                HouseholdId = fx.HouseholdId,
                Name = "CcdaProv-" + Guid.NewGuid().ToString("N")[..8],
                DefaultSensitivity = Sensitivity.Standard,
            };
            db.Providers.Add(prov);
            await db.SaveChangesAsync();
        }
        var id = Guid.NewGuid().ToString("N")[..10];
        void Put(string name, string content) =>
            File.WriteAllText(Path.Combine(fx.DocumentRoot, "Pending", name), content);
        Put(
            "c1.xml",
            Doc(
                "one " + id,
                Section(
                    "11450-4",
                    Problem("Major depressive disorder", "F32.9", "p-" + id)
                        + Problem("Hypertension", "I10", "q-" + id)
                )
            )
        );
        var importer = fx.Get<HealthImporter>();
        var first = await importer.ImportAsync(
            fx.HouseholdId,
            owner.Id,
            prov,
            "standard",
            "c1.xml",
            null
        );
        Assert.Equal(5, first.Added); // two conditions, their Provenance records, and the DocumentReference
        // A second document repeating the same facts adds only its own DocumentReference.
        Put(
            "c2.xml",
            Doc(
                "two " + id,
                Section(
                    "11450-4",
                    Problem("Major depressive disorder", "F32.9", "p-" + id)
                        + Problem("Hypertension", "I10", "q-" + id)
                )
            )
        );
        var second = await importer.ImportAsync(
            fx.HouseholdId,
            owner.Id,
            prov,
            "standard",
            "c2.xml",
            null
        );
        Assert.Equal(1, second.Added);
        Assert.Equal(2, second.Skipped);
        await using var check = fx.Health();
        var rows = await check
            .Resources.Where(r => r.SubjectId == owner.Id && r.ResourceType == "Condition")
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(Sensitivity.Sensitive, rows.Single(r => r.Code == "F32.9").Sensitivity);
        Assert.Equal(Sensitivity.Standard, rows.Single(r => r.Code == "I10").Sensitivity);
    }
}

public class MedicationFlagTests
{
    [Theory]
    [InlineData("MedicationStatement", "escitalopram (Lexapro) 5 MG tablet", true)]
    [InlineData("MedicationRequest", "AMPHETAMINE-DEXTROAMPHETAMINE 15 MG", true)]
    [InlineData("MedicationStatement", "melatonin 10 MG tablet", false)]
    [InlineData("Condition", "escitalopram", false)]
    [InlineData("MedicationStatement", null, false)]
    public void Psychiatric_medications_are_recognised_by_name(
        string type,
        string? display,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            Sailfold.Lens.Health.Services.FhirFields.LooksSensitiveMedication(type, display)
        );
}

public class SnapshotTests
{
    [Fact]
    public void A_dated_document_produces_a_snapshot_list_of_what_it_called_current()
    {
        var xml =
            "<?xml version=\"1.0\"?><ClinicalDocument xmlns=\"urn:hl7-org:v3\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><id root=\"9.9\" extension=\"d1\"/><effectiveTime value=\"20240601120000-0400\"/><componentOf><encompassingEncounter><effectiveTime><low value=\"20240301090000-0500\"/></effectiveTime></encompassingEncounter></componentOf><component><structuredBody>"
            + "<component><section><code code=\"10160-0\"/><entry><substanceAdministration moodCode=\"EVN\"><id root=\"1.2.3\" extension=\"m1\"/><statusCode code=\"active\"/><effectiveTime xsi:type=\"IVL_TS\"><low value=\"20240101\"/></effectiveTime>"
            + "<consumable><manufacturedProduct><manufacturedMaterial><code code=\"197361\" codeSystem=\"2.16.840.1.113883.6.88\" displayName=\"Amlodipine 5 MG\"/></manufacturedMaterial></manufacturedProduct></consumable></substanceAdministration></entry></section></component>"
            + "</structuredBody></component></ClinicalDocument>";
        var result = Sailfold.Lens.Health.Services.CcdaConverter.Convert(
            System.Text.Encoding.UTF8.GetBytes(xml)
        );
        var list = System
            .Text.Json.JsonDocument.Parse(result.Resources.Single(r => r.Type == "List").Json)
            .RootElement;
        Assert.Equal("2024-03-01T09:00:00-05:00", list.GetProperty("date").GetString());
        var med = System
            .Text.Json.JsonDocument.Parse(
                result.Resources.Single(r => r.Type == "MedicationStatement").Json
            )
            .RootElement.GetProperty("id")
            .GetString();
        Assert.Equal(
            "MedicationStatement/" + med,
            list.GetProperty("entry")[0].GetProperty("item").GetProperty("reference").GetString()
        );
    }
}

public class PkceTests
{
    [Fact]
    public void Challenge_matches_the_RFC_7636_example() =>
        Assert.Equal(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            Sailfold.Lens.Health.Services.Pkce.Challenge(
                "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"
            )
        );

    [Fact]
    public void Verifiers_are_long_unique_and_url_safe()
    {
        var a = Sailfold.Lens.Health.Services.Pkce.NewVerifier();
        var b = Sailfold.Lens.Health.Services.Pkce.NewVerifier();
        Assert.NotEqual(a, b);
        Assert.InRange(a.Length, 43, 128);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
    }
}
