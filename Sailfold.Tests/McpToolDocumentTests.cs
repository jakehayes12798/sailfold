using System.Reflection;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>
/// <c>docs/mcp-tools.md</c> is the record of what an MCP client can do, so it must list exactly the tools the code declares, remote and
/// host only. Pure, no database.
/// </summary>
public partial class McpToolDocumentTests
{
    /// <summary>Every declared tool has a row, and every row names a declared tool.</summary>
    [Fact]
    public void Tool_document_lists_exactly_the_declared_tools()
    {
        var declared = Directory
            .GetFiles(AppContext.BaseDirectory, "Sailfold*.dll")
            .Select(Assembly.LoadFrom)
            .Where(assembly => assembly != typeof(McpToolDocumentTests).Assembly)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(type =>
                type.GetMethods(
                    BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.Instance
                        | BindingFlags.Static
                        | BindingFlags.DeclaredOnly
                )
            )
            .Select(method => (Method: method, Tool: method.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(item => item.Tool is not null)
            .Select(item =>
                item.Tool!.Name
                ?? throw new InvalidOperationException(
                    $"{item.Method.DeclaringType!.Name}.{item.Method.Name} has [McpServerTool] without a Name. Give it one."
                )
            )
            .ToHashSet(StringComparer.Ordinal);
        var rows = ToolRow().Matches(File.ReadAllText(DocumentPath())).Select(match => match.Groups[1].Value).ToList();

        var missing = declared.Except(rows).Order(StringComparer.Ordinal).ToList();
        var unknown = rows.Except(declared).Order(StringComparer.Ordinal).ToList();

        Assert.True(
            missing.Count == 0,
            "docs/mcp-tools.md has no row for: " + string.Join(", ", missing) + ". Add a row for each."
        );
        Assert.True(
            unknown.Count == 0,
            "docs/mcp-tools.md lists tools that no code declares: " + string.Join(", ", unknown) + ". Remove or rename those rows."
        );
        Assert.Equal(rows.Count, rows.Distinct(StringComparer.Ordinal).Count());
    }

    private static string DocumentPath()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "docs", "mcp-tools.md");
            if (File.Exists(path))
                return path;
        }
        throw new FileNotFoundException(
            $"docs/mcp-tools.md was not found above {AppContext.BaseDirectory}. Run the tests from a repository checkout."
        );
    }

    [GeneratedRegex(@"^\| `([a-z0-9_]+)` \|", RegexOptions.Multiline)]
    private static partial Regex ToolRow();
}
