using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Pets.Services;

/// <summary>
/// Lets photos be attached to a pet or one of its records. Pet records are shared by the household, so whoever may reach the
/// Pets tools may see them; each household has its own database.
/// </summary>
/// <param name="dbFactory">The Pets database.</param>
public sealed class PetAttachmentTargets(IDbContextFactory<PetsDbContext> dbFactory)
    : IAttachmentTargets
{
    /// <summary>The attachment domain of pet records.</summary>
    public const string Domain = AttachmentStore.PetsDomain;

    /// <summary>The kind for a photo attached to the pet itself.</summary>
    public const string Pet = "pet";

    /// <inheritdoc />
    public IReadOnlyCollection<string> Kinds { get; } =
        [Pet, "visit", "vaccination", "medication", "condition", "measurement"];

    /// <inheritdoc />
    public async Task<AttachmentTarget?> FindAsync(string kind, Guid recordId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var petId = kind switch
        {
            Pet => (Guid?)recordId,
            "visit" => await db.Visits.Where(x => x.Id == recordId)
                .Select(x => (Guid?)x.PetId)
                .FirstOrDefaultAsync(),
            "vaccination" => await db.Vaccinations.Where(x => x.Id == recordId)
                .Select(x => (Guid?)x.PetId)
                .FirstOrDefaultAsync(),
            "medication" => await db.Medications.Where(x => x.Id == recordId)
                .Select(x => (Guid?)x.PetId)
                .FirstOrDefaultAsync(),
            "condition" => await db.Conditions.Where(x => x.Id == recordId)
                .Select(x => (Guid?)x.PetId)
                .FirstOrDefaultAsync(),
            "measurement" => await db.Measurements.Where(x => x.Id == recordId)
                .Select(x => (Guid?)x.PetId)
                .FirstOrDefaultAsync(),
            _ => null,
        };
        if (petId is not { } id)
            return null;
        return await db.Pets.AnyAsync(p => p.SubjectId == id)
            ? new AttachmentTarget(Domain, kind, recordId, id)
            : null;
    }
}
