using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Health.Services;

/// <summary>How much of a person's records a caller may see (ADR-0006).</summary>
public enum Reach
{
    /// <summary>No access.</summary>
    None = 0,
    /// <summary>Records of standard sensitivity only.</summary>
    Standard = 1,
    /// <summary>All records, including sensitive ones.</summary>
    All = 2,
}

/// <summary>The person behind the current request.</summary>
/// <param name="Login">The sign-in name.</param>
/// <param name="PersonId">The linked person, or null when the login is not linked.</param>
/// <param name="Name">The person's name.</param>
public sealed record Caller(string Login, Guid? PersonId, string? Name);

/// <summary>A health share a caller may revoke, described for review before revocation.</summary>
/// <param name="Id">The share id.</param>
/// <param name="Records">Whose records the share covers.</param>
/// <param name="With">Who receives them.</param>
/// <param name="Active">Whether the share is still unrevoked.</param>
public sealed record RevocableShare(Guid Id, string Records, string With, bool Active);

/// <summary>A person whose health records the caller may see.</summary>
/// <param name="Id">The person's identifier.</param>
/// <param name="Name">The person's name.</param>
/// <param name="Relationship">How the caller is allowed to see them.</param>
/// <param name="Reach">How much the caller may see.</param>
public sealed record AccessibleSubject(Guid Id, string Name, string Relationship, Reach Reach)
{
    /// <summary>True for the caller themself and a child they are guardian of; false for someone who only shared with them.</summary>
    public bool CanManage => Relationship != "shared with you";
}

/// <summary>Restricts health record queries to what a caller's reach over one person allows.</summary>
public static class HealthVisibility
{
    /// <summary>Keeps one person's records, without sensitive ones unless the caller's reach includes them.</summary>
    /// <param name="records">The record query.</param>
    /// <param name="subject">The person, as resolved by <see cref="AccessService">AccessService</see>.</param>
    /// <returns>The restricted query.</returns>
    public static IQueryable<HealthResource> VisibleTo(
        this IQueryable<HealthResource> records,
        AccessibleSubject subject
    )
    {
        var id = subject.Id;
        var rows = records.Where(r => r.SubjectId == id);
        return subject.Reach switch
        {
            Reach.All => rows,
            Reach.Standard => rows.Where(r => r.Sensitivity == Sensitivity.Standard),
            _ => rows.Where(r => false),
        };
    }
}

/// <summary>
/// The single place health authorization is decided: self, active guardian, or an active grant. Never reversed,
/// never transitive, never implied by household membership. Reads of someone else's data and every denial are
/// written to the append-only <c>core.access_log</c>.
/// </summary>
public class AccessService(IDbContextFactory<CoreDbContext> coreFactory)
{
    /// <summary>The access grant domain for Health.</summary>
    public const string Domain = "health";
    private const string NoAccess = "You do not have access to that person's health records.";

    /// <summary>Resolves the caller of the current request.</summary>
    public async Task<Caller> GetCallerAsync()
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return new Caller(caller.Login, caller.PersonId, caller.Name);
    }

    /// <summary>Whether a reach covers a record of this sensitivity.</summary>
    /// <param name="reach">The caller's reach over the record's person.</param>
    /// <param name="sensitivity">The record's <see cref="Models.Sensitivity">sensitivity</see>.</param>
    /// <returns>True when the caller may see the record.</returns>
    public static bool Allows(Reach reach, string sensitivity) =>
        reach == Reach.All || (reach == Reach.Standard && sensitivity == Sensitivity.Standard);

    /// <summary>How much of a subject's health records a caller may see.</summary>
    /// <param name="core">The shared context.</param>
    /// <param name="caller">The person asking.</param>
    /// <param name="subject">The person whose records are asked for.</param>
    /// <returns>The caller's reach.</returns>
    public static async Task<Reach> ReachAsync(CoreDbContext core, Guid caller, Guid subject)
    {
        if (await CanManageAsync(core, caller, subject))
            return Reach.All;
        var now = DateTimeOffset.UtcNow;
        var grants = await core
            .AccessGrants.AsNoTracking()
            .Where(g => g.SubjectId == subject && g.GranteeId == caller && g.Domain == Domain)
            .ToListAsync();
        var active = grants.Where(g => g.IsActive(now)).ToList();
        if (active.Count == 0)
            return Reach.None;
        return active.Any(g => g.IncludesSensitive) ? Reach.All : Reach.Standard;
    }

    /// <summary>Lists the people whose health records the caller may see.</summary>
    /// <param name="caller">The caller.</param>
    /// <returns>The accessible people, or none when the login is not linked.</returns>
    public async Task<List<AccessibleSubject>> SubjectsAsync(Caller caller)
    {
        if (caller.PersonId is not { } me)
            return [];
        await using var core = await coreFactory.CreateDbContextAsync();
        var people = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .OrderBy(s => s.DisplayName)
            .ToListAsync();
        var result = new List<AccessibleSubject>();
        foreach (var p in people)
        {
            var reach = await ReachAsync(core, me, p.Id);
            if (reach == Reach.None)
                continue;
            var relationship =
                p.Id == me ? "you"
                : await CanManageAsync(core, me, p.Id) ? "your child (guardian)"
                : "shared with you";
            result.Add(new AccessibleSubject(p.Id, p.DisplayName, relationship, reach));
        }
        return result;
    }

    /// <summary>Resolves "me", null, or a person's name to a subject the caller may read. Denials are logged.</summary>
    public async Task<(AccessibleSubject Subject, Caller Caller)> ResolveAsync(
        string? person,
        string tool
    )
    {
        var caller = await GetCallerAsync();
        var wanted =
            string.IsNullOrWhiteSpace(person)
            || person.Trim().Equals("me", StringComparison.OrdinalIgnoreCase)
                ? null
                : person.Trim();
        var visible = await SubjectsAsync(caller);
        AccessibleSubject? match = wanted is null
            ? visible.FirstOrDefault(s => s.Id == caller.PersonId)
            : HouseholdAccess.MatchByName(visible, s => s.Name, wanted);
        if (match is null)
        {
            // Record the refused attempt against the person who was named (if there is one), so they can see it in their
            // own access log. The caller is told nothing about whether that person exists.
            Guid? target = null;
            if (wanted is not null)
            {
                await using var core = await coreFactory.CreateDbContextAsync();
                var people = await core
                    .DataSubjects.AsNoTracking()
                    .Where(s => s.Kind == DataSubjectKind.Person)
                    .ToListAsync();
                target = (
                    people.FirstOrDefault(s =>
                        s.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    )
                    ?? people.FirstOrDefault(s =>
                        s.DisplayName.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)
                    )
                )?.Id;
            }
            await LogAsync(caller, target, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                wanted is null
                    ? "This login is not linked to a person, so it has no health records."
                    : NoAccess
            );
        }
        return (match, caller);
    }

    /// <summary>Records a read of someone else's data. Reading your own data is not logged.</summary>
    public async Task LogReadAsync(Caller caller, Guid subjectId, string tool, int count)
    {
        if (caller.PersonId == subjectId)
            return;
        await LogAsync(caller, subjectId, tool, "allowed", count);
    }

    /// <summary>Writes an entry to the access log.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="subjectId">The person whose records were requested, when there is one.</param>
    /// <param name="tool">The tool that was called.</param>
    /// <param name="outcome">The result of the access check.</param>
    /// <param name="count">How many records were involved.</param>
    public async Task LogAsync(
        Caller caller,
        Guid? subjectId,
        string tool,
        string outcome,
        int count
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        await HouseholdAccess.WriteAccessLogAsync(
            core,
            new HouseholdCaller(caller.Login, caller.PersonId, caller.Name),
            subjectId,
            Domain,
            tool,
            outcome,
            count
        );
    }

    // --== Grants ==-- //

    /// <summary>Shares a person's health records with another person.</summary>
    public async Task<AccessGrant> CreateGrantAsync(
        Caller caller,
        Guid subjectId,
        Guid granteeId,
        bool includeSensitive,
        DateTimeOffset? expiresAt,
        string? note
    )
    {
        if (caller.PersonId is not { } me)
            throw new UnauthorizedAccessException("This login is not linked to a person.");
        if (granteeId == subjectId)
            throw new ArgumentException("A person already has access to their own records.");
        await using var core = await coreFactory.CreateDbContextAsync();
        if (!await CanManageAsync(core, me, subjectId))
            throw new UnauthorizedAccessException(
                "Only a person, or their guardian, can share that person's records."
            );
        var grant = new AccessGrant
        {
            SubjectId = subjectId,
            GranteeId = granteeId,
            Domain = Domain,
            IncludesSensitive = includeSensitive,
            CreatedBy = me,
            ExpiresAt = expiresAt,
            Note = note,
        };
        core.AccessGrants.Add(grant);
        RecordGrantEvent(core, grant, "created", me);
        await core.SaveChangesAsync();
        return grant;
    }

    /// <summary>Describes a health share the caller may revoke, without changing it.</summary>
    /// <param name="caller">The signed-in caller.</param>
    /// <param name="grantId">The share id from <c>list_health_shares</c>.</param>
    /// <returns>Whose records the share covers, who receives them, and whether it is still unrevoked.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller has no linked person or may not change the share.</exception>
    /// <exception cref="ToolException">No health share has that id.</exception>
    public async Task<RevocableShare> DescribeRevocableGrantAsync(Caller caller, Guid grantId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var grant = await FindRevocableGrantAsync(core, caller, grantId);
        var names = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Id == grant.SubjectId || s.Id == grant.GranteeId)
            .ToDictionaryAsync(s => s.Id, s => s.DisplayName);
        return new RevocableShare(
            grant.Id,
            names.GetValueOrDefault(grant.SubjectId, "a household member"),
            names.GetValueOrDefault(grant.GranteeId, "a household member"),
            grant.RevokedAt is null
        );
    }

    private static async Task<AccessGrant> FindRevocableGrantAsync(
        CoreDbContext core,
        Caller caller,
        Guid grantId
    )
    {
        if (caller.PersonId is not { } me)
            throw new UnauthorizedAccessException("This login is not linked to a person.");
        var grant = await core.AccessGrants.FirstOrDefaultAsync(g =>
            g.Id == grantId && g.Domain == Domain
        )
            ?? throw new ToolException(
                "No health share with that id exists. Call list_health_shares for the current share ids and retry."
            );
        if (grant.GranteeId != me && !await CanManageAsync(core, me, grant.SubjectId))
            throw new UnauthorizedAccessException("You cannot change that share.");
        return grant;
    }

    /// <summary>Revokes a grant. Allowed to the subject, an active guardian of the subject, or the grantee.</summary>
    /// <param name="caller">The signed-in caller.</param>
    /// <param name="grantId">The share id from <c>list_health_shares</c>.</param>
    /// <returns>The grant, unchanged when it was already revoked.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller has no linked person or may not change the share.</exception>
    /// <exception cref="ToolException">No health share has that id.</exception>
    public async Task<AccessGrant> RevokeGrantAsync(Caller caller, Guid grantId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var grant = await FindRevocableGrantAsync(core, caller, grantId);
        if (grant.RevokedAt is not null)
            return grant;
        var me = caller.PersonId!.Value;
        grant.RevokedAt = DateTimeOffset.UtcNow;
        grant.RevokedBy = me;
        RecordGrantEvent(core, grant, "revoked", me);
        await core.SaveChangesAsync();
        return grant;
    }

    /// <summary>Whether a caller may manage a subject's health data and shares.</summary>
    /// <param name="core">The shared context.</param>
    /// <param name="caller">The person asking.</param>
    /// <param name="subject">The person being managed.</param>
    /// <returns>Whether the caller may manage them.</returns>
    public static async Task<bool> CanManageAsync(CoreDbContext core, Guid caller, Guid subject)
    {
        return await HouseholdAccess.CanManageAsync(core, caller, subject);
    }

    internal static IQueryable<Guardianship> ActiveGuardianships(CoreDbContext core) =>
        HouseholdAccess.ActiveGuardianships(core);

    internal static void RecordGrantEvent(
        CoreDbContext core,
        AccessGrant g,
        string action,
        Guid actor
    )
    {
        var id = AuditContext.Current;
        core.GrantEvents.Add(
            new GrantEvent
            {
                GrantId = g.Id,
                Action = action,
                SubjectId = g.SubjectId,
                GranteeId = g.GranteeId,
                Domain = g.Domain,
                IncludesSensitive = g.IncludesSensitive,
                ActorPersonId = actor,
                Actor = id.Actor,
                Origin = id.Origin,
                RequestId = id.RequestId,
                Note = g.Note,
            }
        );
    }
}
