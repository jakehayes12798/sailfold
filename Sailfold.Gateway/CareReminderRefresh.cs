using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Gateway;

/// <summary>
/// Stores and refreshes the care reminders of every Health and Pets record that is due, so that the Activity feed and
/// push delivery do not depend on a member who may write having listed them. Read tools stay write-free for others.
/// </summary>
internal sealed class CareReminderRefresh(
    IDbContextFactory<HealthDbContext> healthFactory,
    IDbContextFactory<PetsDbContext> petsFactory,
    CareReminderService reminders,
    HealthSyncGate gate,
    TimeProvider time,
    ILogger<CareReminderRefresh> logger
)
{
    /// <summary>Creates missing reminders and updates changed ones. One unusable record does not stop the rest.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the pass is done.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await using (var pets = await petsFactory.CreateDbContextAsync(cancellationToken))
        {
            var (events, _) = await PetReminderSources.ReadAsync(
                pets,
                DateOnly.FromDateTime(time.GetLocalNow().DateTime),
                PetReminderSources.DefaultLookAheadDays,
                cancellationToken
            );
            await StoreAsync(events, cancellationToken);
        }

        // Health data deletion holds the same gate, so this pass cannot put back a reminder of a record being deleted.
        using var held = await gate.TryEnterAsync(TimeSpan.FromSeconds(5));
        if (held is null)
        {
            logger.LogInformation(
                "Health reminders were not refreshed because a health sync or deletion is running. The next pass retries."
            );
            return;
        }
        await using var health = await healthFactory.CreateDbContextAsync(cancellationToken);
        foreach (var subject in await HealthReminderSources.SubjectsAsync(health, cancellationToken))
        {
            try
            {
                await StoreAsync(
                    await HealthReminderSources.DueEventsAsync(health, subject, cancellationToken),
                    cancellationToken
                );
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(
                    ex,
                    "Health reminders of subject {SubjectId} could not be read from their records. Check that subject's vaccine, medication and lab-order records; the next pass retries.",
                    subject
                );
            }
        }
    }

    private async Task StoreAsync(IReadOnlyList<CareDueEvent> events, CancellationToken cancellationToken)
    {
        foreach (var dueEvent in events)
        {
            try
            {
                await reminders.EnsureAsync(dueEvent, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // The item name and source key are health or pet data, so only the subject is logged.
                logger.LogError(
                    ex,
                    "A {Domain} reminder of subject {SubjectId} could not be stored. Check that record's name and identifier lengths and the database connection; the next pass retries.",
                    dueEvent.Domain,
                    dueEvent.SubjectId
                );
            }
        }
    }
}
