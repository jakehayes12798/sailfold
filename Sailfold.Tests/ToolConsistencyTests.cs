using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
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

    /// <summary>Every tool's serializer field writes compact camelCase.</summary>
    [Fact]
    public void Tool_serializer_fields_write_compact_camel_case()
    {
        // The setup report's field formats the console output of the host's verify command, so it stays indented.
        var fields = ToolTypes
            .Where(t => t != typeof(SetupVerification))
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => f.FieldType == typeof(JsonSerializerOptions))
            .ToList();

        Assert.NotEmpty(fields);
        Assert.All(fields, field =>
        {
            var options = (JsonSerializerOptions)field.GetValue(null)!;
            Assert.False(options.WriteIndented, field.DeclaringType!.Name);
            Assert.Same(JsonNamingPolicy.CamelCase, options.PropertyNamingPolicy);
        });
    }

    /// <summary>
    /// A serializer call without options writes PascalCase, which no field check sees. So every such call in a file
    /// that declares tools must name the shared options, unless it writes an audit row's <c>before</c> or <c>after</c>.
    /// </summary>
    [Fact]
    public void Tool_files_never_serialize_without_options()
    {
        var root = TestRepository.Root();
        var files = Directory
            .EnumerateDirectories(root, "Sailfold.*")
            .Where(folder => !folder.EndsWith(".Tests", StringComparison.Ordinal))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path: path, Text: File.ReadAllText(path)))
            .Where(file => file.Text.Contains("[McpServerToolType]") || file.Path.EndsWith("PetRecordReply.cs"))
            .ToList();
        Assert.NotEmpty(files);

        var bare = files
            .SelectMany(file =>
                SerializerCall
                    .Matches(file.Text)
                    .Where(call => !NamesOptions.IsMatch(call.Groups["arguments"].Value))
                    .Where(call => !AuditValue.IsMatch(file.Text[..call.Index]))
                    .Select(call =>
                        $"{Path.GetRelativePath(root, file.Path)}:{file.Text[..call.Index].Count(c => c == '\n') + 1}"
                    )
            )
            .ToList();

        Assert.True(
            bare.Count == 0,
            "These tool files serialize without options, so the reply is PascalCase. Pass ToolJson.Options: "
                + string.Join(", ", bare)
        );
    }

    // The arguments of a call, with its parentheses balanced.
    private static readonly Regex SerializerCall = new(
        @"JsonSerializer\s*\.\s*Serialize(ToNode)?\s*\((?<arguments>(?>[^()]+|\((?<depth>)|\)(?<-depth>))*(?(depth)(?!)))\)"
    );

    private static readonly Regex NamesOptions = new(@",\s*(ToolJson\.Options|Json|Options)\s*$");

    private static readonly Regex AuditValue = new(@"(Before\s*=|After\s*=|var before\s*=)\s*$");

    /// <summary>Real replies, including those built from records and JSON nodes, name every property in camelCase.</summary>
    [DbFact]
    public async Task Replies_name_every_property_in_camel_case()
    {
        var tools = fx.Get<PetsTools>();
        using var _ = DbFixture.As("https://test.example/|test|shape-" + Guid.NewGuid().ToString("N"));
        var pet = "Pet-" + Guid.NewGuid().ToString("N")[..8];
        AssertCamelCase(await tools.AddPet(pet, "Cat"));
        AssertCamelCase(await tools.RecordVisit(pet, "2026-01-02", reason: "Synthetic checkup"));

        AssertCamelCase(await tools.ListPets());
        AssertCamelCase(await tools.GetPetRecord(pet));
        AssertCamelCase(await tools.GetPetRecord(pet, full: true));
    }

    private static void AssertCamelCase(string reply)
    {
        using var document = JsonDocument.Parse(reply);
        Check(document.RootElement);

        static void Check(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
                foreach (var item in element.EnumerateArray())
                    Check(item);
            if (element.ValueKind != JsonValueKind.Object)
                return;
            foreach (var property in element.EnumerateObject())
            {
                Assert.True(char.IsLower(property.Name[0]), $"\"{property.Name}\" is not camelCase.");
                Check(property.Value);
            }
        }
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
        var id = JsonDocument.Parse(added).RootElement.GetProperty("id").GetString()!;
        Assert.Equal("Chronic", await StoredStatus(tools, pet));

        await Assert.ThrowsAsync<McpException>(() => tools.UpdateCondition(id, status: "cured"));
        await tools.UpdateCondition(id, status: "resolved");
        Assert.Equal("Resolved", await StoredStatus(tools, pet));
    }

    private static async Task<string?> StoredStatus(PetsTools tools, string pet) =>
        JsonDocument
            .Parse(await tools.GetPetRecord(pet, full: true))
            .RootElement.GetProperty("conditions")[0]
            .GetProperty("status")
            .GetString();
}
