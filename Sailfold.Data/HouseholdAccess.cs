using Sailfold.Core;
using Sailfold.Core.Auditing;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>The person behind the current login, as recorded in <c>core.person_account</c>.</summary>
/// <param name="Login">The issuer-qualified login, or <c>local</c> for the host's own Lens.</param>
/// <param name="PersonId">The linked person, or null when the login is not linked to anyone.</param>
/// <param name="Name">The linked person's display name, or null when the login is not linked.</param>
public sealed record HouseholdCaller(string Login, Guid? PersonId, string? Name);

/// <summary>
/// The shared rules every Lens uses to identify the caller, decide whether they manage a person, and write the append-only
/// access log (ADR-0006). They live with the core schema so a Lens never keeps its own copy: self and active guardian manage a
/// person, nothing is implied by household membership, and every denial or read of someone else's data is logged.
/// </summary>
public static class HouseholdAccess
{
    /// <summary>The access log tool name of the admin database explorer (ADR-0006), whose reads span every domain.</summary>
    public const string AdminExplorerTool = "admin_explorer";

    /// <summary>Finds the person the current login is linked to.</summary>
    /// <param name="core">The core database context.</param>
    /// <returns>The caller, with a null person when the login is not linked to anyone.</returns>
    public static async Task<HouseholdCaller> ResolveCallerAsync(CoreDbContext core)
    {
        var login = AuditContext.Current.Actor;
        var account = await core
            .PersonAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Login == login);
        if (account is null)
            return new HouseholdCaller(login, null, null);
        var name = await core
            .DataSubjects.Where(s => s.Id == account.PersonId)
            .Select(s => s.DisplayName)
            .FirstAsync();
        return new HouseholdCaller(login, account.PersonId, name);
    }

    /// <summary>The signed-in person, for what every member of the household shares.</summary>
    /// <param name="core">The core database context.</param>
    /// <param name="shared">What the caller asked for, named in the refusal, such as <c>connected services</c>.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The caller.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public static async Task<HouseholdCaller> ResolveMemberAsync(
        CoreDbContext core,
        string shared,
        CancellationToken ct = default
    )
    {
        var caller = await ResolveCallerAsync(core);
        if (caller.PersonId is null)
            throw new UnauthorizedAccessException(
                $"This login is not linked to a person in the household, so it has no {shared}. Ask the household administrator to link it."
            );
        return caller;
    }

    /// <summary>Returns the guardianships that are in effect today.</summary>
    /// <param name="core">The core database context.</param>
    /// <param name="clock">The clock that decides the household's day; the system clock when null.</param>
    /// <returns>A no-tracking query of active guardianships.</returns>
    public static IQueryable<Guardianship> ActiveGuardianships(
        CoreDbContext core,
        TimeProvider? clock = null
    )
    {
        var today = clock.Today();
        return core
            .Guardianships.AsNoTracking()
            .Where(g => g.StartsOn <= today && (g.EndsOn == null || g.EndsOn >= today));
    }

    /// <summary>Decides whether a caller manages a person: they are that person, or an active guardian of them.</summary>
    /// <param name="core">The core database context.</param>
    /// <param name="caller">The calling person.</param>
    /// <param name="subject">The person whose records are being managed.</param>
    /// <returns>True when the caller may manage the subject.</returns>
    public static async Task<bool> CanManageAsync(CoreDbContext core, Guid caller, Guid subject)
    {
        if (caller == subject)
            return true;
        return await ActiveGuardianships(core)
            .AnyAsync(g => g.GuardianId == caller && g.ChildId == subject);
    }

    /// <summary>Decides whether a person is an adult: nobody is their guardian today (ADR-0006).</summary>
    /// <param name="core">The core database context.</param>
    /// <param name="person">The person to check.</param>
    /// <param name="ct">Cancels the query.</param>
    /// <returns>True when the person has no active guardian.</returns>
    public static async Task<bool> IsAdultAsync(
        CoreDbContext core,
        Guid person,
        CancellationToken ct = default
    ) => !await ActiveGuardianships(core).AnyAsync(g => g.ChildId == person, ct);

    /// <summary>Picks the person a typed name means: an exact match ignoring case, otherwise the only name starting with it.</summary>
    /// <typeparam name="T">The candidate type.</typeparam>
    /// <param name="candidates">The people to choose from.</param>
    /// <param name="name">Reads a candidate's display name.</param>
    /// <param name="wanted">The typed name.</param>
    /// <returns>The match, or null when nothing matches or more than one name starts with the text.</returns>
    public static T? MatchByName<T>(IReadOnlyList<T> candidates, Func<T, string> name, string wanted)
        where T : class
    {
        var exact = candidates.FirstOrDefault(c =>
            name(c).Equals(wanted, StringComparison.OrdinalIgnoreCase)
        );
        if (exact is not null)
            return exact;
        var prefixed = candidates
            .Where(c => name(c).StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        return prefixed.Count == 1 ? prefixed[0] : null;
    }

    /// <summary>
    /// Reads the access log as the person it is about sees it: the rows of every domain about them and the children they are
    /// an active guardian of, newest first. Rows about anyone else, and rows that name nobody, are left out.
    /// </summary>
    /// <param name="core">The core database context to read from.</param>
    /// <param name="personId">The signed-in person.</param>
    /// <param name="limit">The most rows to return.</param>
    /// <returns>The rows.</returns>
    public static async Task<List<AccessLogEntry>> ReadAccessLogAsync(CoreDbContext core, Guid personId, int limit)
    {
        var children = await ActiveGuardianships(core)
            .Where(g => g.GuardianId == personId)
            .Select(g => g.ChildId)
            .ToListAsync();
        var mine = children.Append(personId).Cast<Guid?>().ToList();
        return await core
            .AccessLog.AsNoTracking()
            .Where(l => mine.Contains(l.SubjectId))
            .OrderByDescending(l => l.At)
            .Take(limit)
            .ToListAsync();
    }

    /// <summary>Appends one row to the access log for a read of someone's data or a refused attempt.</summary>
    /// <param name="core">The core database context to write through.</param>
    /// <param name="caller">The caller.</param>
    /// <param name="subjectId">The person or pet the call was about, if known.</param>
    /// <param name="domain">The access domain, such as <c>health</c> or <c>recordings</c>.</param>
    /// <param name="tool">The tool that was called.</param>
    /// <param name="outcome">The outcome, such as <c>allowed</c> or <c>denied</c>.</param>
    /// <param name="count">How many records the call returned.</param>
    /// <returns>A task that completes when the row is saved.</returns>
    public static async Task WriteAccessLogAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        Guid? subjectId,
        string domain,
        string tool,
        string outcome,
        int count
    )
    {
        var id = AuditContext.Current;
        core.AccessLog.Add(
            new AccessLogEntry
            {
                CallerPersonId = caller.PersonId,
                Actor = caller.Login,
                SubjectId = subjectId,
                Domain = domain,
                Tool = tool,
                Outcome = outcome,
                Count = count,
                Origin = id.Origin,
                RequestId = id.RequestId,
            }
        );
        await core.SaveChangesAsync();
    }

    /// <summary>Adds the append-only history row for a change to a grant. The caller saves it with the change itself.</summary>
    /// <param name="core">The core database context.</param>
    /// <param name="grant">The grant that changed.</param>
    /// <param name="action">What happened, such as <c>created</c> or <c>revoked</c>.</param>
    /// <param name="actor">The person who made the change, or null when an administrator did it on the host.</param>
    public static void RecordGrantEvent(CoreDbContext core, AccessGrant grant, string action, Guid? actor)
    {
        var id = AuditContext.Current;
        core.GrantEvents.Add(
            new GrantEvent
            {
                GrantId = grant.Id,
                Action = action,
                SubjectId = grant.SubjectId,
                GranteeId = grant.GranteeId,
                Domain = grant.Domain,
                IncludesSensitive = grant.IncludesSensitive,
                ActorPersonId = actor,
                Actor = id.Actor,
                Origin = id.Origin,
                RequestId = id.RequestId,
                Note = grant.Note,
            }
        );
    }
}
