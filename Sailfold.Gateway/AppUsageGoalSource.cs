using Sailfold.Lens.Goals;
using Sailfold.Lens.Wellness.Services;

namespace Sailfold.Gateway;

/// <summary>
/// Lets the Goals Lens read measured app use from the Digital Wellness Lens, under that Lens's access rules and access log, so
/// neither Lens depends on the other.
/// </summary>
/// <param name="usage">The stored app usage.</param>
public sealed class AppUsageGoalSource(UsageService usage) : IGoalActivitySource
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<GoalActivityDay>> AppDaysAsync(
        string person,
        string app,
        DateOnly from,
        DateOnly to,
        string tool
    )
    {
        var (who, caller) = await usage.ResolveAsync(person, tool);
        var days = await usage.DaysAsync(who, from, to, null);
        var found = days.GroupBy(d => d.Date)
            // A day any device has not finished reporting could still grow, so it is not suggested yet.
            .Where(day => day.All(d => d.Complete))
            .Select(day => new
            {
                day.Key,
                Devices = day.Where(d => d.Apps.Any(a => a.Package == app)).ToList(),
            })
            .Where(day => day.Devices.Count > 0)
            .Select(day => new GoalActivityDay(
                day.Key,
                day.Devices.Sum(d => d.Apps.Where(a => a.Package == app).Sum(a => a.Seconds)),
                day.Devices.Count,
                day.Devices.Select(d => d.TimeZone).Distinct().ToList()
            ))
            .OrderBy(d => d.Date)
            .ToList();
        await usage.LogReadAsync(caller, who.Id, tool, found.Count);
        return found;
    }
}
