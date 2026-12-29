using System.Globalization;

namespace Sailfold.Core.Text;

/// <summary>The strict yyyy-MM-dd date form. Callers decide whether to trim and what to say when it does not parse.</summary>
public static class IsoDate
{
    /// <summary>Parses exactly yyyy-MM-dd, independent of the host's culture.</summary>
    /// <param name="value">The text to parse, as given.</param>
    /// <param name="date">The date, when it parses.</param>
    /// <returns>Whether it parsed.</returns>
    public static bool TryParse(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
