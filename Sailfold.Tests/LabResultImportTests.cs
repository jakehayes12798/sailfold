using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Reviewed lab result import: validation, mapping, idempotency, correction and access, all synthetic.</summary>
public class LabResultImportTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private const string Row =
        """[{"test":"Synthetic Marker","value":"5.40","unit":"mg/dL","referenceRange":"1.0 - 6.0","flag":"H","collectedOn":"2020-02-03","reportedOn":"2020-02-05","panel":"Synthetic Panel","performingLab":"Synthetic Lab"}]""";

    /// <summary>Each rejected input names its cause.</summary>
    /// <param name="json">The rows.</param>
    /// <param name="expected">Part of the message.</param>
    [Theory]
    [InlineData("not json", "JSON array")]
    [InlineData("[]", "between 1 and")]
    [InlineData("[null]", "Row 1 is null")]
    [InlineData("""[{"test":"A","collectedOn":"2020-01-01","value":"1","score":"9"}]""", "may only use")]
    [InlineData("""[{"value":"1","collectedOn":"2020-01-01"}]""", "needs test and collectedOn")]
    [InlineData("""[{"test":"A","value":"1","collectedOn":"01/02/2020"}]""", "yyyy-MM-dd")]
    [InlineData("""[{"test":"A","collectedOn":"2020-01-01"}]""", "has no value")]
    [InlineData(
        """[{"test":"A","value":"1","collectedOn":"2020-01-01"},{"test":" a ","value":"2","collectedOn":"2020-01-01"}]""",
        "repeats an earlier row"
    )]
    public void Invalid_rows_are_rejected_with_the_cause(string json, string expected) =>
        Assert.Contains(
            expected,
            Assert.Throws<ToolException>(() => LabResultRows.Parse(json)).Message
        );

    /// <summary>Numbers, comparators and text map to valid FHIR R4 without inventing codes.</summary>
    /// <param name="value">The printed value.</param>
    /// <param name="expected">Part of the resulting JSON.</param>
    [Theory]
    [InlineData("5.40", "\"value\":5.40")]
    [InlineData("<0.2", "\"comparator\":\"\\u003C\"")]
    [InlineData("Negative", "\"valueString\":\"Negative mg/dL\"")]
    public void Rows_become_valid_observations(string value, string expected)
    {
        var row = LabResultRows.Parse(Row.Replace("5.40", value))[0];

        var json = LabResultRows.ToObservation(row, Guid.NewGuid(), "doc-1").ToJsonString();

        Assert.Contains(expected, json);
        Assert.DoesNotContain("loinc.org", json);
        Assert.True(FhirR4.Validate(FhirR4.Parse(json)).Success);
    }

    /// <summary>Preview writes nothing; repeats add nothing; corrections, reversions and withdrawals keep history.</summary>
    [DbFact]
    public async Task Preview_confirm_repeat_correct_and_withdraw()
    {
        var me = fixture.NewPerson("SyntheticLab");
        var provider = NewProvider();
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(me.Login);

        var preview = Json(await tools.ImportLabResults(Row, provider));
        Assert.False(preview.GetProperty("saved").GetBoolean());
        Assert.Equal("new", Outcome(preview));
        Assert.Empty(Stored(me.Id));

        Assert.True(
            Json(await tools.ImportLabResults(Row, provider, confirm: true))
                .GetProperty("saved")
                .GetBoolean()
        );
        var again = Json(await tools.ImportLabResults(Row, provider, confirm: true));
        Assert.Equal("unchanged", Outcome(again));
        var first = Assert.Single(Stored(me.Id));
        Assert.Equal("user", first.SourceType);
        Assert.NotNull(first.SourceDocumentId);

        var changed = Row.Replace("5.40", "4.50");
        Assert.Equal(
            "correction",
            Outcome(Json(await tools.ImportLabResults(changed, provider, confirm: true)))
        );
        Assert.Contains("4.50", Assert.Single(Stored(me.Id)).Resource);
        await tools.ImportLabResults(Row, provider, confirm: true);
        Assert.Contains("5.40", Assert.Single(Stored(me.Id)).Resource);

        var withdrawn = Row.Replace("\"test\"", "\"enteredInError\":true,\"test\"");
        Assert.Equal(
            "withdrawal",
            Outcome(Json(await tools.ImportLabResults(withdrawn, provider, confirm: true)))
        );
        Assert.Contains("entered-in-error", Assert.Single(Stored(me.Id)).Resource);

        var later = Row.Replace("2020-02-03", "2020-08-03");
        await tools.ImportLabResults(later, provider, confirm: true);
        Assert.Equal(2, Stored(me.Id).Count);
    }

    /// <summary>A result already recorded from another source, with different casing and precision, is not added.</summary>
    [DbFact]
    public async Task Result_from_another_source_is_not_duplicated()
    {
        var me = fixture.NewPerson("SyntheticLab");
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(me.Login);
        await tools.ImportLabResults(Row, NewProvider(), confirm: true);
        var same = Row.Replace("Synthetic Marker", "SYNTHETIC  marker")
            .Replace("5.40", "5.4")
            .Replace("mg/dL", "MG/DL");

        var result = Json(await tools.ImportLabResults(same, NewProvider(), confirm: true));

        Assert.Equal("alreadyRecorded", Outcome(result));
        Assert.Single(Stored(me.Id));
    }

    /// <summary>A withdrawn result does not block importing the correct row under another provider or specimen number.</summary>
    [DbFact]
    public async Task Withdrawn_result_does_not_block_a_reimport()
    {
        await WithdrawThenReimport(otherProvider: true);
        await WithdrawThenReimport(otherProvider: false);
    }

    private async Task WithdrawThenReimport(bool otherProvider)
    {
        var me = fixture.NewPerson("SyntheticLab");
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(me.Login);
        var provider = NewProvider();
        await tools.ImportLabResults(Row, provider, confirm: true);
        var withdrawn = Row.Replace("\"test\"", "\"enteredInError\":true,\"test\"");
        await tools.ImportLabResults(withdrawn, provider, confirm: true);
        var corrected = otherProvider
            ? Row
            : Row.Replace("\"test\"", "\"sourceRecordId\":\"specimen-2\",\"test\"");

        var result = Json(
            await tools.ImportLabResults(
                corrected,
                otherProvider ? NewProvider() : provider,
                confirm: true
            )
        );

        Assert.Equal("new", Outcome(result));
        Assert.False(result.GetProperty("rows")[0].GetProperty("differsFromAnotherSource").GetBoolean());
        Assert.True(result.GetProperty("saved").GetBoolean());
        var stored = Stored(me.Id);
        Assert.Equal(2, stored.Count);
        Assert.Single(stored, r => !r.Resource.Contains("entered-in-error"));
    }

    /// <summary>Only the person or a guardian may preview or save, and a withdrawal needs an existing result.</summary>
    [DbFact]
    public async Task Others_are_refused_and_unknown_withdrawals_are_rejected()
    {
        var owner = fixture.NewPerson("SyntheticOwner");
        var other = fixture.NewPerson("SyntheticOther");
        var provider = NewProvider();
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(other.Login);

        await Assert.ThrowsAsync<McpException>(() =>
            tools.ImportLabResults(Row, provider, owner.Name)
        );
        var error = await Assert.ThrowsAsync<McpException>(() =>
            tools.ImportLabResults(
                Row.Replace("\"test\"", "\"enteredInError\":true,\"test\""),
                provider
            )
        );
        Assert.Contains("never imported", error.Message);
        await Assert.ThrowsAsync<McpException>(() =>
            tools.ImportLabResults(Row, provider, documentId: Guid.NewGuid().ToString())
        );
        Assert.Empty(Stored(owner.Id));
    }

    private string NewProvider()
    {
        var provider = fixture.NewHealthProvider("Synthetic Testing");
        using var db = fixture.Health();
        db.Providers.Add(provider);
        db.SaveChanges();
        return provider.Id.ToString();
    }

    private List<HealthResource> Stored(Guid subject)
    {
        using var db = fixture.Health();
        return db
            .Resources.Where(r =>
                r.SubjectId == subject && r.ResourceType == "Observation" && r.IsCurrent
            )
            .ToList();
    }

    private static JsonElement Json(string value) =>
        JsonDocument.Parse(value).RootElement.Clone();

    private static string? Outcome(JsonElement result) =>
        result.GetProperty("rows")[0].GetProperty("outcome").GetString();
}
