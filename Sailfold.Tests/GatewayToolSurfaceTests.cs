using System.Reflection;
using Sailfold.Gateway;
using Sailfold.Lens.Media.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>
/// The version tool, the server instructions and the registered tools must describe the same set of Lenses. These checks fail when a Lens
/// is advertised without tools. Pure, no database.
/// </summary>
public class GatewayToolSurfaceTests
{
    /// <summary>The Media Lens needs no settings, so its watch list is always registered and reported.</summary>
    [Fact]
    public void Media_is_always_reported_and_registered()
    {
        Assert.Contains("media", GatewayToolSurface.Lenses().Select(l => l.Lens));
        Assert.Contains(typeof(MediaTools), GatewayToolSurface.ToolTypes());
    }

    /// <summary>Every Lens the version tool reports has at least one registered tool type from its own assembly.</summary>
    [Fact]
    public void Every_reported_lens_has_registered_tools()
    {
        var registered = GatewayToolSurface.ToolTypes();
        var lenses = GatewayToolSurface.Lenses();

        Assert.Contains("pets", lenses.Select(l => l.Lens));
        Assert.Contains("health", lenses.Select(l => l.Lens));
        Assert.Contains("finance", lenses.Select(l => l.Lens));
        foreach (var (lens, marker) in lenses)
        {
            var tools = registered
                .Where(type => type.Assembly == marker.Assembly)
                .SelectMany(type => type.GetMethods())
                .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null)
                .ToList();
            Assert.True(
                tools.Count > 0,
                $"The version tool reports the '{lens}' Lens but no tool from {marker.Assembly.GetName().Name} is registered. "
                    + "Register its tool types in GatewayToolSurface.ToolTypes or stop reporting the Lens in GatewayToolSurface.Lenses."
            );
        }
    }

    /// <summary>Everything registered is a real tool type, and no type is registered twice (which would repeat its tools).</summary>
    [Fact]
    public void Registered_types_are_tool_types_and_unique()
    {
        var registered = GatewayToolSurface.ToolTypes();

        Assert.Equal(registered.Count, registered.Distinct().Count());
        Assert.All(registered, type =>
            Assert.True(
                type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null,
                $"{type.Name} is registered with the gateway but is not marked [McpServerToolType], so it exposes no tools."
            )
        );
    }

    /// <summary>The tool names a client sees are unique across the registered types, so one tool cannot shadow another.</summary>
    [Fact]
    public void Registered_tool_names_are_unique()
    {
        var names = GatewayToolSurface
            .ToolTypes()
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToList();

        Assert.NotEmpty(names);
        var duplicated = names
            .GroupBy(n => n)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.True(
            duplicated.Count == 0,
            "These tool names are registered more than once: " + string.Join(", ", duplicated)
        );
    }

    /// <summary>
    /// The server registration the gateway builds exposes every tool of every registered type. Passing the type list to the wrong
    /// <c>WithTools</c> overload compiles but registers nothing, so this checks the registered tools and not only the type list.
    /// </summary>
    [Fact]
    public void Server_registration_exposes_every_tool_by_name()
    {
        var expected = GatewayToolSurface
            .ToolTypes()
            .SelectMany(type =>
                type.GetMethods(
                    BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.Instance
                        | BindingFlags.Static
                )
            )
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToList();
        var services = new ServiceCollection();
        services.AddMcpServer().WithGatewayTools();
        using var provider = services.BuildServiceProvider();

        var registered = provider
            .GetServices<McpServerTool>()
            .Select(tool => tool.ProtocolTool.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Contains("list_pets", registered);
        Assert.Contains("list_health_people", registered);
        Assert.Contains("list_bill_history", registered);
        // The live refresh signs in to bill providers with logins only the host holds.
        Assert.DoesNotContain("get_all_bills", registered);
        Assert.Equal(expected, registered);
    }

    /// <summary>The Bills stdio server exposes stored history, from the history project, beside its own live refresh.</summary>
    [Fact]
    public void Bills_stdio_server_exposes_live_and_stored_bill_tools()
    {
        var services = new ServiceCollection();
        Sailfold.Lens.Bills.Program.WithBillsTools(services.AddMcpServer());
        using var provider = services.BuildServiceProvider();

        var registered = provider
            .GetServices<McpServerTool>()
            .Select(tool => tool.ProtocolTool.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(["get_all_bills", "list_bill_history"], registered);
    }
}
