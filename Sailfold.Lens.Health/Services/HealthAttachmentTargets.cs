using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Health.Services;

/// <summary>
/// Lets photos be attached to a health record. They follow the record: a share shows them as it shows the record, sensitive
/// ones only when it includes sensitive records, and only the person or their guardian may add, caption or remove them. A
/// record that is corrected or imported again gets a new id, so photos are stored under its first version's id and are reached
/// through any version.
/// </summary>
/// <param name="healthFactory">The Health Lens database.</param>
/// <param name="coreFactory">The core database.</param>
/// <param name="access">Health authorization.</param>
public sealed class HealthAttachmentTargets(
    IDbContextFactory<HealthDbContext> healthFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    AccessService access
) : IAttachmentTargets
{
    /// <summary>The kind for a photo attached to a health record.</summary>
    public const string Kind = "health_record";

    private sealed record Version(Guid Id, Guid SubjectId, string Sensitivity);

    /// <inheritdoc />
    public IReadOnlyCollection<string> Kinds { get; } = [Kind];

    /// <inheritdoc />
    public async Task<AttachmentTarget?> FindAsync(string kind, Guid recordId)
    {
        var versions = await VersionsAsync(recordId);
        if (versions.Count == 0 || (await access.GetCallerAsync()).PersonId is not { } me)
            return null;
        var subject = versions[0].SubjectId;
        await using var core = await coreFactory.CreateDbContextAsync();
        var reach = await AccessService.ReachAsync(core, me, subject);
        // Sensitive if any version is: a later reclassification covers the photos added before it.
        var visible = versions.All(v => AccessService.Allows(reach, v.Sensitivity));
        return visible
            ? new AttachmentTarget(AttachmentStore.HealthDomain, Kind, versions[0].Id, subject)
            : null;
    }

    /// <inheritdoc />
    public async Task<AttachmentTarget?> DescribeForAccessLogAsync(string kind, Guid recordId) =>
        (await VersionsAsync(recordId)).FirstOrDefault() is { } first
            ? new AttachmentTarget(AttachmentStore.HealthDomain, Kind, first.Id, first.SubjectId)
            : null;

    /// <inheritdoc />
    public async Task<bool> CanChangeAsync(AttachmentTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if ((await access.GetCallerAsync()).PersonId is not { } me)
            return false;
        await using var core = await coreFactory.CreateDbContextAsync();
        return await HouseholdAccess.CanManageAsync(core, me, target.SubjectId);
    }

    /// <inheritdoc />
    public async Task<Guid?> StoredIdAsync(Guid recordId) =>
        (await VersionsAsync(recordId)).FirstOrDefault()?.Id;

    // Every version of the record the id belongs to, first version first.
    private async Task<List<Version>> VersionsAsync(Guid recordId)
    {
        await using var db = await healthFactory.CreateDbContextAsync();
        var record = await db
            .Resources.AsNoTracking()
            .Where(r => r.Id == recordId)
            .Select(r => new { r.SubjectId, r.ResourceType, r.FhirId, r.ProviderId })
            .FirstOrDefaultAsync();
        if (record is null)
            return [];
        return await db
            .Resources.AsNoTracking()
            .Where(r =>
                r.SubjectId == record.SubjectId
                && r.ResourceType == record.ResourceType
                && r.FhirId == record.FhirId
                && r.ProviderId == record.ProviderId
            )
            .OrderBy(r => r.Version)
            .ThenBy(r => r.IngestedAt)
            .ThenBy(r => r.Id)
            .Select(r => new Version(r.Id, r.SubjectId, r.Sensitivity))
            .ToListAsync();
    }
}
