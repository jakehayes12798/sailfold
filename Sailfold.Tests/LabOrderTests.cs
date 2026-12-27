using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Laboratory order rules: linking, status, provenance, access and follow-up, all with synthetic data.</summary>
public class LabOrderTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private const string Order =
        """{"resourceType":"ServiceRequest","status":"active","authoredOn":"2020-01-06","code":{"text":"Synthetic fasting panel"},"orderDetail":[{"text":"Synthetic test A"},{"text":"Synthetic test B"}],"requester":{"display":"Dr. Synthetic"},"performer":[{"display":"Synthetic Lab"}],"patientInstruction":"Fast for 12 hours.","identifier":[{"system":"urn:synthetic:orders","value":"ORD-1"}]}""";

    /// <summary>Open means not closed by the source or by the person who entered it.</summary>
    /// <param name="status">The FHIR request status.</param>
    /// <param name="claim">The local claim status.</param>
    /// <param name="open">Whether the order is still open.</param>
    [Theory]
    [InlineData("active", "current", true)]
    [InlineData("unknown", "current", true)]
    [InlineData("on-hold", "current", true)]
    [InlineData("completed", "current", false)]
    [InlineData("revoked", "current", false)]
    [InlineData("entered-in-error", "current", false)]
    [InlineData("active", "stopped", false)]
    public void Status_decides_whether_an_order_is_open(string status, string claim, bool open) =>
        Assert.Equal(
            open,
            LabOrders.IsOpen(
                new HealthResource
                {
                    ClaimStatus = claim,
                    Resource = $$"""{"resourceType":"ServiceRequest","status":"{{status}}"}""",
                }
            )
        );

    /// <summary>A result links by reference or by identifier with a system; a matching name or bare number does not.</summary>
    [Fact]
    public void Results_link_only_through_references_or_identifiers()
    {
        var subject = Guid.NewGuid();
        var provider = Guid.NewGuid();
        var order = new HealthResource
        {
            SubjectId = subject,
            ProviderId = provider,
            FhirId = "order-1",
            ResourceType = "ServiceRequest",
            Display = "Synthetic test A",
            Resource = Order,
        };
        HealthResource Result(string extra, Guid? from = null) =>
            new()
            {
                SubjectId = subject,
                ProviderId = from ?? provider,
                ResourceType = "Observation",
                Display = "Synthetic test A",
                Resource = $$"""{"resourceType":"Observation","status":"final"{{extra}}}""",
            };
        var byReference = Result(""","basedOn":[{"reference":"ServiceRequest/order-1"}]""");
        var byIdentifier = Result(
            ""","basedOn":[{"identifier":{"system":"urn:synthetic:orders","value":"ORD-1"}}]""",
            Guid.NewGuid()
        );
        var others = new[]
        {
            Result(""),
            Result(""","basedOn":[{"identifier":{"value":"ORD-1"}}]"""),
            Result(""","basedOn":[{"reference":"ServiceRequest/order-1"}]""", Guid.NewGuid()),
            Result(""","basedOn":[{"reference":"ServiceRequest/other-order-1"}]"""),
        };

        var linked = LabOrders.LinkedResults(order, [byReference, byIdentifier, .. others]);

        Assert.Equal([byReference, byIdentifier], linked);
    }

    /// <summary>A hand-entered order keeps its provenance, is not duplicated, is flagged, corrected and followed up.</summary>
    [DbFact]
    public async Task Manual_order_is_stored_apart_from_results_and_followed_up()
    {
        var me = fixture.NewPerson("SyntheticOrder");
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(me.Login);
        var first = Json(await tools.AddSelfReportedHealthFact(Order));
        var again = Json(await tools.AddSelfReportedHealthFact(Order));
        Assert.True(again.GetProperty("duplicate").GetBoolean());

        var order = Assert.Single(Orders(await tools.GetLabOrders()));
        Assert.Equal("self_reported", order.GetProperty("sourceKind").GetString());
        Assert.Empty(order.GetProperty("results").EnumerateArray());
        Assert.True(order.GetProperty("needsFollowUp").GetBoolean());
        var details = order.GetProperty("details");
        Assert.Equal("Fast for 12 hours.", details.GetProperty("preparation").GetString());
        Assert.Equal(2, details.GetProperty("tests").GetArrayLength());

        // Completing the local reminder leaves the order's own status untouched.
        var reminder = order.GetProperty("followUpReminderId").GetString()!;
        await tools.CompleteHealthReminder(reminder);
        order = Assert.Single(Orders(await tools.GetLabOrders()));
        Assert.False(order.GetProperty("needsFollowUp").GetBoolean());
        Assert.Equal("active", order.GetProperty("details").GetProperty("status").GetString());

        await tools.CorrectSelfReportedHealthFact(
            first.GetProperty("recordId").GetString()!,
            Order.Replace("\"active\"", "\"completed\"")
        );
        order = Assert.Single(Orders(await tools.GetLabOrders()));
        Assert.Equal("completed", order.GetProperty("details").GetProperty("status").GetString());
        Assert.Equal(2, order.GetProperty("statusHistory").GetArrayLength());
        Assert.Empty(Orders(await tools.GetLabOrders(includeClosed: false)));
    }

    /// <summary>A stated status is never invented and an order must name its test.</summary>
    [DbFact]
    public async Task Order_without_a_status_is_unknown_and_without_a_test_is_rejected()
    {
        var me = fixture.NewPerson("SyntheticOrder");
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(me.Login);
        var error = await Assert.ThrowsAsync<McpException>(() =>
            tools.AddSelfReportedHealthFact("""{"resourceType":"ServiceRequest"}""")
        );
        Assert.Contains("code.text", error.Message);

        await tools.AddSelfReportedHealthFact(
            """{"resourceType":"ServiceRequest","code":{"text":"Synthetic test C"}}"""
        );
        var order = Assert.Single(Orders(await tools.GetLabOrders()));
        Assert.Equal("unknown", order.GetProperty("details").GetProperty("status").GetString());
        Assert.Equal(
            JsonValueKind.Null,
            order.GetProperty("details").GetProperty("preparation").ValueKind
        );
        Assert.False(order.GetProperty("needsFollowUp").GetBoolean());
    }

    /// <summary>A person with no grant sees nothing.</summary>
    [DbFact]
    public async Task Another_person_cannot_list_or_add_orders()
    {
        var owner = fixture.NewPerson("SyntheticOwner");
        var other = fixture.NewPerson("SyntheticOther");
        var tools = fixture.Get<HealthTools>();
        using var _ = DbFixture.As(other.Login);

        await Assert.ThrowsAsync<McpException>(() => tools.GetLabOrders(owner.Name));
        await Assert.ThrowsAsync<McpException>(() =>
            tools.AddSelfReportedHealthFact(Order, owner.Name)
        );
    }

    /// <summary>An imported bundle creates the order once, links its result and needs no follow-up.</summary>
    [DbFact]
    public async Task Imported_order_is_idempotent_and_links_its_result()
    {
        var me = fixture.NewPerson("SyntheticImport");
        var provider = fixture.NewHealthProvider("Synthetic Clinic");
        using (var db = fixture.Health())
        {
            db.Providers.Add(provider);
            db.SaveChanges();
        }
        var bundle =
            """{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"ServiceRequest","id":"order-9","status":"active","intent":"order","authoredOn":"2020-01-06","code":{"text":"Synthetic test D"},"subject":{"reference":"Patient/x"}}},{"resource":{"resourceType":"Observation","id":"result-9","status":"final","code":{"text":"Synthetic test D"},"effectiveDateTime":"2020-01-09","basedOn":[{"reference":"ServiceRequest/order-9"}],"valueString":"synthetic"}}]}""";
        var importer = fixture.Get<HealthImporter>();
        using var _ = DbFixture.As(me.Login);
        foreach (var run in new[] { "first", "second" })
        {
            var name = $"orders-{run}-{me.Id:N}.json";
            await File.WriteAllTextAsync(
                Path.Combine(fixture.DocumentRoot, "Pending", name),
                bundle.Replace("Patient/x", "Patient/" + me.Id.ToString("N"))
            );
            await importer.ImportAsync(
                fixture.HouseholdId,
                me.Id,
                provider,
                Sensitivity.Standard,
                name,
                null,
                "portal"
            );
        }

        var order = Assert.Single(Orders(await fixture.Get<HealthTools>().GetLabOrders()));

        Assert.Equal("portal", order.GetProperty("sourceType").GetString());
        Assert.Single(order.GetProperty("results").EnumerateArray());
        Assert.False(order.GetProperty("needsFollowUp").GetBoolean());
        Assert.Equal(JsonValueKind.Null, order.GetProperty("followUpReminderId").ValueKind);
    }

    private static JsonElement Json(string value) =>
        JsonDocument.Parse(value).RootElement.Clone();

    private static List<JsonElement> Orders(string value) =>
        Json(value).GetProperty("orders").EnumerateArray().ToList();
}
