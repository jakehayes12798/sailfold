using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Wellness.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Wellness.Services;

/// <summary>A person whose usage the caller may see.</summary>
/// <param name="Id">The person.</param>
/// <param name="Name">Their display name.</param>
public sealed record UsagePerson(Guid Id, string Name);

/// <summary>A device and its collector status.</summary>
/// <param name="Id">The device id.</param>
/// <param name="Label">The label, if any.</param>
/// <param name="UsageAccess">The last reported Usage Access state.</param>
/// <param name="TimeZone">The last reported time zone.</param>
/// <param name="LastCollectedAt">The last collection.</param>
/// <param name="LastSyncedAt">The last accepted upload.</param>
/// <param name="Removed">Whether the device was removed and its usage deleted.</param>
/// <param name="FirstDay">The earliest stored day.</param>
/// <param name="LastDay">The latest stored day.</param>
public sealed record UsageDeviceStatus(
    Guid Id,
    string? Label,
    string UsageAccess,
    string TimeZone,
    DateTimeOffset LastCollectedAt,
    DateTimeOffset LastSyncedAt,
    bool Removed,
    DateOnly? FirstDay,
    DateOnly? LastDay
);

/// <summary>
/// Reads and deletes app usage. A person manages their own usage and an active guardian their ward's; nothing is shared by
/// household membership. Reads of someone else's usage, refusals and deletions are written to the access log.
/// </summary>
/// <param name="factory">Creates Wellness contexts.</param>
/// <param name="coreFactory">Creates core contexts.</param>
public sealed class UsageService(
    IDbContextFactory<WellnessDbContext> factory,
    IDbContextFactory<CoreDbContext> coreFactory
)
{
    /// <summary>The access-log domain.</summary>
    public const string Domain = "wellness";

    private const string NoAccess =
        "You do not have access to that person's app usage. You can see your own, and a child's as their guardian.";

    /// <summary>Resolves "me", null or a name to a person the caller may see, logging a refusal.</summary>
    /// <param name="person">The person asked for.</param>
    /// <param name="tool">The tool being called.</param>
    /// <returns>The person and the caller.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller may not see that person.</exception>
    public async Task<(UsagePerson Person, HouseholdCaller Caller)> ResolveAsync(
        string? person,
        string tool
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var wanted =
            string.IsNullOrWhiteSpace(person)
            || person.Trim().Equals("me", StringComparison.OrdinalIgnoreCase)
                ? null
                : person.Trim();
        if (caller.PersonId is not { } me)
        {
            await LogAsync(caller, null, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                "This login is not linked to a person, so it has no app usage. Ask the household administrator to link it."
            );
        }
        var people = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .Select(s => new UsagePerson(s.Id, s.DisplayName))
            .ToListAsync();
        var wards = await HouseholdAccess
            .ActiveGuardianships(core)
            .Where(g => g.GuardianId == me)
            .Select(g => g.ChildId)
            .ToListAsync();
        var managed = people.Where(p => p.Id == me || wards.Contains(p.Id)).ToList();
        var match = wanted is null
            ? managed.FirstOrDefault(p => p.Id == me)
            : HouseholdAccess.MatchByName(managed, p => p.Name, wanted);
        if (match is not null)
            return (match, caller);
        var target = wanted is null ? null : HouseholdAccess.MatchByName(people, p => p.Name, wanted);
        await LogAsync(caller, target?.Id, tool, "denied", 0);
        throw new UnauthorizedAccessException(NoAccess);
    }

    /// <summary>Lists a person's devices with their collector status.</summary>
    /// <param name="person">The person, from <see cref="ResolveAsync">ResolveAsync</see>.</param>
    /// <returns>The devices, most recently synced first.</returns>
    public async Task<IReadOnlyList<UsageDeviceStatus>> DevicesAsync(UsagePerson person)
    {
        await using var db = await factory.CreateDbContextAsync();
        var devices = await db
            .Devices.AsNoTracking()
            .Where(d => d.SubjectId == person.Id)
            .OrderByDescending(d => d.LastSyncedAt)
            .ToListAsync();
        var ranges = await db
            .Days.Where(d => d.SubjectId == person.Id)
            .GroupBy(d => d.DeviceId)
            .Select(g => new
            {
                g.Key,
                First = g.Min(d => d.Date),
                Last = g.Max(d => d.Date),
            })
            .ToDictionaryAsync(g => g.Key);
        return
        [
            .. devices.Select(d => new UsageDeviceStatus(
                d.Id,
                d.Label,
                d.Access,
                d.TimeZone,
                d.LastCollectedAt,
                d.LastSyncedAt,
                d.RemovedAt is not null,
                ranges.TryGetValue(d.Id, out var range) ? range.First : null,
                range?.Last
            )),
        ];
    }

    /// <summary>Reads a person's stored days in a date range, with their apps.</summary>
    /// <param name="person">The person, from <see cref="ResolveAsync">ResolveAsync</see>.</param>
    /// <param name="from">The first date, inclusive.</param>
    /// <param name="to">The last date, inclusive.</param>
    /// <param name="deviceId">One device, or null for every device.</param>
    /// <returns>The days, oldest first.</returns>
    /// <exception cref="ToolException">The device is not one of the person's.</exception>
    public async Task<IReadOnlyList<UsageDay>> DaysAsync(
        UsagePerson person,
        DateOnly from,
        DateOnly to,
        Guid? deviceId
    )
    {
        await using var db = await factory.CreateDbContextAsync();
        if (
            deviceId is { } id
            && !await db.Devices.AnyAsync(d => d.Id == id && d.SubjectId == person.Id)
        )
            throw new ToolException(
                "That device id is not one of this person's devices. Call list_usage_devices for their device ids."
            );
        return await db
            .Days.AsNoTracking()
            .Include(d => d.Apps)
            .Where(d => d.SubjectId == person.Id && d.Date >= from && d.Date <= to)
            .Where(d => deviceId == null || d.DeviceId == deviceId)
            .OrderBy(d => d.Date)
            .ThenBy(d => d.DeviceId)
            .ToListAsync();
    }

    /// <summary>Deletes a device's stored usage and disconnects it, keeping only that it was removed.</summary>
    /// <param name="deviceId">The device.</param>
    /// <param name="tool">The tool being called.</param>
    /// <returns>How many days were deleted.</returns>
    /// <exception cref="UnauthorizedAccessException">No such device is the caller's or their ward's.</exception>
    public async Task<int> DeleteDeviceAsync(Guid deviceId, string tool)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        await using var db = await factory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({deviceId.ToString()}, 0))"
        );
        var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == deviceId);
        if (
            device is null
            || caller.PersonId is not { } me
            || !await HouseholdAccess.CanManageAsync(core, me, device.SubjectId)
        )
        {
            await LogAsync(caller, device?.SubjectId, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                "No device with that id is yours or your child's. Call list_usage_devices for the device ids."
            );
        }
        // The database cascades a day's deletion to its apps.
        var days = await db.Days.Where(d => d.DeviceId == deviceId).ExecuteDeleteAsync();
        device.RemovedAt ??= DateTimeOffset.UtcNow;
        device.Label = null;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await LogAsync(caller, device.SubjectId, tool, "deleted", days);
        return days;
    }

    /// <summary>Records a read of someone else's usage. Reading your own is not logged.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="subjectId">Whose usage was read.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="count">How many days or devices were returned.</param>
    /// <returns>A task that completes when the row is saved.</returns>
    public Task LogReadAsync(HouseholdCaller caller, Guid subjectId, string tool, int count) =>
        caller.PersonId == subjectId
            ? Task.CompletedTask
            : LogAsync(caller, subjectId, tool, "allowed", count);

    private async Task LogAsync(
        HouseholdCaller caller,
        Guid? subjectId,
        string tool,
        string outcome,
        int count
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        await HouseholdAccess.WriteAccessLogAsync(core, caller, subjectId, Domain, tool, outcome, count);
    }
}
