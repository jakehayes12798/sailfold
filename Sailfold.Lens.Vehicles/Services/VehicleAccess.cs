using Sailfold.Data;
using Sailfold.Lens.Vehicles.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Vehicles.Services;

/// <summary>A vehicle the caller may see, and whether they manage it (owner or the owner's active guardian).</summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="Caller">The calling person.</param>
/// <param name="Manages">True for the owner or their guardian; false for a listed driver.</param>
public sealed record VehicleAccessResult(Vehicle Vehicle, HouseholdCaller Caller, bool Manages)
{
    /// <summary>Gets the calling person's id.</summary>
    public Guid PersonId => Caller.PersonId!.Value;
}

/// <summary>
/// The single place vehicle authorization is decided (ADR-0006): the owner and the owner's active guardian manage a vehicle, a
/// listed driver may read it and add readings and service, and household membership alone gives nothing. Denials, and reads of
/// another person's vehicle, are written to <c>core.access_log</c>.
/// </summary>
/// <param name="coreFactory">The core context factory.</param>
public sealed class VehicleAccess(IDbContextFactory<CoreDbContext> coreFactory)
{
    /// <summary>The access-log domain.</summary>
    public const string Domain = "vehicles";

    private const string Unavailable =
        "No vehicle with that id or name is available to this login. Call list_vehicles and use one of its vehicleId values.";

    /// <summary>Returns the linked person for the current login.</summary>
    /// <returns>The caller, whose person id is set.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<HouseholdCaller> CallerAsync()
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return caller.PersonId is null
            ? throw new UnauthorizedAccessException(
                "This login is not linked to a person, so it has no vehicle records. Link the login to a household person and retry."
            )
            : caller;
    }

    /// <summary>Returns every vehicle the caller manages or drives.</summary>
    /// <param name="db">The vehicles context.</param>
    /// <param name="caller">The linked caller.</param>
    /// <returns>The accessible vehicles, by name.</returns>
    public async Task<List<VehicleAccessResult>> AccessibleAsync(
        VehiclesDbContext db,
        HouseholdCaller caller
    )
    {
        var me = caller.PersonId!.Value;
        await using var core = await coreFactory.CreateDbContextAsync();
        var managed = await HouseholdAccess
            .ActiveGuardianships(core)
            .Where(g => g.GuardianId == me)
            .Select(g => g.ChildId)
            .ToListAsync();
        managed.Add(me);
        var driven = await db
            .Drivers.Where(d => d.PersonId == me)
            .Select(d => d.VehicleId)
            .ToListAsync();
        var vehicles = await db
            .Vehicles.Where(v => managed.Contains(v.OwnerPersonId) || driven.Contains(v.Id))
            .OrderBy(v => v.Name)
            .ThenBy(v => v.Id)
            .ToListAsync();
        return vehicles
            .Select(v => new VehicleAccessResult(v, caller, managed.Contains(v.OwnerPersonId)))
            .ToList();
    }

    /// <summary>Finds one accessible vehicle by id or unique name.</summary>
    /// <param name="db">The vehicles context.</param>
    /// <param name="vehicle">The vehicle id or name.</param>
    /// <param name="tool">The tool, recorded in the access log.</param>
    /// <param name="requireManage">Whether only the owner or their guardian may proceed.</param>
    /// <returns>The vehicle and the caller's rights.</returns>
    /// <exception cref="ArgumentException">The name matches more than one accessible vehicle.</exception>
    /// <exception cref="UnauthorizedAccessException">The vehicle is not accessible, or needs manage rights the caller lacks.</exception>
    public async Task<VehicleAccessResult> ResolveAsync(
        VehiclesDbContext db,
        string vehicle,
        string tool,
        bool requireManage = false
    )
    {
        var caller = await CallerAsync();
        var visible = await AccessibleAsync(db, caller);
        var wanted = vehicle?.Trim() ?? "";
        var isId = Guid.TryParse(wanted, out var id);
        var matches = visible
            .Where(v =>
                isId ? v.Vehicle.Id == id : v.Vehicle.NameKey == Core.Text.NameKey.Normalize(wanted)
            )
            .ToList();
        if (matches.Count > 1)
            throw new ArgumentException(
                "More than one vehicle you can see has that name. Use the vehicleId from list_vehicles."
            );
        if (matches.Count == 0)
        {
            // A refused id is logged against its owner so they can see the attempt; the caller learns nothing about it.
            var owner = isId
                ? await db
                    .Vehicles.Where(v => v.Id == id)
                    .Select(v => (Guid?)v.OwnerPersonId)
                    .SingleOrDefaultAsync()
                : null;
            await LogAsync(caller, owner, tool, "denied", 0);
            throw new UnauthorizedAccessException(Unavailable);
        }
        var found = matches[0];
        if (requireManage && !found.Manages)
        {
            await LogAsync(caller, found.Vehicle.OwnerPersonId, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                "Only the vehicle's owner, or the owner's guardian, can do this. Ask the owner to make the change."
            );
        }
        return found;
    }

    /// <summary>Records a read of another person's vehicle. Reading your own is not logged.</summary>
    /// <param name="access">The resolved vehicle.</param>
    /// <param name="tool">The tool that read it.</param>
    /// <param name="count">How many records were returned.</param>
    /// <returns>A task that completes when any row is saved.</returns>
    public Task LogReadAsync(VehicleAccessResult access, string tool, int count) =>
        access.Vehicle.OwnerPersonId == access.Caller.PersonId
            ? Task.CompletedTask
            : LogAsync(access.Caller, access.Vehicle.OwnerPersonId, tool, "allowed", count);

    private async Task LogAsync(
        HouseholdCaller caller,
        Guid? owner,
        string tool,
        string outcome,
        int count
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        await HouseholdAccess.WriteAccessLogAsync(
            core,
            caller,
            owner,
            Domain,
            tool,
            outcome,
            count
        );
    }
}
