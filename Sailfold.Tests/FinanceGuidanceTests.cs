using System.Reflection;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Tools;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>The Finance Lens's server guidance stays in step with its tools.</summary>
public class FinanceGuidanceTests
{
    /// <summary>Every Finance tool is named in the guidance sent to AI clients.</summary>
    [Fact]
    public void GuidanceNamesEveryFinanceTool()
    {
        var tools = typeof(FinanceTools)
            .Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToList();
        Assert.NotEmpty(tools);
        Assert.DoesNotContain(tools, name => !FinanceInstructions.Text.Contains(name, StringComparison.Ordinal));
    }
}
