using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Sailfold.Gateway;

/// <summary>
/// The opaque continuation tokens of paged collections. A cursor is encrypted and signed, and can be read only with the
/// scope it was made for: the caller's account, the collection, its filters and its ordering. It grants no access; the
/// caller is authorized again on every page.
/// </summary>
internal static class ApiCursor
{
    /// <summary>The longest cursor read back.</summary>
    internal const int MaxLength = 500_000;

    private const string Purpose = "GuardianEye.ApiCursor.v1";

    /// <summary>Makes a cursor.</summary>
    /// <typeparam name="T">The position's type.</typeparam>
    /// <param name="protection">The Gateway's data protection.</param>
    /// <param name="scope">Everything the cursor is bound to.</param>
    /// <param name="position">Where the next page starts.</param>
    /// <returns>The cursor.</returns>
    internal static string Write<T>(IDataProtectionProvider protection, object scope, T position) =>
        Protector(protection, scope).Protect(JsonSerializer.Serialize(position));

    /// <summary>Reads a cursor a caller sent back.</summary>
    /// <typeparam name="T">The position's type.</typeparam>
    /// <param name="protection">The Gateway's data protection.</param>
    /// <param name="scope">Everything the cursor has to be bound to.</param>
    /// <param name="cursor">The cursor.</param>
    /// <returns>The position, or null when the cursor was changed or made for another scope.</returns>
    internal static T? Read<T>(IDataProtectionProvider protection, object scope, string cursor)
        where T : class
    {
        if (cursor.Length > MaxLength)
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(Protector(protection, scope).Unprotect(cursor));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    // The scope is part of the key derivation, so a cursor cannot be moved to another scope.
    private static IDataProtector Protector(IDataProtectionProvider protection, object scope) =>
        protection.CreateProtector(Purpose, JsonSerializer.Serialize(scope));
}
