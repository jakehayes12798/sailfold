using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>Tells a signed-in caller what they are called, for greetings. It takes no argument, so it cannot name anyone else.</summary>
/// <param name="factory">The core database.</param>
[McpServerToolType]
public sealed class SignedInPersonTools(IDbContextFactory<CoreDbContext> factory)
{
    internal const string ToolName = "get_my_first_name";

    /// <summary>Returns the first name of the person the caller's login is linked to.</summary>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>JSON with <c>firstName</c>, which is null when there is no name that is safe to show.</returns>
    [
        McpServerTool(Name = ToolName, ReadOnly = true),
        Description(
            "Get the signed-in person's own first name, for greeting them. firstName is null when none is recorded; greet them without a name then."
        )
    ]
    public Task<string> GetMyFirstName(CancellationToken ct = default) =>
        ToolErrors.RunAsync(ToolName, async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var caller = await HouseholdAccess.ResolveCallerAsync(db);
            return JsonSerializer.Serialize(new { firstName = FirstName(caller.Name) }, ToolJson.Options);
        });

    /// <summary>The first word of a person's display name, unless the name looks like an email address or an ID.</summary>
    /// <param name="displayName">The name recorded for the person.</param>
    /// <returns>The first name, or <see langword="null"/> when there is none that is safe to show.</returns>
    internal static string? FirstName(string? displayName)
    {
        // Checked on the whole name, so no part of an address or a login ever reaches a greeting.
        if (displayName is null || displayName.AsSpan().IndexOfAny('@', '|') >= 0)
            return null;
        var first = displayName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.TrimEnd(',');
        return first is not null && first.Any(char.IsLetter) && !first.Any(char.IsDigit)
            ? first
            : null;
    }
}
