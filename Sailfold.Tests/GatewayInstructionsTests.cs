using System.Text.RegularExpressions;
using Sailfold.Gateway;
using Sailfold.Lens.Health;
using Sailfold.Lens.Pets;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>Checks that the gateway's server instructions only send remote callers to tools the gateway offers them. Pure, no database.</summary>
public sealed partial class GatewayInstructionsTests
{
    [GeneratedRegex(@"\b[a-z]+(?:_[a-z0-9]+)+\b")]
    private static partial Regex ToolName();

    // Every snake_case word is treated as a tool name, so a misspelled or removed tool is caught too.
    private static string[] Unavailable(string instructions, IReadOnlySet<string> exposed) =>
        instructions
            .Split([". ", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .Where(sentence => !sentence.Contains("host computer", StringComparison.Ordinal))
            .SelectMany(sentence =>
                ToolName()
                    .Matches(sentence)
                    .Select(match => match.Value)
                    .Where(name => !exposed.Contains(name))
            )
            .Distinct()
            .ToArray();

    private static HashSet<string> Exposed(bool smartHomeEnabled = false)
    {
        var services = new ServiceCollection();
        services
            .AddMcpServer()
            .WithGatewayTools(smartHomeEnabled)
            .WithTools<HostedPetAskTools>();
        using var provider = services.BuildServiceProvider();
        return provider
            .GetServices<McpServerTool>()
            .Select(tool => tool.ProtocolTool.Name)
            .Where(name => GatewayPolicy.Allows("write", name))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Every tool the gateway instructions name is offered remotely, unless the sentence says it is for the host computer.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gateway_instructions_name_only_exposed_tools(bool smartHomeEnabled)
    {
        var options = new McpServerOptions();
        GatewayInstructions.Configure(options, smartHomeEnabled);

        var unavailable = Unavailable(
            options.ServerInstructions!,
            Exposed(smartHomeEnabled)
        );

        Assert.True(
            unavailable.Length == 0,
            "The gateway instructions name tools it does not expose: "
                + string.Join(", ", unavailable)
                + ". Remove them from the remote text, or say in the same sentence that they work only on the household's host computer."
        );
    }

    /// <summary>The check reports a local-only tool, and accepts it when the sentence says it is for the host computer.</summary>
    [Fact]
    public void A_host_only_tool_is_accepted_only_when_the_sentence_says_so()
    {
        var exposed = Exposed();

        Assert.Equal(
            ["add_pet_clinic"],
            Unavailable("Save it with add_pet_clinic. Then call list_pets.", exposed)
        );
        Assert.Empty(
            Unavailable("add_pet_clinic works only on the household's host computer.", exposed)
        );
    }

    /// <summary>Local servers keep their tool guidance; the gateway serves the remote wording for Pets and Health.</summary>
    [Fact]
    public void Gateway_serves_the_remote_wording_and_local_servers_keep_theirs()
    {
        var options = new McpServerOptions();
        GatewayInstructions.Configure(options);

        Assert.Contains(
            PetsInstructions.RemoteText,
            options.ServerInstructions,
            StringComparison.Ordinal
        );
        Assert.Contains(
            HealthInstructions.RemoteText,
            options.ServerInstructions,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "call list_pet_clinics first",
            PetsInstructions.Text,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "call extract_pet_pdf_records",
            PetsInstructions.Text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("host computer", PetsInstructions.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("host computer", HealthInstructions.Text, StringComparison.Ordinal);
    }
}
