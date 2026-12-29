using System.IO.Pipelines;
using System.Reflection;
using System.Text.RegularExpressions;
using Sailfold.Gateway;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Media;
using Sailfold.Lens.Media.Tools;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.SmartHome.Tools;
using Sailfold.Lens.Wellness.Tools;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>Checks the gateway's mutation policy against tool metadata and the MCP initialize exchange.</summary>
public sealed class GatewayMutationPolicyTests
{
    /// <summary>Every remotely allowed mutation has one classification and retains its write-only boundary.</summary>
    [Fact]
    public void Every_remote_mutation_has_one_classification()
    {
        var declared = new[]
        {
            typeof(PetsTools).Assembly,
            typeof(HealthTools).Assembly,
            typeof(FinanceTools).Assembly,
            typeof(MediaTools).Assembly,
            typeof(Sailfold.Lens.Vehicles.Tools.VehicleReadTools).Assembly,
            typeof(WellnessTools).Assembly,
            typeof(Sailfold.Lens.Mail.MailTools).Assembly,
            typeof(SmartHomeTools).Assembly,
            typeof(Sailfold.Lens.Goals.GoalTools).Assembly,
            typeof(Sailfold.Lens.Coordination.CommitmentTools).Assembly,
            typeof(Sailfold.Lens.Weather.WeatherTools).Assembly,
            typeof(VersionTools).Assembly,
        }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(type => type.GetMethods())
            .Select(method =>
                (
                    Tool: method.GetCustomAttribute<McpServerToolAttribute>(),
                    ExplicitlyDestructive: method.CustomAttributes.Any(attribute =>
                        attribute.AttributeType == typeof(McpServerToolAttribute)
                        && attribute.NamedArguments.Any(argument =>
                            argument.MemberName == nameof(McpServerToolAttribute.Destructive)
                            && argument.TypedValue.Value is true
                        )
                    )
                )
            )
            .Where(entry => entry.Tool?.Name is string name && GatewayPolicy.Allows("write", name))
            .ToArray();
        var mutating = declared.Where(entry => entry.Tool!.ReadOnly != true).ToArray();
        Assert.NotEmpty(mutating);
        Assert.Equal(
            mutating
                .Select(entry => entry.Tool!.Name!)
                .Order(StringComparer.Ordinal),
            GatewayMutationPolicy.Catalog.Keys.Order(StringComparer.Ordinal)
        );
        Assert.All(mutating, entry =>
        {
            var name = entry.Tool!.Name!;
            Assert.False(GatewayPolicy.Allows("read", name));
            Assert.False(GatewayPolicy.Allows(null, name));
            Assert.NotNull(GatewayMutationPolicy.Classify(name));
            if (entry.ExplicitlyDestructive)
                Assert.Equal(
                    GatewayMutationKind.DestructiveOrRevocation,
                    GatewayMutationPolicy.Classify(name)
                );
        });
        Assert.Contains(declared, tool =>
            tool.Tool!.Name == "verify_sailfold_setup" && tool.Tool.ReadOnly == true
        );
        Assert.False(GatewayPolicy.Allows("read", "verify_sailfold_setup"));
        Assert.Null(GatewayMutationPolicy.Classify("verify_sailfold_setup"));
    }

    /// <summary>Registered tools that are deliberately never remote. See the reasons on <see cref="GatewayPolicy">GatewayPolicy</see>.</summary>
    private static readonly string[] LocalOnlyTools =
    [
        "add_health_provider",
        "add_pet_clinic",
        "approve_pet_extraction_candidate",
        "delete_health_provider",
        "delete_record",
        "extract_pet_pdf_records",
        "get_call_recording_transcript",
        "get_change_log",
        "import_call_recording",
        "import_document",
        "import_health_file",
        "import_pet_portal_records",
        "list_pet_clinics",
        "list_pet_extraction_candidates",
        "merge_health_providers",
        "reject_pet_extraction_candidate",
        "search_call_recording_transcripts",
        "share_health_data",
        "transcribe_call_recording",
        "update_condition",
        "update_measurement",
        "update_medication",
        "update_pet_clinic",
        "update_vaccination",
        "update_visit",
    ];

    /// <summary>A newly registered tool must be allowed by policy or listed as local-only, so it cannot be hidden by omission.</summary>
    [Fact]
    public void Every_registered_tool_is_remote_or_explicitly_local_only()
    {
        var registered = GatewayToolSurface
            .ToolTypes(smartHomeEnabled: true)
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .OfType<McpServerToolAttribute>()
            .ToArray();
        Assert.NotEmpty(registered);
        Assert.Equal(
            LocalOnlyTools.Order(StringComparer.Ordinal),
            registered
                .Select(tool => tool.Name!)
                .Where(name => !GatewayPolicy.Allows("write", name))
                .Order(StringComparer.Ordinal)
        );
        // A read-only tool must reach read-only accounts too; the host setup check is the one write-level exception.
        Assert.Empty(
            registered
                .Where(tool =>
                    tool.ReadOnly
                    && GatewayPolicy.Allows("write", tool.Name!)
                    && !GatewayPolicy.Allows("read", tool.Name!)
                    && tool.Name != "verify_sailfold_setup"
                )
                .Select(tool => tool.Name)
        );
    }

    /// <summary>Every confirmed-action tool needs the signed native session, so it is hidden from other callers.</summary>
    [Fact]
    public void Confirmed_action_tools_are_offered_only_to_native_sessions()
    {
        var names = typeof(ConfirmedActionTools)
            .GetMethods()
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToArray();
        var native = new DefaultHttpContext();
        native.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.NotEmpty(names);
        Assert.All(names, name =>
        {
            Assert.False(SessionToolFilter.Available(null, name), name);
            Assert.False(SessionToolFilter.Available(new DefaultHttpContext(), name), name);
            Assert.True(SessionToolFilter.Available(native, name), name);
        });
    }

    /// <summary>Unrecognized and local-only tools cannot become remote writes through classification.</summary>
    [Theory]
    [InlineData("synthetic_unknown_gateway_tool")]
    [InlineData("import_document")]
    [InlineData("share_health_data")]
    public void Unknown_and_local_tools_fail_closed(string tool)
    {
        Assert.Null(GatewayMutationPolicy.Classify(tool));
        Assert.False(GatewayPolicy.Allows("read", tool));
        Assert.False(GatewayPolicy.Allows("write", tool));
        Assert.DoesNotContain(tool, GatewayMutationPolicy.Instructions, StringComparison.Ordinal);
    }

    /// <summary>The target argument named in the instructions exists on the prepare tool's input schema.</summary>
    [Fact]
    public void Instructions_name_the_prepare_target_argument_from_its_schema()
    {
        var schema = McpServerTool
            .Create(
                typeof(ConfirmedActionTools).GetMethod(nameof(ConfirmedActionTools.Prepare))!,
                _ => null!
            )
            .ProtocolTool.InputSchema;
        var arguments = schema
            .GetProperty("properties")
            .EnumerateObject()
            .Select(property => property.Name)
            .ToArray();
        // Only sentences about the prepare tool, so "target" used as an ordinary word elsewhere does not count.
        var named = GatewayMutationPolicy
            .Instructions.Split(". ")
            .Where(sentence =>
                sentence.Contains("prepare_sailfold_action", StringComparison.Ordinal)
            )
            .SelectMany(sentence => Regex.Matches(sentence, @"\btarget\w*"))
            .Select(match => match.Value)
            .ToArray();

        Assert.NotEmpty(named);
        Assert.All(named, name => Assert.Contains(name, arguments));
    }

    /// <summary>Representative tools use the risk category callers are instructed to confirm.</summary>
    [Theory]
    [InlineData("record_vaccination", "SensitiveRecord")]
    [InlineData("add_to_watch_list", "Reversible")]
    [InlineData("remove_from_watch_list", "DestructiveOrRevocation")]
    [InlineData("start_health_connection", "ExternalConnectionOrSync")]
    [InlineData("start_plaid_link", "ExternalConnectionOrSync")]
    [InlineData("sync_finance_item", "ExternalConnectionOrSync")]
    [InlineData("create_pet_care_share", "Disclosure")]
    [InlineData("resolve_conflict", "DestructiveOrRevocation")]
    [InlineData("revoke_health_share", "DestructiveOrRevocation")]
    [InlineData("enable_smart_home_control", "Disclosure")]
    [InlineData("disable_smart_home_control", "DestructiveOrRevocation")]
    [InlineData("disconnect_bank_connection", "DestructiveOrRevocation")]
    [InlineData("disconnect_health_connection", "DestructiveOrRevocation")]
    [InlineData("run_mobile_monitor", "VersionedConsent")]
    public void Representative_writes_are_classified(string tool, string expected) =>
        Assert.Equal(expected, GatewayMutationPolicy.Classify(tool)?.ToString());

    /// <summary>Initialization publishes the policy before the client issues tools/list or a tool call.</summary>
    [Fact]
    public async Task Initialize_returns_mutation_instructions_before_discovery()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var input = new Pipe();
        var output = new Pipe();
        var options = new McpServerOptions();
        GatewayInstructions.Configure(options, smartHomeEnabled: true);
        await using var server = McpServer.Create(
            new StreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream()),
            options
        );
        var running = server.RunAsync(stop.Token);
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                cancellationToken: stop.Token
            );
            var instructions = Assert.IsType<string>(client.ServerInstructions);
            Assert.StartsWith(
                GatewayMutationPolicy.InstructionsFor(smartHomeEnabled: true),
                instructions,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "in this request for the exact operation, target and effect",
                instructions,
                StringComparison.Ordinal
            );
            Assert.Contains("if the preparation expires", instructions, StringComparison.Ordinal);
            Assert.Contains(
                "Legacy writes still enforce their existing server authorization",
                instructions,
                StringComparison.Ordinal
            );
            Assert.All(GatewayMutationPolicy.Catalog.Keys, tool =>
                Assert.Contains(tool, instructions, StringComparison.Ordinal)
            );
            Assert.Contains(MediaInstructions.Text, instructions, StringComparison.Ordinal);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await running;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }
}
