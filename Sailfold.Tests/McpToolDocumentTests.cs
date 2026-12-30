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
        var rows = ChatEligibility().Keys;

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
    }

    /// <summary>Reads the chat classification in each entry of the MCP tool inventory.</summary>
    internal static IReadOnlyDictionary<string, string> ChatEligibility()
    {
        var path = Path.Combine(TestRepository.Root(), "docs", "mcp-tools.md");
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in ToolRow().Matches(File.ReadAllText(path)))
        {
            var name = match.Groups[1].Value;
            var classification = match.Groups[2].Value;
            Assert.False(
                string.IsNullOrEmpty(classification),
                $"Tool '{name}' is missing its chat eligibility classification. Add it to the last column of docs/mcp-tools.md."
            );
            Assert.True(rows.TryAdd(name, classification), $"Tool '{name}' has multiple inventory rows. Keep one in docs/mcp-tools.md.");
        }
        return rows;
    }

    [GeneratedRegex(
        @"^\| `([a-z0-9_]+)` \| .*?(?: \| (Member-safe read|Side-effecting read|Proposed write|Privileged/operator-only|Unsupported)(?:\. [^\r\n]*)? \|)?[\r]?$",
        RegexOptions.Multiline
    )]
    private static partial Regex ToolRow();
}
