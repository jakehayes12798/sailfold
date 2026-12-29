namespace Sailfold.Core;

/// <summary>
/// The one way to decide which calendar day it is for the household. The household's day is the day in the clock's local time
/// zone, which for <see cref="TimeProvider.System">TimeProvider.System</see> is the time zone of the host computer. Every rule
/// about what is due, overdue, expired or in effect "today" reads it here, so the Lenses agree around midnight and tests can
/// set both the instant and the zone. A missing clock means the system clock.
/// </summary>
public static class HouseholdClock
{
    /// <summary>Today's date for the household.</summary>
    /// <param name="clock">The injected clock, or null for the system clock.</param>
    /// <returns>The current date in the clock's local time zone.</returns>
    public static DateOnly Today(this TimeProvider? clock) =>
        clock.DateOf((clock ?? TimeProvider.System).GetUtcNow());

    /// <summary>The household's date at an instant.</summary>
    /// <param name="clock">The injected clock, or null for the system clock.</param>
    /// <param name="instant">The instant to place on the calendar.</param>
    /// <returns>The date of the instant in the clock's local time zone.</returns>
    public static DateOnly DateOf(this TimeProvider? clock, DateTimeOffset instant) =>
        DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(instant, (clock ?? TimeProvider.System).LocalTimeZone).DateTime
        );
}
