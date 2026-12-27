using System.Security.Claims;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Gateway;

/// <summary>
/// A signed-in member in a GuardianEye app: a registered phone (<see cref="MobileSession">MobileSession</see>) or the web app
/// (<see cref="BrowserSession">BrowserSession</see>). Both get the care activity tools and must prepare and confirm the actions whose
/// approval the server owns. An AI connector has neither.
/// </summary>
/// <param name="AccountId">The member's login account.</param>
/// <param name="PersonId">The person that account signs in.</param>
/// <param name="Id">The session an approval is bound to.</param>
public record MemberSession(Guid AccountId, Guid PersonId, Guid Id)
{
    /// <summary>The phone or browser session of this request.</summary>
    /// <param name="context">The current request, or <see langword="null"/> outside a request.</param>
    /// <returns>The session, or <see langword="null"/> when the caller is not signed in to an app.</returns>
    internal static MemberSession? From(HttpContext? context) =>
        context?.Features.Get<MobileSession>()
        ?? (MemberSession?)context?.Features.Get<BrowserSession>();

    /// <summary>The phone or browser session of this request.</summary>
    /// <param name="context">The current request, or <see langword="null"/> outside a request.</param>
    /// <returns>The session.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not signed in to an app.</exception>
    internal static MemberSession Require(HttpContext? context) =>
        From(context)
        ?? throw new UnauthorizedAccessException(
            "This needs a member signed in to the Sailfold phone or web app. Sign in again there."
        );
}

/// <summary>A signed-in web app session (ADR-0005). The Gateway ends it on sign-out, expiry or restart.</summary>
/// <param name="AccountId">The member's login account.</param>
/// <param name="PersonId">The person that account signs in.</param>
/// <param name="Id">Chosen by the Gateway at sign-in and kept in its session store, never sent by the browser.</param>
public sealed record BrowserSession(Guid AccountId, Guid PersonId, Guid Id)
    : MemberSession(AccountId, PersonId, Id)
{
    /// <summary>The claim holding a web session's <see cref="MemberSession.Id">Id</see>.</summary>
    internal const string IdClaim = "ge:sid";

    /// <summary>Links a cookie-authenticated request to the member's account, checked again on every request.</summary>
    /// <param name="db">The core database.</param>
    /// <param name="principal">The session's principal.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The session, or <see langword="null"/> when the login is linked to no person.</returns>
    internal static async Task<BrowserSession?> CheckAsync(
        CoreDbContext db,
        ClaimsPrincipal principal,
        CancellationToken ct
    )
    {
        if (!Guid.TryParse(principal.FindFirstValue(IdClaim), out var id))
            return null;
        var login = WebSignIn.LoginOf(principal);
        var account = await db
            .PersonAccounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Login == login, ct);
        return account is null ? null : new BrowserSession(account.Id, account.PersonId, id);
    }
}
