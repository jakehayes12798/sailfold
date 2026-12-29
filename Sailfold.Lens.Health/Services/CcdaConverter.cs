using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Fhir.Metrics;
using Sailfold.Core.Tools;

namespace Sailfold.Lens.Health.Services;

/// <summary>One FHIR R4 resource produced from a C-CDA entry. Sensitive is a hint from the content (ICD-10 chapter F, mental status).</summary>
public sealed record CcdaResource(string Type, string Json, bool Sensitive);

/// <summary>What converting one C-CDA document produced.</summary>
/// <param name="Resources">The converted resources.</param>
/// <param name="SkippedEntries">How many entries were not converted.</param>
/// <param name="Warnings">Problems met during conversion.</param>
/// <param name="SensitiveDocument">Whether the document as a whole is treated as sensitive.</param>
public sealed record CcdaResult(
    IReadOnlyList<CcdaResource> Resources,
    int SkippedEntries,
    IReadOnlyList<string> Warnings,
    bool SensitiveDocument
);

/// <summary>
/// Converts a C-CDA ClinicalDocument (the XML that patient portals export) into FHIR R4 resources, structurally and
/// conservatively: only entries with a recognizable code are converted, nothing is inferred, and narrative-only sections
/// (notes, instructions, care team, insurance, plan of treatment) stay in the source document. Ids are derived from the
/// entry's own identifier, so the same fact repeated in many documents produces identical resources that deduplicate.
/// An entry marked <c>negationInd="true"</c> says something did not happen or is not true. It is never stored as a fact:
/// problems, immunizations and observations are left in the source document, while procedures, encounters, medications and
/// allergies are stored with the FHIR R4 value that says so, which also corrects a record imported without it.
/// <para>
/// <c>statusCode</c> and <c>moodCode</c> decide the stored status the same way: an entry that was cancelled, aborted, only
/// planned or requested, or nullified is never stored as completed. The values follow the HL7 C-CDA on FHIR status
/// concept maps (https://github.com/HL7/ccda-on-fhir, input/maps); where those have no row, the remark on the mapping
/// member says what was chosen.
/// </para>
/// </summary>
public static class CcdaConverter
{
    private static readonly XNamespace H = "urn:hl7-org:v3";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly Lazy<SystemOfUnits> Ucum = new(UCUM.Load);

    // Firely can parse a valid prefix and ignore a malformed separator or suffix.
    // Check the complete expression before asking Firely to resolve its unit terms.
    private static readonly Regex CompleteUcumExpression = new(
        @"\A/?(?:[^\s./{}]+|\{[^{}]*\})+(?:[./](?:[^\s./{}]+|\{[^{}]*\})+)*\z",
        RegexOptions.NonBacktracking
    );

    private static readonly Dictionary<string, string> Systems = new()
    {
        ["2.16.840.1.113883.6.1"] = "http://loinc.org",
        ["2.16.840.1.113883.6.96"] = "http://snomed.info/sct",
        ["2.16.840.1.113883.6.88"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
        ["2.16.840.1.113883.6.90"] = "http://hl7.org/fhir/sid/icd-10-cm",
        ["2.16.840.1.113883.6.3"] = "http://hl7.org/fhir/sid/icd-10",
        ["2.16.840.1.113883.6.103"] = "http://hl7.org/fhir/sid/icd-9-cm",
        ["2.16.840.1.113883.6.12"] = "http://www.ama-assn.org/go/cpt",
        ["2.16.840.1.113883.6.69"] = "http://hl7.org/fhir/sid/ndc",
        ["2.16.840.1.113883.12.292"] = "http://hl7.org/fhir/sid/cvx",
    };

    private static bool IsVerifiedUcumUnit(string unit)
    {
        if (!CompleteUcumExpression.IsMatch(unit))
            return false;

        try
        {
            Ucum.Value.Metric(unit);
            return true;
        }
        catch (Exception error)
            when (error is ArgumentException or FormatException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>Whether the bytes are an XML document with a C-CDA ClinicalDocument root.</summary>
    /// <param name="xml">The file's content.</param>
    /// <returns>False for anything else, including malformed XML.</returns>
    public static bool IsClinicalDocument(byte[] xml)
    {
        try
        {
            return Load(xml).Root?.Name == H + "ClinicalDocument";
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static XDocument Load(byte[] xml)
    {
        using var ms = new MemoryStream(xml);
        using var reader = XmlReader.Create(
            ms,
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }
        );
        return XDocument.Load(reader);
    }

    /// <summary>Converts a C-CDA document into FHIR R4 resources.</summary>
    /// <param name="xml">The document's content.</param>
    /// <returns>The converted resources and what was skipped.</returns>
    public static CcdaResult Convert(byte[] xml)
    {
        var doc = Load(xml);
        var warnings = new List<string>();
        if (doc.Root?.Name != H + "ClinicalDocument")
            throw new ToolException(
                "The file is XML but not a C-CDA ClinicalDocument, so nothing was imported. Export the record as a C-CDA or FHIR file from the health system's portal and retry."
            );
        var ctx = new Ctx(doc);

        foreach (var section in doc.Descendants(H + "section"))
        {
            var code = (string?)section.Element(H + "code")?.Attribute("code");
            var entries = section.Elements(H + "entry").ToList();
            ctx.SectionRefs.Clear();
            ctx.SectionHasWithdrawn = false;
            foreach (var entry in entries)
            {
                var main = entry.Elements().FirstOrDefault();
                if (main is null)
                    continue;
                var before = ctx.Out.Count;
                switch (code)
                {
                    case "11450-4":
                        Problem(ctx, main);
                        break;
                    case "48765-2":
                        Allergy(ctx, main);
                        break;
                    case "10160-0":
                    case "10183-2":
                        Medication(ctx, main, "MedicationStatement");
                        break;
                    case "29549-3":
                        Medication(ctx, main, "MedicationAdministration");
                        break;
                    case "66149-6":
                        Medication(ctx, main, "MedicationRequest");
                        break;
                    case "30954-2":
                        Observations(ctx, main, "laboratory", false, report: true);
                        break;
                    case "8716-3":
                        Observations(ctx, main, "vital-signs", false, report: false);
                        break;
                    case "29762-2":
                        Observations(ctx, main, "social-history", false, report: false);
                        break;
                    case "47420-5":
                        Observations(ctx, main, "survey", false, report: false);
                        break;
                    case "10190-7":
                        Observations(ctx, main, "exam", true, report: false);
                        break;
                    case "11369-6":
                        Immunization(ctx, main);
                        break;
                    case "47519-4":
                        Procedure(ctx, main);
                        break;
                    case "46240-8":
                        Encounter(ctx, main);
                        break;
                    default:
                        break;
                }
                if (ctx.Out.Count == before)
                    ctx.Skipped++;
            }
            // A snapshot of what this document listed as current in the section. Documents repeat history, so "what is
            // current" is only knowable from the newest document's list, never from the individual resources.
            // A section whose stored entries are all negated or withdrawn still gets an (empty) list, so that it replaces an
            // earlier list that named them.
            if (
                code is "10160-0" or "11450-4" or "48765-2"
                && (ctx.SectionRefs.Count > 0 || ctx.SectionHasWithdrawn)
            )
                ctx.AddSnapshot(doc, code, ctx.SectionRefs.Distinct().ToList());
        }
        return new CcdaResult(ctx.Out, ctx.Skipped, warnings, IsSensitiveDocument(doc.Root));
    }

    // A note kept only as narrative has no coded entry, so the document's own type, title and confidentiality count.
    private static bool IsSensitiveDocument(XElement root) =>
        (string?)root.Element(H + "confidentialityCode")?.Attribute("code") is "R" or "V"
        || SensitivityRules.IsSensitiveCoding(
            null,
            null,
            (string?)root.Element(H + "code")?.Attribute("displayName")
        )
        || SensitivityRules.IsSensitiveCoding(null, null, root.Element(H + "title")?.Value);

    // --== Sections ==-- //

    private static void Problem(Ctx c, XElement act)
    {
        var obs = act.Elements(H + "entryRelationship").Elements(H + "observation").FirstOrDefault()
            ?? (act.Name == H + "observation" ? act : null);
        if (obs is null || IsNegated(obs))
            return;
        var (concept, sensitive) = c.Concept(obs.Element(H + "value"));
        if (concept is null)
            return;
        var status = StatusCode(act);
        var nullified = status == "nullified" || StatusCode(obs) == "nullified";
        var (low, high) = Period(obs.Element(H + "effectiveTime"));
        var clinical =
            status is "cancelled" ? "inactive"
            : high is not null || status == "completed" ? "resolved"
            : status is "suspended" or "aborted" ? "inactive"
            : "active";
        var o = new Obj
        {
            ["resourceType"] = "Condition",
            ["id"] = c.Id(obs, concept.Text + low),
        };
        // R4 forbids a clinical status on a record entered in error, and an abatement without one.
        if (nullified)
            o["verificationStatus"] = Coding(
                "http://terminology.hl7.org/CodeSystem/condition-ver-status",
                "entered-in-error"
            );
        else
            o["clinicalStatus"] = Coding(
                "http://terminology.hl7.org/CodeSystem/condition-clinical",
                clinical
            );
        o.Set("code", concept.Json);
        o.Set("onsetDateTime", low);
        if (!nullified)
            o.Set("abatementDateTime", high);
        c.Add("Condition", o, sensitive, withdrawn: nullified);
    }

    private static void Allergy(Ctx c, XElement act)
    {
        var obs = act.Elements(H + "entryRelationship")
            .Elements(H + "observation")
            .FirstOrDefault();
        if (obs is null)
            return;
        var (concept, sensitive) = c.Concept(
            obs.Descendants(H + "playingEntity").Elements(H + "code").FirstOrDefault()
                ?? obs.Element(H + "value")
        );
        if (concept is null)
            return;
        var status = StatusCode(act);
        var nullified = status == "nullified" || StatusCode(obs) == "nullified";
        var (low, _) = Period(obs.Element(H + "effectiveTime"));
        // "No known penicillin allergy" must not read as a penicillin allergy.
        var negated = IsNegated(obs) || IsNegated(act);
        var o = new Obj
        {
            ["resourceType"] = "AllergyIntolerance",
            ["id"] = c.Id(obs, concept.Text + low),
        };
        // R4 forbids a clinical status on a record entered in error.
        if (!nullified)
            o["clinicalStatus"] = Coding(
                "http://terminology.hl7.org/CodeSystem/allergyintolerance-clinical",
                negated ? "inactive"
                    : status == "completed" ? "resolved"
                    : status is "suspended" or "aborted" or "cancelled" ? "inactive"
                    : "active"
            );
        if (negated || nullified)
            o["verificationStatus"] = Coding(
                "http://terminology.hl7.org/CodeSystem/allergyintolerance-verification",
                nullified ? "entered-in-error" : "refuted"
            );
        o.Set("code", concept.Json);
        o.Set("onsetDateTime", low);
        var reactions = new List<object>();
        foreach (var r in obs.Elements(H + "entryRelationship").Elements(H + "observation"))
        {
            var (m, _) = c.Concept(r.Element(H + "value"));
            if (m is not null && r != obs && !negated && !nullified && !IsNegated(r))
                reactions.Add(new Obj { ["manifestation"] = new[] { m.Json } });
        }
        if (reactions.Count > 0)
            o["reaction"] = reactions;
        c.Add("AllergyIntolerance", o, sensitive, withdrawn: negated || nullified);
    }

    private static void Medication(Ctx c, XElement sa, string type)
    {
        if (sa.Name != H + "substanceAdministration")
            return;
        var product = sa.Element(H + "consumable")
            ?.Element(H + "manufacturedProduct")
            ?.Element(H + "manufacturedMaterial")
            ?.Element(H + "code");
        var (concept, sensitive) = c.Concept(product);
        if (concept is null)
            return;
        var status = StatusCode(sa);
        var effective = sa.Elements(H + "effectiveTime")
            .FirstOrDefault(e =>
                (string?)e.Attribute(Xsi + "type") == "IVL_TS" || e.Element(H + "low") != null
            )
            ?? sa.Element(H + "effectiveTime");
        var (low, high) = Period(effective);
        var o = new Obj { ["resourceType"] = type, ["id"] = c.Id(sa, concept.Text + low + high) };
        o["medicationCodeableConcept"] = concept.Json;
        var negated = IsNegated(sa);
        var sig = c.NarrativeText(sa.Element(H + "text"));
        var dosage = new List<object>();
        if (sig is not null)
            dosage.Add(new Obj { ["text"] = sig });
        var withdrawn = negated || status == "nullified";
        switch (type)
        {
            case "MedicationStatement":
                var statement = StatementStatus(sa, status, negated, ended: high is not null);
                withdrawn |= statement == "not-taken";
                o["status"] = statement;
                o["subject"] = new Obj { ["display"] = "patient" };
                if (low is not null || high is not null)
                {
                    var p = new Obj();
                    p.Set("start", low);
                    p.Set("end", high);
                    o["effectivePeriod"] = p;
                }
                if (dosage.Count > 0)
                    o["dosage"] = dosage;
                break;
            case "MedicationAdministration":
                o["status"] = AdministrationStatus(sa, status, negated);
                o["subject"] = new Obj { ["display"] = "patient" };
                o.Set("effectiveDateTime", low ?? high);
                if (sig is not null)
                    o["dosage"] = new Obj { ["text"] = sig };
                break;
            default: // MedicationRequest
                o["status"] = RequestStatus(status);
                o["intent"] = "order";
                if (negated)
                    o["doNotPerform"] = true;
                o["subject"] = new Obj { ["display"] = "patient" };
                o.Set("authoredOn", low);
                if (dosage.Count > 0)
                    o["dosageInstruction"] = dosage;
                break;
        }
        c.Add(type, o, sensitive, withdrawn);
    }

    /// <summary>
    /// <c>MedicationStatement.status</c>. Portals list current medications with the intent mood (INT), so EVN and INT both
    /// follow the status code. Any other mood is a proposal or request. The concept map has no row for cancelled (the order
    /// was abandoned before it started, so not taken) or for held and new (not started yet, so intended).
    /// </summary>
    private static string StatementStatus(XElement sa, string? status, bool negated, bool ended) =>
        status == "nullified" ? "entered-in-error"
        : negated || status == "cancelled" ? "not-taken"
        : (string?)sa.Attribute("moodCode") is not (null or "EVN" or "INT") ? "intended"
        : status switch
        {
            "completed" => "completed",
            "aborted" => "stopped",
            "suspended" => "on-hold",
            "held" or "new" => "intended",
            "active" => "active",
            null => ended ? "completed" : "active",
            _ => "unknown",
        };

    /// <summary>
    /// <c>MedicationAdministration.status</c>. R4 has no planned status, so an administration that was only intended,
    /// held back or cancelled is not-done.
    /// </summary>
    private static string AdministrationStatus(XElement sa, string? status, bool negated) =>
        status == "nullified" ? "entered-in-error"
        : negated || !IsEvent(sa) || status is "cancelled" or "held" or "new" ? "not-done"
        : status switch
        {
            null or "completed" => "completed",
            "active" => "in-progress",
            "aborted" => "stopped",
            "suspended" => "on-hold",
            _ => "unknown",
        };

    /// <summary><c>MedicationRequest.status</c>, the state of the order itself, so the mood does not change it.</summary>
    private static string RequestStatus(string? status) =>
        status switch
        {
            "completed" => "completed",
            "aborted" => "stopped",
            "cancelled" => "cancelled",
            "suspended" or "held" => "on-hold",
            "new" => "draft",
            "nullified" => "entered-in-error",
            "obsolete" or "unknown" => "unknown",
            _ => "active",
        };

    private static void Observations(
        Ctx c,
        XElement main,
        string category,
        bool sensitive,
        bool report
    )
    {
        if (main.Name == H + "observation")
        {
            Observation(c, main, category, sensitive);
            return;
        }
        if (main.Name != H + "organizer")
            return;
        var ids = new List<string>();
        foreach (var comp in main.Elements(H + "component").Elements(H + "observation"))
            if (Observation(c, comp, category, sensitive) is { } id)
                ids.Add(id);
        if (!report || ids.Count == 0)
            return;
        var (panel, panelSensitive) = c.Concept(main.Element(H + "code"));
        if (panel is null)
            return;
        var (low, high) = Period(main.Element(H + "effectiveTime"));
        var o = new Obj
        {
            ["resourceType"] = "DiagnosticReport",
            ["id"] = c.Id(main, panel.Text + low + string.Join(",", ids)),
            ["status"] = ReportStatus(main),
            ["category"] = new[]
            {
                new Obj
                {
                    ["coding"] = new[]
                    {
                        new Obj
                        {
                            ["system"] = "http://terminology.hl7.org/CodeSystem/v2-0074",
                            ["code"] = "LAB",
                        },
                    },
                },
            },
            ["code"] = panel.Json,
            ["result"] = ids.Select(i => new Obj { ["reference"] = "Observation/" + i }).ToList(),
        };
        o.Set("effectiveDateTime", low ?? high);
        c.Add("DiagnosticReport", o, sensitive || panelSensitive);
    }

    private static string? Observation(Ctx c, XElement obs, string category, bool sensitive)
    {
        var (concept, codeSensitive) = c.Concept(obs.Element(H + "code"));
        // R4 Observation cannot say "not found" or "not done" without asserting a result, so it stays in the document.
        if (concept is null || IsNegated(obs))
            return null;
        var (low, high) = Period(obs.Element(H + "effectiveTime"));
        var value = obs.Element(H + "value");
        var o = new Obj { ["resourceType"] = "Observation" };
        o["category"] = new[]
        {
            new Obj
            {
                ["coding"] = new[]
                {
                    new Obj
                    {
                        ["system"] = "http://terminology.hl7.org/CodeSystem/observation-category",
                        ["code"] = category,
                    },
                },
            },
        };
        o["code"] = concept.Json;
        o.Set("effectiveDateTime", low ?? high);
        var valueText = "";
        if (value is not null)
        {
            var type = (string?)value.Attribute(Xsi + "type");
            switch (type)
            {
                case "PQ"
                    when decimal.TryParse(
                        (string?)value.Attribute("value"),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var n
                    ):
                    var q = new Obj { ["value"] = n };
                    var unit = (string?)value.Attribute("unit");
                    if (!string.IsNullOrWhiteSpace(unit))
                    {
                        q["unit"] = unit;
                        if (IsVerifiedUcumUnit(unit))
                        {
                            q["system"] = "http://unitsofmeasure.org";
                            q["code"] = unit;
                        }
                    }
                    o["valueQuantity"] = q;
                    valueText = n.ToString(CultureInfo.InvariantCulture);
                    break;
                case "INT" when long.TryParse((string?)value.Attribute("value"), out var i):
                    o["valueInteger"] = i;
                    valueText = i.ToString(CultureInfo.InvariantCulture);
                    break;
                case "CD" or "CE" or "CV":
                    var (vc, vs) = c.Concept(value);
                    if (vc is not null)
                    {
                        o["valueCodeableConcept"] = vc.Json;
                        valueText = vc.Text;
                        codeSensitive |= vs;
                    }
                    break;
                default:
                    var text = c.NarrativeText(value) ?? (string?)value.Attribute("value");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        o["valueString"] = text;
                        valueText = text;
                    }
                    break;
            }
        }
        var (interp, _) = c.Concept(obs.Element(H + "interpretationCode"));
        if (interp is not null)
            o["interpretation"] = new[] { interp.Json };
        var range = c.NarrativeText(
            obs.Element(H + "referenceRange")?.Element(H + "observationRange")?.Element(H + "text")
        );
        if (range is not null)
            o["referenceRange"] = new[] { new Obj { ["text"] = range } };
        if (valueText.Length == 0 && low is null && high is null)
            return null; // a code with no value and no date carries no fact
        var id = c.Id(obs, concept.Text + low + valueText);
        o["id"] = id;
        var status = ObservationStatus(obs, hasValue: valueText.Length > 0);
        o["status"] = status;
        // A cancelled result, or a goal or plan, measured nothing. The value still identifies the entry above, so that
        // importing again corrects the record stored as final.
        if (status == "cancelled" || !IsEvent(obs))
            foreach (
                var key in o.Keys.Where(k => k.StartsWith("value", StringComparison.Ordinal))
                    .Append("interpretation")
                    .ToList()
            )
                o.Remove(key);
        c.Add("Observation", o, sensitive || codeSensitive);
        return id;
    }

    /// <summary>
    /// <c>Observation.status</c>. The concept map gives registered for active, held and suspended; a result that already has
    /// a value is preliminary instead, because registered means that there is no result yet.
    /// </summary>
    private static string ObservationStatus(XElement obs, bool hasValue) =>
        StatusCode(obs) switch
        {
            "nullified" => "entered-in-error",
            "cancelled" or "aborted" => "cancelled",
            _ when !IsEvent(obs) => "registered",
            null or "completed" => "final",
            "active" or "held" or "suspended" or "new" => hasValue ? "preliminary" : "registered",
            _ => "unknown",
        };

    /// <summary><c>DiagnosticReport.status</c> from the result organizer.</summary>
    private static string ReportStatus(XElement organizer) =>
        StatusCode(organizer) switch
        {
            "nullified" => "entered-in-error",
            "cancelled" or "aborted" => "cancelled",
            _ when !IsEvent(organizer) => "registered",
            null or "completed" => "final",
            "active" or "held" or "suspended" or "new" => "registered",
            _ => "unknown",
        };

    private static void Immunization(Ctx c, XElement sa)
    {
        if (sa.Name != H + "substanceAdministration" || IsNegated(sa))
            return;
        var (concept, sensitive) = c.Concept(
            sa.Element(H + "consumable")
                ?.Element(H + "manufacturedProduct")
                ?.Element(H + "manufacturedMaterial")
                ?.Element(H + "code")
        );
        var (low, _) = Period(sa.Element(H + "effectiveTime"));
        if (concept is null || low is null)
            return;
        c.Add(
            "Immunization",
            new Obj
            {
                ["resourceType"] = "Immunization",
                ["id"] = c.Id(sa, concept.Text + low),
                ["status"] = ImmunizationStatus(sa),
                ["vaccineCode"] = concept.Json,
                ["occurrenceDateTime"] = low,
                ["patient"] = new Obj { ["display"] = "patient" },
            },
            sensitive
        );
    }

    /// <summary>
    /// <c>Immunization.status</c>. A planned immunization (any mood but EVN) was not given. The concept map has no row for
    /// active, which stays completed.
    /// </summary>
    private static string ImmunizationStatus(XElement sa) =>
        StatusCode(sa) switch
        {
            "nullified" => "entered-in-error",
            "cancelled" or "aborted" or "held" or "new" or "suspended" or "obsolete" => "not-done",
            _ => IsEvent(sa) ? "completed" : "not-done",
        };

    private static void Procedure(Ctx c, XElement p)
    {
        var (concept, sensitive) = c.Concept(p.Element(H + "code"));
        if (concept is null)
            return;
        var (low, high) = Period(p.Element(H + "effectiveTime"));
        var negated = IsNegated(p);
        var o = new Obj
        {
            ["resourceType"] = "Procedure",
            ["id"] = c.Id(p, concept.Text + low),
            ["status"] = ProcedureStatus(p, negated),
            ["code"] = concept.Json,
        };
        o["subject"] = new Obj { ["display"] = "patient" };
        if (high is null)
            o.Set("performedDateTime", low);
        else
        {
            var per = new Obj();
            per.Set("start", low);
            per.Set("end", high);
            o["performedPeriod"] = per;
        }
        c.Add("Procedure", o, sensitive);
    }

    /// <summary>
    /// <c>Procedure.status</c>. R4 has no planned status, so a planned or requested procedure (any mood but EVN), or one
    /// held or new, is preparation: it has not started. The concept map has no row for suspended (on-hold).
    /// </summary>
    private static string ProcedureStatus(XElement p, bool negated)
    {
        var status = StatusCode(p);
        return status == "nullified" ? "entered-in-error"
            : negated || status == "cancelled" ? "not-done"
            : !IsEvent(p) ? "preparation"
            : status switch
            {
                null or "completed" => "completed",
                "active" => "in-progress",
                "aborted" => "stopped",
                "suspended" => "on-hold",
                "held" or "new" => "preparation",
                _ => "unknown",
            };
    }

    private static void Encounter(Ctx c, XElement e)
    {
        var enc = e.Name == H + "encounter" ? e : e.Descendants(H + "encounter").FirstOrDefault();
        if (enc is null)
            return;
        var (concept, sensitive) = c.Concept(enc.Element(H + "code"));
        var (low, high) = Period(enc.Element(H + "effectiveTime"));
        if (concept is null && low is null)
            return;
        // CDA R2 defines no negationInd on encounter itself, but an exporter may still send it, or negate the wrapping act.
        var negated = IsNegated(enc) || IsNegated(e);
        var o = new Obj
        {
            ["resourceType"] = "Encounter",
            ["id"] = c.Id(enc, (concept?.Text ?? "") + low),
            ["status"] = EncounterStatus(enc, e, negated),
        };
        o["class"] = new Obj
        {
            ["system"] = "http://terminology.hl7.org/CodeSystem/v3-ActCode",
            ["code"] = "AMB",
        };
        if (concept is not null)
            o["type"] = new[] { concept.Json };
        if (low is not null || high is not null)
        {
            var per = new Obj();
            per.Set("start", low);
            per.Set("end", high);
            o["period"] = per;
        }
        c.Add("Encounter", o, sensitive);
    }

    /// <summary>
    /// <c>Encounter.status</c>. An appointment, order or plan (any mood but EVN) is planned. As the C-CDA on FHIR guide
    /// says, an active encounter is in progress only while its time has a start and no end. An act wrapping the encounter
    /// that was nullified, cancelled or aborted says the same of the encounter inside it.
    /// </summary>
    private static string EncounterStatus(XElement enc, XElement wrapper, bool negated)
    {
        string?[] both = [StatusCode(enc), StatusCode(wrapper)];
        var status =
            new[] { "nullified", "cancelled", "aborted" }.FirstOrDefault(both.Contains) ?? both[0];
        var time = enc.Element(H + "effectiveTime");
        return status == "nullified" ? "entered-in-error"
            : negated || status == "cancelled" ? "cancelled"
            : !IsEvent(enc) || !IsEvent(wrapper) ? "planned"
            : status switch
            {
                null or "completed" => "finished",
                "active" => time?.Element(H + "low") is not null
                    && time.Element(H + "high") is null
                    ? "in-progress"
                    : "finished",
                "suspended" => "onleave",
                "held" => "planned",
                _ => "unknown",
            };
    }

    // --== Helpers ==-- //

    private static bool IsNegated(XElement e) => (string?)e.Attribute("negationInd") == "true";

    /// <summary>Whether the entry's mood says it happened. <c>moodCode</c> is required, and a missing one is read as EVN.</summary>
    private static bool IsEvent(XElement e) => (string?)e.Attribute("moodCode") is null or "EVN";

    /// <summary>The entry's <c>statusCode</c>: null when there is none, "unknown" when it states that it has no code.</summary>
    private static string? StatusCode(XElement e) =>
        e.Element(H + "statusCode") is { } status
            ? (string?)status.Attribute("code") ?? "unknown"
            : null;

    private static Obj Coding(string system, string code) =>
        new()
        {
            ["coding"] = new[]
            {
                new Obj { ["system"] = system, ["code"] = code },
            },
        };

    /// <summary>HL7 TS (yyyyMMdd[HHmm[ss]][+zzzz]) to a FHIR date or dateTime.</summary>
    internal static string? Time(string? ts)
    {
        if (string.IsNullOrWhiteSpace(ts))
            return null;
        var m = System.Text.RegularExpressions.Regex.Match(
            ts.Trim(),
            @"^(\d{4})(\d{2})?(\d{2})?(\d{2})?(\d{2})?(\d{2})?(?:\.\d+)?([+-]\d{4})?$"
        );
        if (!m.Success)
            return null;
        var y = m.Groups[1].Value;
        if (!m.Groups[2].Success)
            return y;
        if (!m.Groups[3].Success)
            return $"{y}-{m.Groups[2].Value}";
        var date = $"{y}-{m.Groups[2].Value}-{m.Groups[3].Value}";
        if (!m.Groups[4].Success || !m.Groups[5].Success)
            return date;
        var sec = m.Groups[6].Success ? m.Groups[6].Value : "00";
        var tz = m.Groups[7].Success ? m.Groups[7].Value.Insert(3, ":") : "Z";
        return $"{date}T{m.Groups[4].Value}:{m.Groups[5].Value}:{sec}{tz}";
    }

    private static (string? Low, string? High) Period(XElement? et)
    {
        if (et is null)
            return (null, null);
        var single = Time((string?)et.Attribute("value"));
        if (single is not null)
            return (single, null);
        return (
            Time((string?)et.Element(H + "low")?.Attribute("value")),
            Time((string?)et.Element(H + "high")?.Attribute("value"))
        );
    }

    private sealed record Coded(Obj Json, string Text);

    private sealed class Obj : Dictionary<string, object?>
    {
        /// <summary>Sets a property when the value is not null.</summary>
        public void Set(string key, object? value)
        {
            if (value is not null)
                this[key] = value;
        }
    }

    private sealed class Ctx
    {
        private readonly Dictionary<string, XElement> _byId = new();
        /// <summary>The resources produced so far.</summary>
        public readonly List<CcdaResource> Out = [];
        /// <summary>How many entries were skipped.</summary>
        public int Skipped;

        /// <summary>Indexes the document's elements by id.</summary>
        public Ctx(XDocument doc)
        {
            foreach (var e in doc.Descendants())
                if ((string?)e.Attribute("ID") is { Length: > 0 } id)
                    _byId.TryAdd(id, e);
        }

        /// <summary>References to stored entries of the current section that can be listed as current.</summary>
        public readonly List<string> SectionRefs = [];

        /// <summary>Whether the section stored an entry that must not be listed as current.</summary>
        public bool SectionHasWithdrawn;

        /// <summary>Adds a converted resource.</summary>
        public void Add(string type, Obj o, bool sensitive, bool withdrawn = false)
        {
            Out.Add(new CcdaResource(type, JsonSerializer.Serialize(o), sensitive));
            if (withdrawn)
                SectionHasWithdrawn = true;
            else if (
                o.TryGetValue("id", out var id)
                && id is string s
                && type is "Condition" or "AllergyIntolerance" or "MedicationStatement"
            )
                SectionRefs.Add($"{type}/{s}");
        }

        /// <summary>Adds a dated snapshot list of a section's entries.</summary>
        public void AddSnapshot(XDocument doc, string section, List<string> refs)
        {
            var root = doc.Root!;
            var docId = root.Element(H + "id");
            // Portals stamp every export with the moment it was generated, so a per-visit document is dated by its visit
            // (a list from that visit), while a whole-record summary has no visit and keeps the export time (a list as of now).
            var visit = root.Element(H + "componentOf")
                ?.Element(H + "encompassingEncounter")
                ?.Element(H + "effectiveTime");
            var date = Time(
                (string?)visit?.Attribute("value")
                    ?? (string?)visit?.Element(H + "low")?.Attribute("value")
                    ?? (string?)root.Element(H + "effectiveTime")?.Attribute("value")
            );
            if (date is null)
                return; // without a date it cannot be ranked against other snapshots
            var title = section switch
            {
                "10160-0" => "Medications",
                "11450-4" => "Problems",
                _ => "Allergies",
            };
            var basis =
                $"snapshot|{(string?)docId?.Attribute("root")}|{(string?)docId?.Attribute("extension")}|{section}";
            var o = new Obj
            {
                ["resourceType"] = "List",
                ["id"] =
                    "c-"
                    + System
                        .Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(basis)))
                        .ToLowerInvariant()[..24],
                ["status"] = "current",
                ["mode"] = "snapshot",
                ["title"] = title + " listed in a document",
                ["code"] = new Obj
                {
                    ["coding"] = new[]
                    {
                        new Obj { ["system"] = "http://loinc.org", ["code"] = section },
                    },
                },
                ["date"] = date,
            };
            // FHIR JSON forbids an empty array, so a list that names nothing has no entry element.
            if (refs.Count > 0)
                o["entry"] = refs.Select(r => new Obj { ["item"] = new Obj { ["reference"] = r } })
                    .ToList();
            Out.Add(new CcdaResource("List", JsonSerializer.Serialize(o), false));
        }

        /// <summary>Stable id from the entry's own identifier; falls back to a hash of the given content.</summary>
        public string Id(XElement entry, string fallback)
        {
            var id = entry.Elements(H + "id").FirstOrDefault(i => i.Attribute("root") != null);
            var basis = id is not null
                ? $"{(string?)id.Attribute("root")}|{(string?)id.Attribute("extension")}"
                : "content|" + entry.Name.LocalName + "|" + fallback;
            return "c-"
                + System
                    .Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(basis)))
                    .ToLowerInvariant()[..24];
        }

        /// <summary>Text of a narrative reference (#id) or inline text/value, whitespace-normalized.</summary>
        public string? NarrativeText(XElement? e)
        {
            if (e is null)
                return null;
            var reference = (string?)e.Element(H + "reference")?.Attribute("value");
            string? text = null;
            if (
                reference is { Length: > 1 }
                && reference[0] == '#'
                && _byId.TryGetValue(reference[1..], out var target)
            )
                text = target.Value;
            else if (!e.HasElements)
                text = e.Value;
            if (text is null)
                return null;
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
            return text.Length == 0 ? null
                : text.Length > 500 ? text[..500]
                : text;
        }

        /// <summary>A CodeableConcept from a CD/CE element and its translations. ICD-10 codings come first so sensitivity is recognised.</summary>
        public (Coded? Concept, bool Sensitive) Concept(XElement? e)
        {
            if (
                e is null
                || (string?)e.Attribute("nullFlavor") is not null
                    && e.Attribute("code") is null
                    && !e.Elements(H + "translation").Any()
            )
                return (null, false);
            var codings = new List<Obj>();
            string? first = null;
            foreach (var el in new[] { e }.Concat(e.Elements(H + "translation")))
            {
                var code = (string?)el.Attribute("code");
                if (string.IsNullOrWhiteSpace(code))
                    continue;
                var oid = (string?)el.Attribute("codeSystem");
                var co = new Obj { ["code"] = code };
                co.Set(
                    "system",
                    oid is not null && Systems.TryGetValue(oid, out var s) ? s
                        : oid is null ? null
                        : "urn:oid:" + oid
                );
                var display = (string?)el.Attribute("displayName");
                co.Set("display", display);
                first ??= display;
                codings.Add(co);
            }
            var text = (string?)e.Attribute("displayName")
                ?? NarrativeText(e.Element(H + "originalText"))
                ?? first;
            if (codings.Count == 0 && text is null)
                return (null, false);
            codings = codings
                .OrderBy(c =>
                    c.TryGetValue("system", out var s)
                    && s as string == "http://hl7.org/fhir/sid/icd-10-cm"
                        ? 0
                        : 1
                )
                .ToList();
            var sensitive = codings.Any(c =>
                SensitivityRules.IsSensitiveCoding(
                    c.GetValueOrDefault("system") as string,
                    c.GetValueOrDefault("code") as string,
                    c.GetValueOrDefault("display") as string
                )
            ) || SensitivityRules.IsSensitiveCoding(null, null, text);
            var json = new Obj();
            if (codings.Count > 0)
                json["coding"] = codings;
            json.Set("text", text);
            return (
                new Coded(
                    json,
                    text ?? (codings.FirstOrDefault()?.GetValueOrDefault("code") as string) ?? ""
                ),
                sensitive
            );
        }
    }
}
