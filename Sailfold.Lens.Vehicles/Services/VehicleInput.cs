using System.Globalization;
using System.Text.RegularExpressions;
using Sailfold.Core.Tools;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Lens.Vehicles.Services;

/// <summary>Validation of tool arguments. Messages name the argument and the next step and never repeat a VIN.</summary>
internal static partial class VehicleInput
{
    /// <summary>The largest odometer value accepted.</summary>
    public const int MaxDistance = 10_000_000;

    /// <summary>Returns trimmed text, or null when blank, rejecting over-long text and anything that looks like a VIN.</summary>
    public static string? Text(string? value, string argument, int maxLength)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (text.Length > maxLength)
            throw new ArgumentException(
                $"{argument} is {text.Length} characters; shorten it to {maxLength} or fewer."
            );
        if (VinInText().IsMatch(text))
            throw new ArgumentException(
                $"{argument} appears to contain a VIN, which may only be stored encrypted. Remove it here and save it with set_vehicle_vin."
            );
        return text;
    }

    /// <summary>Like <see cref="Text">Text</see>, for an argument that must be given.</summary>
    public static string Required(string? value, string argument, int maxLength) =>
        Text(value, argument, maxLength)
        ?? throw new ArgumentException($"{argument} is required; give a short description.");

    /// <summary>Returns the matching allowed value, or the fallback when blank.</summary>
    public static string Choice(
        string? value,
        string argument,
        IReadOnlyList<string> allowed,
        string? fallback = null
    )
    {
        var wanted = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToLowerInvariant();
        return wanted is not null && allowed.Contains(wanted)
            ? wanted
            : throw new ArgumentException(
                $"{argument} '{Shown(value)}' is not allowed. Use one of: {string.Join(", ", allowed)}."
            );
    }

    // A refused value is echoed only when it is short and holds no VIN.
    private static string Shown(string? value)
    {
        var text = value?.Trim() ?? "";
        return text.Length > 40 || VinInText().IsMatch(text) ? "(not shown)" : text;
    }

    /// <summary>Parses a yyyy-MM-dd date from 1900 on, optionally refusing future dates (one day of time-zone slack).</summary>
    public static DateOnly Date(string? value, string argument, DateOnly today, bool past)
    {
        if (
            !DateOnly.TryParseExact(
                value?.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date
            ) || date.Year is < 1900 or > 2200
        )
            throw new ArgumentException($"{argument} must be a date written as yyyy-MM-dd.");
        return past && date > today.AddDays(1)
            ? throw new ArgumentException(
                $"{argument} is in the future. Give the date it actually happened."
            )
            : date;
    }

    /// <summary>Checks an odometer value.</summary>
    public static int Distance(int value, string argument) =>
        value is >= 0 and <= MaxDistance
            ? value
            : throw new ArgumentException($"{argument} {value} must be between 0 and {MaxDistance}. Check the odometer reading and retry.");

    /// <summary>Upper-cases and checks a VIN. The value is never put in the error message.</summary>
    public static string Vin(string? value)
    {
        var vin = value?.Trim().ToUpperInvariant() ?? "";
        var valid =
            vin.Length is >= 5 and <= 17
            && vin.All(char.IsAsciiLetterOrDigit)
            && (vin.Length < 17 || vin.IndexOfAny(['I', 'O', 'Q']) < 0);
        return valid
            ? vin
            : throw new ArgumentException(
                "vin is not valid: use 17 letters and digits without I, O or Q (5 to 16 for a pre-1981 vehicle), with no spaces. Check it against the registration and retry."
            );
    }

    /// <summary>Saves, turning a concurrent duplicate into a message the caller can act on.</summary>
    public static async Task SaveAsync(DbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ToolException(
                "Nothing was saved because a matching entry already exists (same vehicle and details). Read it back with get_vehicle_history before retrying.",
                ex
            );
        }
    }

    // A 17-character run from the VIN alphabet that mixes letters and digits.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9])(?=[A-Za-z0-9]*\d)(?=[A-Za-z0-9]*[A-Za-z])[A-HJ-NPR-Za-hj-npr-z0-9]{17}(?![A-Za-z0-9])"
    )]
    private static partial Regex VinInText();
}
