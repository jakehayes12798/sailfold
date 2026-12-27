using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Bills.Services;

/// <summary>Decides whether the current caller may read the household's stored bill history.</summary>
public interface IBillHistoryAccess
{
    /// <summary>Returns when the caller may read bill history and throws when they may not.</summary>
    /// <param name="tool">The tool being called, used in the refusal and the access log.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>A task that completes when the caller is allowed.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller may not read bill history.</exception>
    Task RequireAsync(string tool, CancellationToken cancellationToken = default);
}

/// <summary>
/// The rule for the Bills Lens's own stdio server, which only someone signed in on the host PC can start: it allows every call.
/// </summary>
public sealed class HostBillHistoryAccess : IBillHistoryAccess
{
    /// <inheritdoc />
    public Task RequireAsync(string tool, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>
/// The rule for remote callers: bills are household-wide, so any adult household member may read them, and a child or a login
/// that is not linked to a person may not. Refusals are written to the access log (ADR-0006).
/// </summary>
/// <param name="core">Creates the core database context that knows the household's people.</param>
public sealed class AdultBillHistoryAccess(IDbContextFactory<CoreDbContext> core)
    : IBillHistoryAccess
{
    private const string Domain = "bills";

    /// <inheritdoc />
    public async Task RequireAsync(string tool, CancellationToken cancellationToken = default)
    {
        await using var db = await core.CreateDbContextAsync(cancellationToken);
        var caller = await HouseholdAccess.ResolveCallerAsync(db);
        if (
            caller.PersonId is { } person
            && await HouseholdAccess.IsAdultAsync(db, person, cancellationToken)
        )
            return;

        await HouseholdAccess.WriteAccessLogAsync(
            db,
            caller,
            null,
            Domain,
            tool,
            "denied",
            0
        );
        throw new UnauthorizedAccessException(
            caller.PersonId is null
                ? $"Not permitted: {tool} is for adult household members and this sign-in is not linked to a household person. Next step: ask the household administrator to link this login to your person (see 'Add a household member' in docs/operations.md)."
                : $"Not permitted: {tool} is for adult household members and this account is recorded as a child with an active guardian. Next step: ask an adult in the household about the bills."
        );
    }
}
