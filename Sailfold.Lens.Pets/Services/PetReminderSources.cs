using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Pets.Services;

/// <summary>
/// The one mapping from pet records to care reminder events, used by <c>get_upcoming_due</c> and by the Gateway's
/// scheduled pass that stores reminders whether or not anyone who may write has read them.
/// </summary>
public static class PetReminderSources
{
    /// <summary>How far ahead reminders are listed and stored when the caller gives no window.</summary>
    public const int DefaultLookAheadDays = 60;

    private const string Domain = PetAttachmentTargets.Domain;

    /// <summary>Returns the vaccine and medication events of living pets that are due within the window.</summary>
    /// <param name="db">The Pets context.</param>
    /// <param name="today">The current local date.</param>
    /// <param name="days">How far ahead to look.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The due events, and the name of each living pet by subject id.</returns>
    public static async Task<(IReadOnlyList<CareDueEvent> Events, IReadOnlyDictionary<Guid, string> PetNames)> ReadAsync(
        PetsDbContext db,
        DateOnly today,
        int days,
        CancellationToken cancellationToken = default
    )
    {
        var horizon = today.AddDays(days);
        var latest = await db
            .Vaccinations.Where(v => v.NextDueOn != null)
            .GroupBy(v => new { v.PetId, v.Vaccine })
            .Select(g => g.OrderByDescending(v => v.AdministeredOn).First())
            .ToListAsync(cancellationToken);
        var activePets = await db
            .Pets.Include(p => p.Subject)
            .Where(p => p.Status == "Active")
            .ToListAsync(cancellationToken);
        var names = activePets.ToDictionary(p => p.SubjectId, p => p.Subject!.DisplayName);
        var events = latest
            .Where(v => names.ContainsKey(v.PetId) && v.NextDueOn <= horizon)
            .Select(v => new CareDueEvent(
                v.PetId,
                Domain,
                $"vaccination:{v.Id:N}",
                "vaccination",
                v.Vaccine,
                v.NextDueOn
            ))
            .ToList();
        var dueMeds = await db
            .Medications.Where(m => m.NextDueOn != null && (m.EndedOn == null || m.EndedOn >= today))
            .ToListAsync(cancellationToken);
        events.AddRange(
            dueMeds
                .Where(m => names.ContainsKey(m.PetId) && m.NextDueOn <= horizon)
                .Select(m => new CareDueEvent(
                    m.PetId,
                    Domain,
                    $"medication:{m.Id:N}",
                    "medication",
                    m.Name,
                    m.NextDueOn
                ))
        );
        return (events, names);
    }
}
