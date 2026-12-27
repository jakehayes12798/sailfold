using Sailfold.Lens.Finance.Models;

namespace Sailfold.Lens.Finance.Services;

/// <summary>One account as Plaid Link described it to the hosted page (<c>metadata.accounts</c>), before any token exchange.</summary>
/// <param name="Name">The account's name.</param>
/// <param name="Mask">The account's short display suffix; some institutions give none.</param>
/// <param name="Type">Plaid's account type, for example <c>depository</c>.</param>
/// <param name="Subtype">Plaid's account subtype, for example <c>money market</c>.</param>
public sealed record LinkedAccountInfo(string? Name, string? Mask, string? Type, string? Subtype);

/// <summary>
/// Decides whether an account offered by a new Plaid Link session is one already saved. Linking it again would create a second
/// Plaid Item and list every account and transaction twice. Follows Plaid's duplicate-Item guidance: compare Link's metadata
/// and do not exchange the public token.
/// </summary>
public static class DuplicateBankLink
{
    /// <summary>
    /// True when both describe the same account: same type, subtype and mask, or, when either mask is missing, same type, subtype
    /// and name. Plaid's account ids are not compared because a new Item gives the same account a new id.
    /// </summary>
    /// <param name="saved">An account already stored for the person at the same institution.</param>
    /// <param name="offered">An account the new Link session reports.</param>
    /// <returns>Whether linking <paramref name="offered"/> would duplicate <paramref name="saved"/>.</returns>
    public static bool IsSameAccount(FinanceAccount saved, LinkedAccountInfo offered)
    {
        if (Kind(saved.Type) != Kind(offered.Type) || Kind(saved.Subtype) != Kind(offered.Subtype))
            return false;
        return string.IsNullOrWhiteSpace(saved.Mask) || string.IsNullOrWhiteSpace(offered.Mask)
            ? SameText(saved.Name, offered.Name)
            : SameText(saved.Mask, offered.Mask);
    }

    private static bool SameText(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    // Link says "money market"; the saved value is the Plaid library's enum name, "MoneyMarket".
    private static string Kind(string? value) =>
        string.Concat((value ?? "").Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
