using System.Reflection;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Gateway;
using Sailfold.Lens.Bills.Tools;
using Sailfold.Lens.Coordination;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Mail;
using Sailfold.Lens.Media.Tools;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.SmartHome.Tools;
using Sailfold.Lens.Vehicles.Tools;
using Sailfold.Lens.Weather;
using Sailfold.Lens.Wellness.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>Input checks, reply shape and tool names that tools must agree on. Fixtures are synthetic.</summary>
public class ToolConsistencyTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly Type[] ToolTypes =
    [
        .. new[]
        {
            typeof(SessionToolFilter),
            typeof(BillsTool),
            typeof(CommitmentTools),
            typeof(FinanceTools),
            typeof(GoalTools),
            typeof(HealthTools),
            typeof(MailTools),
            typeof(MediaTools),
            typeof(PetsTools),
            typeof(SmartHomeTools),
            typeof(VehicleReadTools),
            typeof(WeatherTools),
            typeof(WellnessTools),
        }
            .Select(t => t.Assembly)
            .Distinct()
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsDefined(typeof(McpServerToolTypeAttribute))),
    ];

    /// <summary>Every tool's serializer writes compact camelCase, except the two that keep the names clients already read.</summary>
    [Fact]
    public void Tool_replies_share_one_shape()
    {
        // The setup report is also the console output of the host's verify command, so it stays indented.
        var fields = ToolTypes
            .Where(t => t.Name != "SetupVerification")
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => f.FieldType == typeof(JsonSerializerOptions))
            .ToList();

        Assert.NotEmpty(fields);
        Assert.All(fields, field =>
        {
            var options = (JsonSerializerOptions)field.GetValue(null)!;
            var type = field.DeclaringType!;
            Assert.False(options.WriteIndented, type.Name);
            if (type == typeof(PetsTools) || type == typeof(BillsTool))
                Assert.Same(ToolJson.DeclaredNames, options);
            else
                Assert.Same(JsonNamingPolicy.CamelCase, options.PropertyNamingPolicy);
        });
    }

    /// <summary>A renamed or removed tool must not leave a session restriction behind that names nothing.</summary>
    [Fact]
    public void Every_session_restricted_name_is_a_real_tool()
    {
        var tools = ToolTypes
            .SelectMany(t => t.GetMethods())
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(
            SessionToolFilter.MobileOnly.Concat(SessionToolFilter.MemberOnly),
            name => Assert.Contains(name, tools)
        );
    }

    /// <summary>A kind that is not one of the four lists is named in the error, with the values that work.</summary>
    [Fact]
    public async Task An_unknown_health_list_kind_is_named_with_the_accepted_ones()
    {
        var tools = new HealthTools(null!, null!, null!, null!, null!);

        var error = await Assert.ThrowsAsync<McpException>(() => tools.GetCurrentHealthList("labs"));

        Assert.Contains("\"labs\"", error.Message);
        Assert.Contains("vaccinations", error.Message);
        var description = typeof(HealthTools)
            .GetMethod(nameof(HealthTools.GetCurrentHealthList))!
            .GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()!
            .Description;
        Assert.Contains("vaccinations", description);
    }

    /// <summary>Adding and correcting a condition accept the same statuses and store one spelling of each.</summary>
    [DbFact]
    public async Task Condition_status_is_checked_when_recording_as_when_correcting()
    {
        var tools = fx.Get<PetsTools>();
        using var _ = DbFixture.As("https://test.example/|test|status-" + Guid.NewGuid().ToString("N"));
        var pet = "Pet-" + Guid.NewGuid().ToString("N")[..8];
        await tools.AddPet(pet, "Cat");

        var error = await Assert.ThrowsAsync<McpException>(
            () => tools.RecordCondition(pet, "Test condition", status: "cured")
        );
        Assert.Contains("\"cured\"", error.Message);
        Assert.Contains("Active, Chronic or Resolved", error.Message);

        var added = await tools.RecordCondition(pet, "Test condition", status: " chronic ");
        var id = JsonDocument.Parse(added).RootElement.GetProperty("Id").GetString()!;
        Assert.Equal("Chronic", await StoredStatus(tools, pet));

        await Assert.ThrowsAsync<McpException>(() => tools.UpdateCondition(id, status: "cured"));
        await tools.UpdateCondition(id, status: "resolved");
        Assert.Equal("Resolved", await StoredStatus(tools, pet));
    }

    private static async Task<string?> StoredStatus(PetsTools tools, string pet) =>
        JsonDocument
            .Parse(await tools.GetPetRecord(pet, full: true))
            .RootElement.GetProperty("conditions")[0]
            .GetProperty("Status")
            .GetString();
}
