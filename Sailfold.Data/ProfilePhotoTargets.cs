using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>
/// The one profile photo of a person or a pet, kept in the attachment store under the subject's own id. A pet's photo follows
/// the Pets rule: the household shares it. A person's photo is seen by that person, their active guardians and anyone they have
/// an active share with (ADR-0006); only the person or a guardian may set or remove it. Household membership alone gives nothing.
/// </summary>
/// <param name="coreFactory">The core database.</param>
public sealed class ProfilePhotoTargets(IDbContextFactory<CoreDbContext> coreFactory)
    : IAttachmentTargets
{
    /// <summary>The kind of a profile photo; its record id is the person's or pet's id.</summary>
    public const string Kind = "profile";

    /// <inheritdoc />
    public IReadOnlyCollection<string> Kinds { get; } = [Kind];

    /// <inheritdoc />
    public bool HoldsOne(string kind) => true;

    /// <inheritdoc />
    public async Task<AttachmentTarget?> FindAsync(string kind, Guid recordId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var target = new AttachmentTarget(Kind, Kind, recordId, recordId);
        switch (await KindOfAsync(core, recordId))
        {
            case DataSubjectKind.Pet:
                return target;
            case DataSubjectKind.Person:
                var caller = await HouseholdAccess.ResolveCallerAsync(core);
                if (caller.PersonId is not { } id)
                    return null;
                if (await HouseholdAccess.CanManageAsync(core, id, recordId))
                    return target;
                var now = DateTimeOffset.UtcNow;
                return await core.AccessGrants.AnyAsync(g =>
                    g.SubjectId == recordId
                    && g.GranteeId == id
                    && g.RevokedAt == null
                    && (g.ExpiresAt == null || g.ExpiresAt > now)
                )
                    ? target
                    : null;
            default:
                return null;
        }
    }

    /// <inheritdoc />
    public async Task<AttachmentTarget?> DescribeForAccessLogAsync(string kind, Guid recordId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        return await KindOfAsync(core, recordId) == DataSubjectKind.Person
            ? new AttachmentTarget(Kind, Kind, recordId, recordId)
            : null;
    }

    /// <inheritdoc />
    public async Task<bool> CanChangeAsync(AttachmentTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        await using var core = await coreFactory.CreateDbContextAsync();
        if (await KindOfAsync(core, target.SubjectId) != DataSubjectKind.Person)
            return true;
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return caller.PersonId is { } id
            && await HouseholdAccess.CanManageAsync(core, id, target.SubjectId);
    }

    // Null for an id that is not a person or pet of this household.
    private static async Task<DataSubjectKind?> KindOfAsync(CoreDbContext core, Guid subjectId)
    {
        return await core
            .DataSubjects.Where(s => s.Id == subjectId)
            .Select(s => (DataSubjectKind?)s.Kind)
            .FirstOrDefaultAsync();
    }
}
