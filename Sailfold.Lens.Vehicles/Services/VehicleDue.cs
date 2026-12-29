using Sailfold.Lens.Vehicles.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Vehicles.Services;

/// <summary>The latest known odometer and where it came from.</summary>
/// <param name="Value">The reading.</param>
/// <param name="ReadOn">Its date.</param>
/// <param name="Confidence"><c>exact</c> or <c>estimated</c>.</param>
public sealed record CurrentOdometer(int Value, DateOnly ReadOn, string Confidence);

/// <summary>One renewal or scheduled service that is overdue, due soon or cannot be judged.</summary>
/// <param name="Type"><c>renewal</c> or <c>service</c>.</param>
/// <param name="Id">The renewal or service record id.</param>
/// <param name="Name">The renewal kind or service category.</param>
/// <param name="Status"><c>overdue</c>, <c>due_soon</c> or <c>odometer_unknown</c>.</param>
/// <param name="DueOn">The due date, when there is one.</param>
/// <param name="DueOdometer">The due odometer, when there is one.</param>
/// <param name="Basis">Where the date or schedule came from: <c>user_entered</c>, <c>manufacturer</c> or <c>source</c> for service; <c>manual</c> or <c>document</c> for a renewal.</param>
public sealed record DueItem(
    string Type,
    Guid Id,
    string Name,
    string Status,
    DateOnly? DueOn,
    int? DueOdometer,
    string Basis
);

/// <summary>Due and overdue rules.</summary>
internal static class VehicleDue
{
    // For these, unrelated jobs share a category, so only the same description replaces an earlier schedule.
    private static readonly string[] ByDescription =
    [
        "brakes",
        "filter",
        "fluid",
        "recall",
        "repair",
        "part",
        "other",
    ];

    /// <summary>
    /// The most recently dated odometer among readings and service visits (the higher one on the same day). Readings that a
    /// correction replaced and voided service records do not count.
    /// </summary>
    public static CurrentOdometer? Current(
        IEnumerable<OdometerReading> readings,
        IEnumerable<ServiceRecord> services
    ) =>
        readings
            .Where(r => r.SupersededAt is null)
            .Select(r => new CurrentOdometer(r.Value, r.ReadOn, r.Confidence))
            .Concat(
                services
                    .Where(s => s.VoidedAt is null && s.Odometer is not null)
                    .Select(s => new CurrentOdometer(s.Odometer!.Value, s.PerformedOn, "exact"))
            )
            .OrderByDescending(o => o.ReadOn)
            .ThenByDescending(o => o.Value)
            .FirstOrDefault();

    /// <summary>
    /// Lists open renewals and next-due service that is overdue or within the window. Only the newest service of a kind carries
    /// its schedule, so doing the work again clears the earlier reminder. A kind is the category, plus the description for
    /// categories that cover unrelated jobs.
    /// </summary>
    public static IReadOnlyList<DueItem> Items(
        IEnumerable<Renewal> renewals,
        IEnumerable<ServiceRecord> services,
        CurrentOdometer? odometer,
        DateOnly today,
        int days,
        int distance
    )
    {
        var horizon = today.AddDays(days);
        var items = new List<DueItem>();
        foreach (var r in renewals.Where(r => r.ClosedAt is null && r.DueOn <= horizon))
            items.Add(
                new(
                    "renewal",
                    r.Id,
                    r.Kind,
                    r.DueOn < today ? "overdue" : "due_soon",
                    r.DueOn,
                    null,
                    r.Source
                )
            );
        var latest = services
            .Where(s => s.VoidedAt is null)
            .GroupBy(s => (s.Category, ByDescription.Contains(s.Category) ? s.DescriptionKey : ""))
            .Select(g =>
                g.OrderByDescending(s => s.PerformedOn).ThenByDescending(s => s.RecordedAt).First()
            );
        foreach (var s in latest)
        {
            var overdue =
                s.NextDueOn < today
                || (odometer is not null && odometer.Value >= s.NextDueOdometer);
            var soon =
                s.NextDueOn <= horizon
                || (odometer is not null && s.NextDueOdometer - odometer.Value <= distance);
            var unknown = odometer is null && s.NextDueOdometer is not null;
            if (overdue || soon || unknown)
                items.Add(
                    new(
                        "service",
                        s.Id,
                        s.Category,
                        overdue ? "overdue"
                            : soon ? "due_soon"
                            : "odometer_unknown",
                        s.NextDueOn,
                        s.NextDueOdometer,
                        s.NextDueBasis!
                    )
                );
        }
        return items
            .OrderBy(i => i.Status != "overdue")
            .ThenBy(i => i.DueOn ?? DateOnly.MaxValue)
            .ToList();
    }

    /// <summary>Loads one vehicle's readings and service records.</summary>
    public static async Task<(List<OdometerReading>, List<ServiceRecord>)> LoadAsync(
        VehiclesDbContext db,
        Guid vehicleId
    ) =>
        (
            await db.OdometerReadings.Where(r => r.VehicleId == vehicleId).ToListAsync(),
            await db.ServiceRecords.Where(s => s.VehicleId == vehicleId).ToListAsync()
        );
}
