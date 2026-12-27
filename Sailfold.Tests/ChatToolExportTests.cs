using System.Text.Json;
using Sailfold.Gateway;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>
/// Exports the tool definitions and server instructions the gateway sends to remote clients, so the local chat model evaluation
/// (<c>scripts/chat-eval</c>) measures the real ones. Pure, no database: tools are described but never invoked.
/// </summary>
public class ChatToolExportTests
{
    /// <summary>When set, the export is written to this file.</summary>
    private const string OutputVariable = "GUARDIANEYE_EXPORT_TOOLS";

    /// <summary>
    /// Every registered tool exports with a description and an object schema. The export is also written to disk when
    /// <c>GUARDIANEYE_EXPORT_TOOLS</c> names a file.
    /// </summary>
    [Fact]
    public void Gateway_tools_export_with_descriptions_and_object_schemas()
    {
        var services = new ServiceCollection();
        services.AddMcpServer().WithGatewayTools();
        using var provider = services.BuildServiceProvider();
        var options = new McpServerOptions();
        GatewayInstructions.Configure(options);

        var tools = provider
            .GetServices<McpServerTool>()
            .Select(tool => tool.ProtocolTool)
            .OrderBy(tool => tool.Name, StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(tools);
        Assert.All(tools, tool =>
        {
            Assert.False(
                string.IsNullOrWhiteSpace(tool.Description),
                $"Tool '{tool.Name}' has no description, so a model cannot choose it. Add a [Description] to its method."
            );
            Assert.Equal("object", tool.InputSchema.GetProperty("type").GetString());
        });

        var path = Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrWhiteSpace(path))
            return;
        var export = new
        {
            instructions = options.ServerInstructions,
            tools = tools.Select(tool => new
            {
                name = tool.Name,
                description = tool.Description,
                parameters = tool.InputSchema,
                readOnly = tool.Annotations?.ReadOnlyHint == true,
            }),
        };
        File.WriteAllText(path, JsonSerializer.Serialize(export));
    }
}
