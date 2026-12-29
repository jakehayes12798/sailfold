namespace Sailfold.Lens.Vehicles;

/// <summary>Server-level guidance sent to AI clients. Guidance only: access is enforced by the node, not by this text.</summary>
public static class VehiclesInstructions
{
    /// <summary>The guidance text.</summary>
    public const string Text =
        "Vehicle tools (list_vehicles, get_vehicle_history, get_vehicle_due) hold the household's vehicles, odometer readings, service history and renewal dates. "
        + "Use them for any question about a car or other vehicle, its maintenance or its registration, inspection, insurance or warranty dates. "
        + "Report only what the tools return. A next-due service item on a schedule the household entered is its own schedule, not a manufacturer requirement: say which it is, "
        + "and never present an estimated reading or interval as confirmed. Do not ask for or repeat a VIN unless the person asks for it; only then call get_vehicle_vin. "
        + "On a renewal item, basis is manual or document and says how the date was recorded. "
        + "Sailfold does not collect location or driving behavior.";
}
