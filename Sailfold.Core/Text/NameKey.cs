using System.Text;

namespace Sailfold.Core.Text;

/// <summary>The one way GuardianEye compares names that people write differently: a provider, a clinic, a person's alias.</summary>
public static class NameKey
{
    /// <summary>Lower-cases a name and drops everything except letters and digits, so "Cedar Grove, Inc." equals "cedargroveinc".</summary>
    /// <param name="value">The name to normalize.</param>
    /// <returns>The normalized text, empty when there is nothing to compare.</returns>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
            if (char.IsLetterOrDigit(c))
                builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }
}
