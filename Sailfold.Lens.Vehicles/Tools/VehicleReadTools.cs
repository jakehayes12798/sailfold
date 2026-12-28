using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Vehicles.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Vehicles.Tools;

/// <summary>Read tools for the Vehicles Lens.</summary>
/// <param name="dbFactory">The vehicles context factory.</param>
/// <param name="coreFactory">The core context factory, for people's names.</param>
/// <param name="access">The vehicle access policy.</param>
/// <param name="files">The codec that opens the protected VIN.</param>
/// <param name="time">The clock.</param>
[McpServerToolType]
public sealed class VehicleReadTools(
    IDbContextFactory<VehiclesDbContext> dbFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    VehicleAccess access,
    DocumentFiles files,
    TimeProvider time
)
{
    private const string ListTool = "list_vehicles";
    private const string HistoryTool = "get_vehicle_history";
    private const string DueTool = "get_vehicle_due";
    private const string VinTool = "get_vehicle_vin";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    /// <summary>Lists the vehicles the caller owns, manages or drives.</summary>
    /// <returns>Vehicles with owner, drivers and latest odometer; never the VIN.</returns>
    [
        McpServerTool(Name = ListTool, ReadOnly = true),
        Description(
            "List the household vehicles the signed-in person owns, manages for a child, or drives, with owner, drivers and latest odometer. VINs are not included."
        )
    ]
    public Task<string> ListAsync() => ToolErrors.RunAsync(ListTool, async () =>
        {
            var caller = await access.CallerAsync();
            await using var db = await dbFactory.CreateDbContextAsync();
            await using var core = await coreFactory.CreateDbContextAsync();
            var names = await core
                .DataSubjects.Where(s => s.Kind == DataSubjectKind.Person)
                .ToDictionaryAsync(s => s.Id, s => s.DisplayName);
            var vehicles = new List<object>();
            foreach (var found in await access.AccessibleAsync(db, caller))
            {
                var v = found.Vehicle;
                var drivers = await db.Drivers.Where(d => d.VehicleId == v.Id).ToListAsync();
                var (readings, services) = await VehicleDue.LoadAsync(db, v.Id);
                vehicles.Add(
                    new
                    {
                        vehicleId = v.Id,
                        v.Name,
                        v.Make,
                        v.Model,
                        v.ModelYear,
                        v.DistanceUnit,
                        owner = names[v.OwnerPersonId],
                        drivers = drivers.Select(d => names[d.PersonId]).Order().ToList(),
                        canManage = found.Manages,
                        hasVin = v.ProtectedVin is not null,
                        odometer = VehicleDue.Current(readings, services),
                    }
                );
                await access.LogReadAsync(found, ListTool, 1);
            }
            return JsonSerializer.Serialize(new { vehicles }, Json);
        });

    /// <summary>Returns one vehicle's odometer, service and renewal history and yearly costs.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <returns>The history, including corrected and voided entries so changes stay visible.</returns>
    [
        McpServerTool(Name = HistoryTool, ReadOnly = true),
        Description(
            "Get one vehicle's odometer readings (including corrected ones), service and repair records, renewal dates and total recorded service cost per year and currency. vehicle is a vehicleId or name from list_vehicles."
        )
    ]
    public Task<string> HistoryAsync(string vehicle) => ToolErrors.RunAsync(HistoryTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, HistoryTool);
            var v = found.Vehicle;
            var (readings, services) = await VehicleDue.LoadAsync(db, v.Id);
            var renewals = await db
                .Renewals.Where(r => r.VehicleId == v.Id)
                .OrderByDescending(r => r.DueOn)
                .ToListAsync();
            var costs = services
                .Where(s => s.VoidedAt is null && s.Cost is not null)
                .GroupBy(s => new { s.PerformedOn.Year, s.Currency })
                .OrderByDescending(g => g.Key.Year)
                .Select(g => new
                {
                    year = g.Key.Year,
                    currency = g.Key.Currency,
                    total = g.Sum(s => s.Cost!.Value),
                })
                .ToList();
            await access.LogReadAsync(
                found,
                HistoryTool,
                readings.Count + services.Count + renewals.Count
            );
            return JsonSerializer.Serialize(
                new
                {
                    vehicleId = v.Id,
                    v.Name,
                    v.DistanceUnit,
                    odometer = readings
                        .OrderByDescending(r => r.ReadOn)
                        .ThenByDescending(r => r.RecordedAt)
                        .Select(r => new
                        {
                            readingId = r.Id,
                            r.ReadOn,
                            r.Value,
                            r.Source,
                            r.Confidence,
                            r.RecordedAt,
                            r.CorrectsId,
                            r.CorrectionReason,
                            corrected = r.SupersededAt is not null,
                        }),
                    services = services
                        .OrderByDescending(s => s.PerformedOn)
                        .ThenByDescending(s => s.RecordedAt)
                        .Select(s => new
                        {
                            serviceId = s.Id,
                            s.Category,
                            s.Description,
                            s.PerformedOn,
                            s.Odometer,
                            s.Cost,
                            s.Currency,
                            s.Vendor,
                            s.Source,
                            s.NextDueOn,
                            s.NextDueOdometer,
                            s.NextDueBasis,
                            voided = s.VoidedAt is not null,
                            s.VoidReason,
                        }),
                    renewals = renewals.Select(r => new
                    {
                        renewalId = r.Id,
                        r.Kind,
                        r.DueOn,
                        r.Source,
                        r.Note,
                        status = r.ClosedAs ?? "open",
                    }),
                    costs,
                },
                Json
            );
        });

    /// <summary>Lists overdue and upcoming renewals and scheduled service.</summary>
    /// <param name="vehicle">Vehicle id or name, or null for every accessible vehicle.</param>
    /// <param name="days">How far ahead to look by date.</param>
    /// <param name="distance">How far ahead to look by odometer.</param>
    /// <returns>Per vehicle, the items that are due.</returns>
    [
        McpServerTool(Name = DueTool, ReadOnly = true),
        Description(
            "List vehicle renewals and scheduled service that are overdue or due within the next days (default 30) or distance units (default 500), for one vehicle or all. basis says whether a service schedule was user_entered, from the manufacturer or from another source. odometer_unknown means a distance schedule cannot be judged until a reading is recorded."
        )
    ]
    public Task<string> DueAsync(string? vehicle = null, int days = 30, int distance = 500) =>
        ToolErrors.RunAsync(DueTool, async () =>
        {
            if (days is < 0 or > 3650)
                throw new ArgumentException($"days {days} must be between 0 and 3650. Choose a smaller date window and retry.");
            VehicleInput.Distance(distance, nameof(distance));
            await using var db = await dbFactory.CreateDbContextAsync();
            var targets = string.IsNullOrWhiteSpace(vehicle)
                ? await access.AccessibleAsync(db, await access.CallerAsync())
                : [await access.ResolveAsync(db, vehicle, DueTool)];
            var result = new List<object>();
            foreach (var found in targets)
            {
                var v = found.Vehicle;
                var (readings, services) = await VehicleDue.LoadAsync(db, v.Id);
                var renewals = await db.Renewals.Where(r => r.VehicleId == v.Id).ToListAsync();
                var odometer = VehicleDue.Current(readings, services);
                var items = VehicleDue.Items(renewals, services, odometer, Today, days, distance);
                result.Add(
                    new
                    {
                        vehicleId = v.Id,
                        v.Name,
                        v.DistanceUnit,
                        odometer,
                        items,
                    }
                );
                await access.LogReadAsync(found, DueTool, items.Count);
            }
            return JsonSerializer.Serialize(new { asOf = Today, vehicles = result }, Json);
        });

    /// <summary>Reveals a stored VIN to the owner or their guardian.</summary>
    /// <param name="vehicle">Vehicle id or name.</param>
    /// <returns>The VIN.</returns>
    [
        McpServerTool(Name = VinTool, ReadOnly = true),
        Description(
            "Reveal one vehicle's VIN to its owner or the owner's guardian. Call only when the person asks for the VIN: the value is sent to the AI service."
        )
    ]
    public Task<string> VinAsync(string vehicle) => ToolErrors.RunAsync(VinTool, async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var found = await access.ResolveAsync(db, vehicle, VinTool, requireManage: true);
            var v = found.Vehicle;
            if (v.ProtectedVin is null)
                throw new ToolException(
                    "No VIN is stored for this vehicle. Save one with set_vehicle_vin."
                );
            var vin = files.OpenField(v.ProtectedVin, v.Id);
            await access.LogReadAsync(found, VinTool, 1);
            return JsonSerializer.Serialize(new { vehicleId = v.Id, vin }, Json);
        });
}
