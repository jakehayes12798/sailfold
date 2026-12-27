namespace Sailfold.Lens.Goals;

/// <summary>One finished day of measured activity that a goal may be compared with.</summary>
/// <param name="Date">The day, in the time zone of the device that measured it.</param>
/// <param name="Seconds">How long the activity lasted, summed over the person's devices.</param>
/// <param name="Devices">How many devices reported it.</param>
/// <param name="TimeZones">The device time zones that decided the day.</param>
public sealed record GoalActivityDay(
    DateOnly Date,
    int Seconds,
    int Devices,
    IReadOnlyList<string> TimeZones
);

/// <summary>Measured activity that can suggest check-ins. The host implements it over a Lens that holds such data.</summary>
public interface IGoalActivitySource
{
    /// <summary>Reads the finished days on which a person used one app, applying that data's own access rules.</summary>
    /// <param name="person">The person's display name.</param>
    /// <param name="app">The app's package name.</param>
    /// <param name="from">The first day, inclusive.</param>
    /// <param name="to">The last day, inclusive.</param>
    /// <param name="tool">The tool being called, for the access log.</param>
    /// <returns>Days with measured use, oldest first. Days still in progress are left out.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller may not read that person's activity.</exception>
    Task<IReadOnlyList<GoalActivityDay>> AppDaysAsync(
        string person,
        string app,
        DateOnly from,
        DateOnly to,
        string tool
    );
}

/// <summary>A check-in the person could record. Nothing is stored until they accept it.</summary>
/// <param name="Date">The day.</param>
/// <param name="Amount">The measured amount in the goal's unit, rounded down.</param>
/// <param name="Unit">The goal's unit.</param>
/// <param name="Evidence">Where it came from.</param>
/// <param name="Devices">How many devices reported it.</param>
/// <param name="TimeZones">The device time zones that decided the day.</param>
/// <param name="AlreadyRecorded">What is already checked in for that day, or null when nothing is.</param>
public sealed record GoalSuggestion(
    DateOnly Date,
    decimal Amount,
    string Unit,
    string Evidence,
    int Devices,
    IReadOnlyList<string> TimeZones,
    decimal? AlreadyRecorded
);
