using System.Security.Cryptography;
using System.Text;

namespace Sailfold.Core.Tools;

/// <summary>
/// The confirmation code a destructive tool returns from its preview and requires back before it changes anything. It shows that
/// a preview was made and that the previewed state still holds. It does not show that a person saw or approved it.
/// </summary>
public static class PreviewCode
{
    /// <summary>Derives the code from everything that must still be true when the change is made.</summary>
    /// <param name="state">A stable description of the previewed state.</param>
    /// <returns>A short lower-case hexadecimal code.</returns>
    public static string Of(string state) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)))[..16];

    /// <summary>Checks a code a caller sent back.</summary>
    /// <param name="given">The caller's code, if any.</param>
    /// <param name="expected">The code for the current state.</param>
    /// <returns><see langword="true"/> only when the codes match, ignoring letter case.</returns>
    public static bool Matches(string? given, string expected) =>
        string.Equals(given?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
