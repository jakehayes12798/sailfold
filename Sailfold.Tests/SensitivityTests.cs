using System.Text.Json;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>ADR-0006: which record content is classed sensitive automatically. All synthetic.</summary>
public class SensitivityRulesTests
{
    private const string Icd = "http://hl7.org/fhir/sid/icd-10-cm";
    private const string Snomed = "http://snomed.info/sct";
    private const string Loinc = "http://loinc.org";

    private static bool Sensitive(string type, string json)
    {
        using var parsed = JsonDocument.Parse(json);
        return SensitivityRules.IsSensitive(type, parsed.RootElement);
    }

    private static string Coded(string system, string code) =>
        $$"""{"system":"{{system}}","code":"{{code}}"}""";

    /// <summary>Each category is recognised from its codes alone.</summary>
    /// <param name="system">Coding system.</param>
    /// <param name="code">Coded value.</param>
    /// <param name="expected">Whether it is sensitive.</param>
    [Theory]
    [InlineData(Icd, "F32.9", true)]
    [InlineData(Icd, "O09.90", true)]
    [InlineData(Icd, "Z34.90", true)]
    [InlineData(Icd, "Z30.011", true)]
    [InlineData(Icd, "Z14.1", true)]
    [InlineData(Icd, "Z15.01", true)]
    [InlineData(Icd, "B20", true)]
    [InlineData(Icd, "R45.851", true)]
    [InlineData(Icd, "I10", false)]
    [InlineData(Icd, "R78.81", false)]
    [InlineData("http://hl7.org/fhir/sid/icd-10-pcs", "F00Z1ZZ", false)]
    [InlineData(Snomed, "370143000", true)]
    [InlineData(Snomed, "77386006", true)]
    [InlineData(Snomed, "38341003", false)]
    [InlineData(Loinc, "56888-1", true)]
    [InlineData(Loinc, "2106-3", true)]
    [InlineData(Loinc, "8480-6", false)]
    public void Codes_are_classified(string system, string code, bool expected) =>
        Assert.Equal(
            expected,
            Sensitive("Condition", $$$"""{"code":{"coding":[{{{Coded(system, code)}}}]}}""")
        );

    /// <summary>Content that only a later coding, a category, a label or the wording gives away.</summary>
    /// <param name="type">FHIR resource type.</param>
    /// <param name="json">The resource.</param>
    /// <param name="expected">Whether it is sensitive.</param>
    [Theory]
    [InlineData("Condition", """{"code":{"coding":[{"system":"http://snomed.info/sct","code":"38341003"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"F41.1"}]}}""", true)]
    [InlineData("Condition", """{"category":[{"text":"Behavioral health"}],"code":{"text":"Synthetic entry"}}""", true)]
    [InlineData("Observation", """{"code":{"text":"Panel"},"component":[{"code":{"text":"HIV 1 antibody"}}]}""", true)]
    [InlineData("DocumentReference", """{"type":{"coding":[{"display":"Psychotherapy note"}]}}""", true)]
    [InlineData("Observation", """{"meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}]}}""", true)]
    [InlineData("Observation", """{"meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"N"}]}}""", false)]
    [InlineData("Observation", """{"code":{"text":"Urine drug screen"}}""", true)]
    [InlineData("AllergyIntolerance", """{"code":{"text":"Fentanyl"}}""", false)]
    [InlineData("MedicationRequest", """{"medicationReference":{"display":"sertraline 50 MG tablet"}}""", true)]
    [InlineData("Observation", """{"code":{"text":"Archive shiver marker"}}""", false)]
    public void Resources_are_classified(string type, string json, bool expected) =>
        Assert.Equal(expected, Sensitive(type, json));
}

/// <summary>Database checks: file entries, re-flagging, explicit marks and the current list.</summary>
public class SensitivityStorageTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private HealthTools Tools => fx.Get<HealthTools>();
    private HealthImporter Importer => fx.Get<HealthImporter>();

    private async Task<Provider> NewProvider(string sensitivity = Sensitivity.Standard)
    {
        await using var db = fx.Health();
        var provider = new Provider
        {
            Name = "Provider-" + Guid.NewGuid().ToString("N")[..8],
            DefaultSensitivity = sensitivity,
        };
        db.Providers.Add(provider);
        await db.SaveChangesAsync();
        return provider;
    }

    private Task<ImportResult> Import(Guid subject, Provider provider, params string[] resources)
    {
        var name = $"sensitivity-{Guid.NewGuid():N}.json";
        var entries = string.Join(',', resources.Select(r => $$$"""{"resource":{{{r}}}}"""));
        File.WriteAllText(
            Path.Combine(fx.DocumentRoot, "Pending", name),
            $$$"""{"resourceType":"Bundle","type":"collection","entry":[{{{entries}}}]}"""
        );
        return Importer.ImportAsync(subject, provider, "standard", name, null);
    }

    private static string Condition(string id, string icd) =>
        $$$"""{"resourceType":"Condition","id":"{{{id}}}","code":{"coding":[{"system":"http://snomed.info/sct","code":"38341003"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"{{{icd}}}"}]}}""";

    /// <summary>One sensitive entry, in a later coding, raises the file's own document entry.</summary>
    [DbFact]
    public async Task A_sensitive_entry_raises_the_file_document_and_reflag_raises_old_rows()
    {
        var owner = fx.NewPerson();
        var provider = await NewProvider();
        await Import(owner.Id, provider, Condition("c-1", "Z34.90"));

        await using (var db = fx.Health())
        {
            var rows = await db
                .Resources.Where(r => r.SubjectId == owner.Id && r.ResourceType != "Provenance")
                .ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
            // As stored before these rules existed.
            foreach (var row in rows)
                row.Sensitivity = Sensitivity.Standard;
            await db.SaveChangesAsync();
        }

        Assert.True(await Importer.ReflagSensitiveAsync() >= 2);

        await using var check = fx.Health();
        Assert.All(
            await check
                .Resources.Where(r => r.SubjectId == owner.Id && r.ResourceType != "Provenance")
                .ToListAsync(),
            r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity)
        );
        Assert.Equal(0, await Importer.ReflagSensitiveAsync());
    }

    /// <summary>A person can mark a self-report and lab rows the rules do not recognise, including ones already saved.</summary>
    [DbFact]
    public async Task A_person_can_mark_self_reports_and_lab_results_sensitive()
    {
        var me = fx.NewPerson();
        var provider = await NewProvider();
        const string fact =
            """{"resourceType":"Condition","clinicalStatus":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/condition-clinical","code":"active"}]},"code":{"text":"Synthetic condition"}}""";
        const string rows =
            """[{"test":"Synthetic Marker","value":"1","collectedOn":"2020-02-03"}]""";
        using (DbFixture.As(me.Login))
        {
            await Tools.AddSelfReportedHealthFact(fact);
            await Tools.AddSelfReportedHealthFact(fact, sensitive: true);
            await Tools.ImportLabResults(rows, provider.Name, confirm: true);
            await Tools.ImportLabResults(rows, provider.Name, confirm: true, sensitive: true);
        }

        await using var db = fx.Health();
        var stored = await db
            .Resources.Where(r =>
                r.SubjectId == me.Id
                && (r.ResourceType == "Condition" || r.ResourceType == "Observation")
            )
            .ToListAsync();
        Assert.Equal(2, stored.Count);
        Assert.All(stored, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
    }

    /// <summary>A standard share learns neither a sensitive provider's name nor its visit date from the current list.</summary>
    /// <param name="markedAfterImport">Whether the provider was marked sensitive only after its records arrived.</param>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Current_list_leaves_out_sensitive_providers_for_a_standard_share(
        bool markedAfterImport
    )
    {
        var owner = fx.NewPerson();
        var friend = fx.NewPerson();
        var provider = await NewProvider(
            markedAfterImport ? Sensitivity.Standard : Sensitivity.Sensitive
        );
        // Unique per case: the same file cannot be imported for two people.
        var id = "m-" + Guid.NewGuid().ToString("N")[..8];
        await Import(
            owner.Id,
            provider,
            $$$"""{"resourceType":"MedicationStatement","id":"{{{id}}}","status":"active","medicationCodeableConcept":{"text":"Synthetic medicine"}}""",
            $$$"""{"resourceType":"List","id":"l-1","status":"current","mode":"snapshot","date":"2021-07-08","code":{"coding":[{"system":"http://loinc.org","code":"10160-0"}]},"entry":[{"item":{"reference":"MedicationStatement/{{{id}}}"}}]}"""
        );
        if (markedAfterImport)
        {
            await using var db = fx.Health();
            await db
                .Providers.Where(p => p.Id == provider.Id)
                .ExecuteUpdateAsync(u =>
                    u.SetProperty(p => p.DefaultSensitivity, Sensitivity.Sensitive)
                );
        }
        var access = fx.Get<AccessService>();
        using (DbFixture.As(owner.Login))
        {
            await access.CreateGrantAsync(
                await access.GetCallerAsync(),
                owner.Id,
                friend.Id,
                includeSensitive: false,
                null,
                null
            );
            Assert.Contains(provider.Name, await Tools.GetCurrentHealthList("medications"));
        }

        using (DbFixture.As(friend.Login))
        {
            var shared = await Tools.GetCurrentHealthList("medications", owner.Name);
            Assert.DoesNotContain(provider.Name, shared);
            Assert.DoesNotContain("2021-07-08", shared);
        }
    }
}
