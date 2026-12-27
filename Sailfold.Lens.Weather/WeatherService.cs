using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Weather;

/// <summary>A named location as a caller sees it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Latitude">The stored, rounded latitude.</param>
/// <param name="Longitude">The stored, rounded longitude.</param>
/// <param name="Shared">Whether the household shares it.</param>
/// <param name="Yours">Whether the caller added it.</param>
public sealed record LocationSummary(
    string Name,
    double Latitude,
    double Longitude,
    bool Shared,
    bool Yours
);

/// <summary>Where an answer came from and how current it is.</summary>
/// <param name="Location">The location name.</param>
/// <param name="Source">The provider.</param>
/// <param name="Kind">What sort of information this is.</param>
/// <param name="TimeZone">The location's time zone; null when unknown, in which case times keep the provider's offsets.</param>
/// <param name="LastUpdated">When the provider last updated the data, in the location's time zone; null when it did not say.</param>
/// <param name="RetrievedAt">When it was fetched from the provider, in the location's time zone.</param>
/// <param name="Stale">Whether it may be out of date.</param>
/// <param name="StaleReason">Why, when <paramref name="Stale">Stale</paramref> is true.</param>
public sealed record WeatherProvenance(
    string Location,
    string Source,
    string Kind,
    string? TimeZone,
    DateTimeOffset? LastUpdated,
    DateTimeOffset RetrievedAt,
    bool Stale,
    string? StaleReason
);

/// <summary>A forecast answer.</summary>
/// <param name="About">Source and freshness.</param>
/// <param name="Periods">The periods that have not ended.</param>
/// <param name="Note">What the reader must keep in mind.</param>
public sealed record ForecastReport(
    WeatherProvenance About,
    IReadOnlyList<ForecastPeriod> Periods,
    string Note
);

/// <summary>An alerts answer.</summary>
/// <param name="About">Source and freshness.</param>
/// <param name="Alerts">The alerts that have not expired.</param>
/// <param name="Note">What an empty or old answer does and does not mean.</param>
public sealed record AlertReport(
    WeatherProvenance About,
    IReadOnlyList<WeatherAlert> Alerts,
    string Note
);

/// <summary>
/// Named locations and the weather for them. A personal location is its owner's alone. A shared location can be used by every
/// linked person in the household and added or removed only by an adult. Changes, refusals and uses of another person's shared
/// location go to the access log, without names or coordinates. Provider answers are kept in memory only.
/// </summary>
/// <param name="coreFactory">The household-scoped database.</param>
/// <param name="nws">The National Weather Service.</param>
/// <param name="clock">The clock.</param>
public sealed partial class WeatherService(
    IDbContextFactory<CoreDbContext> coreFactory,
    NwsClient nws,
    TimeProvider clock
)
{
    /// <summary>The access log domain.</summary>
    public const string Domain = "weather";

    /// <summary>The most locations one person can add.</summary>
    public const int MaxLocations = 20;

    /// <summary>The source named in every answer.</summary>
    public const string Source = "US National Weather Service (api.weather.gov)";

    /// <summary>How long a fetched forecast is reused.</summary>
    public static readonly TimeSpan ForecastReuse = TimeSpan.FromMinutes(30);

    /// <summary>How long fetched alerts are reused.</summary>
    public static readonly TimeSpan AlertReuse = TimeSpan.FromMinutes(2);

    /// <summary>A forecast the provider updated longer ago than this is marked stale.</summary>
    public static readonly TimeSpan ForecastStaleAfter = TimeSpan.FromHours(12);

    /// <summary>The oldest saved forecast shown when the provider cannot be reached.</summary>
    public static readonly TimeSpan ForecastFallback = TimeSpan.FromHours(24);

    /// <summary>The oldest saved alerts shown when the provider cannot be reached.</summary>
    public static readonly TimeSpan AlertFallback = TimeSpan.FromHours(6);

    private static readonly TimeSpan PointReuse = TimeSpan.FromHours(24);

    private const string NotFound =
        "No location with that name is available to you. Next step: call list_weather_locations, or add one with add_weather_location.";

    private sealed record Saved<T>(T Value, DateTimeOffset At);

    private readonly ConcurrentDictionary<(double, double), Saved<NwsPoint>> _points = new();
    private readonly ConcurrentDictionary<(double, double), Saved<NwsForecast>> _forecasts = new();
    private readonly ConcurrentDictionary<(double, double), Saved<NwsAlerts>> _alerts = new();

    /// <summary>Lists the locations the caller may use.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The locations, the caller's own first.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<IReadOnlyList<LocationSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, _) = await CallerAsync(core);
        return
        [
            .. (await Visible(core, me).ToListAsync(ct))
                .OrderByDescending(l => l.OwnerPersonId == me)
                .ThenBy(l => l.Name, StringComparer.Ordinal)
                .Select(l => Summary(l, me)),
        ];
    }

    /// <summary>Adds a named location. Adding the same one again changes nothing.</summary>
    /// <param name="name">A short name, such as "home".</param>
    /// <param name="latitude">Degrees north; rounded to three decimals (about 100 metres).</param>
    /// <param name="longitude">Degrees east; rounded to three decimals.</param>
    /// <param name="shared">Whether the whole household may use it.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The stored location.</returns>
    /// <exception cref="ToolException">A bad name or coordinate, a name already in use, or too many locations.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked, or a child tried to share.</exception>
    public async Task<LocationSummary> AddAsync(
        string? name,
        double latitude,
        double longitude,
        bool shared = false,
        CancellationToken ct = default
    )
    {
        var wanted = name?.Trim().ToLowerInvariant() ?? "";
        if (!NamePattern().IsMatch(wanted))
            throw new ToolException(
                "A location needs a short name of 1 to 40 letters, digits, spaces, apostrophes or hyphens, starting with a letter or digit, such as 'home' or 'work'. Retry with such a name."
            );
        // The negated range test also rejects NaN.
        if (!(latitude is >= -90 and <= 90))
            throw new ToolException(
                "The latitude is not between -90 and 90 degrees. Retry with decimal degrees, north positive."
            );
        if (!(longitude is >= -180 and <= 180))
            throw new ToolException(
                "The longitude is not between -180 and 180 degrees. Retry with decimal degrees, east positive (US longitudes are negative)."
            );
        latitude = Math.Round(latitude, 3);
        longitude = Math.Round(longitude, 3);

        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, caller) = await CallerAsync(core);
        if (shared && !await HouseholdAccess.IsAdultAsync(core, me, ct))
        {
            await LogAsync(core, caller, null, "add_weather_location", "denied", 0);
            throw new UnauthorizedAccessException(
                "Only an adult can add a shared location. Add it as a personal one instead."
            );
        }
        var clash = await Visible(core, me).Where(l => l.Name == wanted).ToListAsync(ct);
        var same = clash.FirstOrDefault(l =>
            l.IsShared == shared && l.Latitude == latitude && l.Longitude == longitude
        );
        if (same is not null)
            return Summary(same, me);
        if (clash.Count > 0)
            throw new ToolException(
                $"A location named '{wanted}' already exists. Next step: choose another name, or remove that one with remove_weather_location and add it again."
            );
        if (await core.NamedLocations.CountAsync(l => l.OwnerPersonId == me, ct) >= MaxLocations)
            throw new ToolException(
                $"You already have {MaxLocations} locations, the most one person can add. Next step: remove one with remove_weather_location."
            );
        var location = new NamedLocation
        {
            HouseholdId = await core.Households.Select(h => h.Id).FirstAsync(ct),
            OwnerPersonId = me,
            Name = wanted,
            Latitude = latitude,
            Longitude = longitude,
            IsShared = shared,
            CreatedAt = clock.GetUtcNow(),
        };
        core.NamedLocations.Add(location);
        try
        {
            await core.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            throw new ToolException(
                $"The location '{wanted}' could not be saved, probably because that name was added at the same moment. Next step: call list_weather_locations and retry with another name if needed.",
                ex
            );
        }
        await LogAsync(core, caller, me, "add_weather_location", "allowed", 1);
        return Summary(location, me);
    }

    /// <summary>Removes a location and the weather held for it.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The removed name.</returns>
    /// <exception cref="ToolException">No name was given.</exception>
    /// <exception cref="UnauthorizedAccessException">No such location, or the caller may not remove it.</exception>
    public async Task<string> RemoveAsync(string? name, CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (location, me, caller) = await ResolveAsync(core, name, "remove_weather_location", ct);
        if (location.IsShared && !await HouseholdAccess.IsAdultAsync(core, me, ct))
        {
            await LogAsync(
                core,
                caller,
                location.OwnerPersonId,
                "remove_weather_location",
                "denied",
                0
            );
            throw new UnauthorizedAccessException("Only an adult can remove a shared location.");
        }
        core.NamedLocations.Remove(location);
        await core.SaveChangesAsync(ct);
        var key = (location.Latitude, location.Longitude);
        _points.TryRemove(key, out _);
        _forecasts.TryRemove(key, out _);
        _alerts.TryRemove(key, out _);
        await LogAsync(
            core,
            caller,
            location.OwnerPersonId,
            "remove_weather_location",
            "allowed",
            1
        );
        return location.Name;
    }

    /// <summary>Gets the forecast for a location.</summary>
    /// <param name="name">The location name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The forecast with its source and freshness.</returns>
    /// <exception cref="ToolException">The provider cannot answer and nothing recent enough is saved.</exception>
    /// <exception cref="UnauthorizedAccessException">No such location for this caller.</exception>
    public async Task<ForecastReport> ForecastAsync(string? name, CancellationToken ct = default)
    {
        var location = await ForReadingAsync(name, "get_weather_forecast", ct);
        var key = (location.Latitude, location.Longitude);
        NwsPoint? point = null;
        var (saved, failure) = await FetchAsync(
            _forecasts,
            key,
            ForecastReuse,
            ForecastFallback,
            async () =>
            {
                point = await PointAsync(location, ct);
                return await nws.ForecastAsync(point.ForecastUrl, ct);
            }
        );
        var now = clock.GetUtcNow();
        var zone = Zone(point?.TimeZone ?? Known(key)?.TimeZone);
        var periods = saved
            .Value.Periods.Where(p => p.End > now)
            .Select(p => p with { Start = Local(p.Start, zone), End = Local(p.End, zone) })
            .ToList();
        if (periods.Count == 0)
            throw new WeatherUnavailableException(
                $"Every period of the newest forecast for '{location.Name}' has already ended{(failure is null ? "" : $" and a new one could not be fetched: {failure}")}. Next step: try again later, or check weather.gov directly."
            );
        var reason =
            failure is not null
                ? $"A new forecast could not be fetched, so this is the saved one. {failure}"
            : saved.Value.Updated is not { } updated
                ? "The provider did not say when this forecast was last updated."
            : now - updated > ForecastStaleAfter
                ? $"The provider has not updated this forecast in over {ForecastStaleAfter.TotalHours.ToString(CultureInfo.InvariantCulture)} hours."
            : null;
        return new ForecastReport(
            About(location, "provider forecast", zone, saved.Value.Updated, saved.At, reason),
            periods,
            "A forecast is an estimate, not a guarantee. Official alerts are separate: see get_weather_alerts."
        );
    }

    /// <summary>Gets the active official alerts for a location.</summary>
    /// <param name="name">The location name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The alerts with their source and freshness.</returns>
    /// <exception cref="ToolException">The provider cannot answer and nothing recent enough is saved.</exception>
    /// <exception cref="UnauthorizedAccessException">No such location for this caller.</exception>
    public async Task<AlertReport> AlertsAsync(string? name, CancellationToken ct = default)
    {
        var location = await ForReadingAsync(name, "get_weather_alerts", ct);
        var key = (location.Latitude, location.Longitude);
        var (saved, failure) = await FetchAsync(_alerts, key, AlertReuse, AlertFallback, () =>
            nws.AlertsAsync(location.Latitude, location.Longitude, ct)
        );
        TimeZoneInfo? zone;
        try
        {
            zone = Zone((await PointAsync(location, ct)).TimeZone);
        }
        catch (ToolException)
        {
            // Alerts matter more than their display zone: they keep the provider's own offsets.
            zone = Zone(Known(key)?.TimeZone);
        }
        var now = clock.GetUtcNow();
        DateTimeOffset? At(DateTimeOffset? time) => time is { } t ? Local(t, zone) : null;
        var alerts = saved
            .Value.Alerts.Where(a => (a.Ends ?? a.Expires) is not { } end || end > now)
            .Select(a =>
                a with
                {
                    Sent = At(a.Sent),
                    Effective = At(a.Effective),
                    Onset = At(a.Onset),
                    Expires = At(a.Expires),
                    Ends = At(a.Ends),
                }
            )
            .ToList();
        var reason = failure is null
            ? null
            : $"Alerts could not be checked just now, so this is the last successful check. {failure}";
        var note =
            reason is not null
                ? "This may be missing newer alerts. Do NOT assume there are no others: check weather.gov or local emergency sources."
            : alerts.Count == 0
                ? "The provider reported no active alerts for this point at the retrieval time. That is not a guarantee of safety."
            : "These are official alerts. Follow their instructions and local officials over any summary.";
        return new AlertReport(
            About(location, "official alert", zone, saved.Value.Updated, saved.At, reason),
            alerts,
            note
        );
    }

    private WeatherProvenance About(
        NamedLocation location,
        string kind,
        TimeZoneInfo? zone,
        DateTimeOffset? updated,
        DateTimeOffset retrieved,
        string? staleReason
    ) =>
        new(
            location.Name,
            Source,
            kind,
            zone?.Id,
            updated is { } u ? Local(u, zone) : null,
            Local(retrieved, zone),
            staleReason is not null,
            staleReason
        );

    private async Task<(Saved<T> Saved, string? Failure)> FetchAsync<T>(
        ConcurrentDictionary<(double, double), Saved<T>> cache,
        (double, double) key,
        TimeSpan reuse,
        TimeSpan fallback,
        Func<Task<T>> fetch
    )
    {
        var now = clock.GetUtcNow();
        cache.TryGetValue(key, out var saved);
        if (saved is not null && now - saved.At < reuse)
            return (saved, null);
        try
        {
            var fresh = new Saved<T>(await fetch(), clock.GetUtcNow());
            cache[key] = fresh;
            return (fresh, null);
        }
        catch (WeatherUnavailableException ex)
            when (saved is not null && now - saved.At <= fallback)
        {
            return (saved, ex.Message);
        }
    }

    private NwsPoint? Known((double, double) key) =>
        _points.TryGetValue(key, out var saved) ? saved.Value : null;

    private async Task<NwsPoint> PointAsync(NamedLocation location, CancellationToken ct)
    {
        var (saved, _) = await FetchAsync(
            _points,
            (location.Latitude, location.Longitude),
            PointReuse,
            TimeSpan.MaxValue,
            () => nws.PointAsync(location.Latitude, location.Longitude, ct)
        );
        return saved.Value;
    }

    private static TimeZoneInfo? Zone(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;

    private static DateTimeOffset Local(DateTimeOffset time, TimeZoneInfo? zone) =>
        zone is null ? time : TimeZoneInfo.ConvertTime(time, zone);

    private async Task<NamedLocation> ForReadingAsync(
        string? name,
        string tool,
        CancellationToken ct
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (location, me, caller) = await ResolveAsync(core, name, tool, ct);
        if (location.OwnerPersonId != me)
            await LogAsync(core, caller, location.OwnerPersonId, tool, "allowed", 1);
        return location;
    }

    private static async Task<(
        NamedLocation Location,
        Guid Me,
        HouseholdCaller Caller
    )> ResolveAsync(CoreDbContext core, string? name, string tool, CancellationToken ct)
    {
        var wanted = name?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(wanted))
            throw new ToolException(
                "No location was named. Next step: call list_weather_locations and retry with one of those names."
            );
        var (me, caller) = await CallerAsync(core);
        // The caller's own location wins over a shared one of the same name.
        var match = (await Visible(core, me).Where(l => l.Name == wanted).ToListAsync(ct))
            .OrderByDescending(l => l.OwnerPersonId == me)
            .FirstOrDefault();
        if (match is null)
        {
            await LogAsync(core, caller, null, tool, "denied", 0);
            throw new UnauthorizedAccessException(NotFound);
        }
        return (match, me, caller);
    }

    private static IQueryable<NamedLocation> Visible(CoreDbContext core, Guid me) =>
        core.NamedLocations.Where(l => l.OwnerPersonId == me || l.IsShared);

    private static async Task<(Guid Me, HouseholdCaller Caller)> CallerAsync(CoreDbContext core)
    {
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return caller.PersonId is { } me
            ? (me, caller)
            : throw new UnauthorizedAccessException(
                "This login is not linked to a person, so it has no locations. Next step: the household administrator must link this login to a person."
            );
    }

    private static LocationSummary Summary(NamedLocation l, Guid me) =>
        new(l.Name, l.Latitude, l.Longitude, l.IsShared, l.OwnerPersonId == me);

    private static Task LogAsync(
        CoreDbContext core,
        HouseholdCaller caller,
        Guid? subject,
        string tool,
        string outcome,
        int count
    ) => HouseholdAccess.WriteAccessLogAsync(core, caller, subject, Domain, tool, outcome, count);

    [GeneratedRegex(@"\A[\p{L}\p{Nd}][\p{L}\p{Nd} '-]{0,39}\z")]
    private static partial Regex NamePattern();
}
