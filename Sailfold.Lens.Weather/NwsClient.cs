using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Sailfold.Core.Tools;

namespace Sailfold.Lens.Weather;

/// <summary>The National Weather Service did not give a usable answer. The message is safe to show and holds no coordinates.</summary>
/// <param name="message">What failed, the cause and the next step.</param>
/// <param name="inner">The underlying exception.</param>
public sealed class WeatherUnavailableException(string message, Exception? inner = null)
    : ToolException(message, inner);

/// <summary>What the provider says about a point.</summary>
/// <param name="ForecastUrl">Where the point's forecast is.</param>
/// <param name="TimeZone">The point's IANA time zone, when given.</param>
public sealed record NwsPoint(Uri ForecastUrl, string? TimeZone);

/// <summary>One forecast period, as the provider sent it.</summary>
public sealed record ForecastPeriod(
    string Name,
    DateTimeOffset Start,
    DateTimeOffset End,
    int? Temperature,
    string? TemperatureUnit,
    int? PrecipitationChancePercent,
    string? WindSpeed,
    string? WindDirection,
    string? Summary,
    string? Details
);

/// <summary>A forecast.</summary>
/// <param name="Updated">When the provider last updated the data behind it, when given.</param>
/// <param name="Periods">The periods.</param>
public sealed record NwsForecast(DateTimeOffset? Updated, IReadOnlyList<ForecastPeriod> Periods);

/// <summary>One official alert. Its text is written by the issuing office.</summary>
public sealed record WeatherAlert(
    string Event,
    string? Headline,
    string? Severity,
    string? Urgency,
    string? Certainty,
    string? Sender,
    DateTimeOffset? Sent,
    DateTimeOffset? Effective,
    DateTimeOffset? Onset,
    DateTimeOffset? Expires,
    DateTimeOffset? Ends,
    string? Description,
    string? Instruction
);

/// <summary>The active alerts for a point.</summary>
/// <param name="Updated">When the provider last updated the alert feed, when given.</param>
/// <param name="Alerts">The alerts.</param>
public sealed record NwsAlerts(DateTimeOffset? Updated, IReadOnlyList<WeatherAlert> Alerts);

/// <summary>
/// Reads the US National Weather Service API (https://www.weather.gov/documentation/services-web-api): open data, free for any
/// purpose, no key and no billing. It covers the United States and its territories only. The only thing sent is a rounded point.
/// </summary>
/// <param name="http">A client that does not follow redirects by itself.</param>
/// <param name="userAgent">The client name the service requires; a generic one is used when blank.</param>
public sealed class NwsClient(HttpClient http, string? userAgent = null)
{
    /// <summary>The only host this client talks to.</summary>
    public static readonly Uri Origin = new("https://api.weather.gov/");

    private const string DefaultUserAgent = "household-weather-client";
    private const string Retry =
        "Next step: try again in a few minutes, or check weather.gov directly.";

    /// <summary>Looks up the forecast address and time zone of a point.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The point.</returns>
    /// <exception cref="ToolException">The service does not cover the point.</exception>
    /// <exception cref="WeatherUnavailableException">The service gave no usable answer.</exception>
    public async Task<NwsPoint> PointAsync(double latitude, double longitude, CancellationToken ct)
    {
        using var json = await GetAsync(
            new Uri(Origin, $"points/{Point(latitude, longitude)}"),
            "location lookup",
            ct
        );
        var properties = Properties(json.RootElement, "location lookup");
        if (
            Text(properties, "forecast") is not { } forecast
            || !Uri.TryCreate(forecast, UriKind.Absolute, out var url)
            || !SameOrigin(url)
        )
            throw new WeatherUnavailableException(
                $"The National Weather Service gave no usable forecast address for this location. {Retry}"
            );
        return new NwsPoint(url, Text(properties, "timeZone"));
    }

    /// <summary>Reads a forecast.</summary>
    /// <param name="url">The address from <see cref="PointAsync">PointAsync</see>.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The forecast, with at least one period.</returns>
    /// <exception cref="WeatherUnavailableException">The service gave no usable answer.</exception>
    public async Task<NwsForecast> ForecastAsync(Uri url, CancellationToken ct)
    {
        using var json = await GetAsync(url, "forecast", ct);
        var properties = Properties(json.RootElement, "forecast");
        var periods = new List<ForecastPeriod>();
        if (
            properties.TryGetProperty("periods", out var list)
            && list.ValueKind == JsonValueKind.Array
        )
            foreach (var p in list.EnumerateArray())
                if (Time(p, "startTime") is { } start && Time(p, "endTime") is { } end)
                    periods.Add(
                        new ForecastPeriod(
                            Text(p, "name") ?? "",
                            start,
                            end,
                            Number(p, "temperature"),
                            Text(p, "temperatureUnit"),
                            p.TryGetProperty("probabilityOfPrecipitation", out var rain)
                            && rain.ValueKind == JsonValueKind.Object
                                ? Number(rain, "value")
                                : null,
                            Text(p, "windSpeed"),
                            Text(p, "windDirection"),
                            Text(p, "shortForecast"),
                            Text(p, "detailedForecast")
                        )
                    );
        if (periods.Count == 0)
            throw new WeatherUnavailableException(
                $"The National Weather Service returned a forecast with no periods. {Retry}"
            );
        return new NwsForecast(Time(properties, "updateTime"), periods);
    }

    /// <summary>Reads the active alerts for a point. Test and exercise messages are left out.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The alerts; empty only when the service says there are none.</returns>
    /// <exception cref="WeatherUnavailableException">The service gave no usable answer.</exception>
    public async Task<NwsAlerts> AlertsAsync(
        double latitude,
        double longitude,
        CancellationToken ct
    )
    {
        using var json = await GetAsync(
            new Uri(Origin, $"alerts/active?status=actual&point={Point(latitude, longitude)}"),
            "alerts",
            ct
        );
        var root = json.RootElement;
        // A missing list must never read as "no alerts".
        if (
            !root.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array
        )
            throw new WeatherUnavailableException(
                $"The National Weather Service returned an alert answer without an alert list, so alerts could not be checked. {Retry}"
            );
        var alerts = new List<WeatherAlert>();
        foreach (var feature in features.EnumerateArray())
        {
            var a = Properties(feature, "alerts");
            alerts.Add(
                new WeatherAlert(
                    Text(a, "event") ?? "Unnamed alert",
                    Text(a, "headline"),
                    Text(a, "severity"),
                    Text(a, "urgency"),
                    Text(a, "certainty"),
                    Text(a, "senderName"),
                    Time(a, "sent"),
                    Time(a, "effective"),
                    Time(a, "onset"),
                    Time(a, "expires"),
                    Time(a, "ends"),
                    Text(a, "description"),
                    Text(a, "instruction")
                )
            );
        }
        return new NwsAlerts(Time(root, "updated"), alerts);
    }

    private static string Point(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"{latitude:0.###},{longitude:0.###}");

    private static bool SameOrigin(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps && url.Host == Origin.Host && url.IsDefaultPort;

    private async Task<JsonDocument> GetAsync(Uri url, string what, CancellationToken ct)
    {
        try
        {
            // The service redirects some points to a canonical form; follow that only within the same host.
            for (var hop = 0; hop < 3; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation(
                    "User-Agent",
                    string.IsNullOrWhiteSpace(userAgent) ? DefaultUserAgent : userAgent
                );
                request.Headers.Accept.Add(
                    new MediaTypeWithQualityHeaderValue("application/geo+json")
                );
                using var response = await http.SendAsync(request, ct);
                if (
                    (int)response.StatusCode is 301 or 302 or 307 or 308
                    && response.Headers.Location is { } location
                )
                {
                    var next = new Uri(url, location);
                    if (!SameOrigin(next))
                        break;
                    url = next;
                    continue;
                }
                if (response.StatusCode == HttpStatusCode.NotFound && what == "location lookup")
                    throw new ToolException(
                        "The National Weather Service does not cover this location (it covers the United States and its territories). Next step: check the coordinates of this location, or remove it."
                    );
                if (!response.IsSuccessStatusCode)
                    throw new WeatherUnavailableException(
                        $"The National Weather Service {what} request failed with HTTP {(int)response.StatusCode}. {Retry}"
                    );
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            }
            throw new WeatherUnavailableException(
                $"The National Weather Service {what} request was redirected too often or to another host. {Retry}"
            );
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new WeatherUnavailableException(
                $"The National Weather Service {what} request timed out. {Retry}",
                ex
            );
        }
        catch (HttpRequestException ex)
        {
            throw new WeatherUnavailableException(
                $"The National Weather Service could not be reached for the {what} request ({ex.HttpRequestError}). {Retry}",
                ex
            );
        }
        catch (JsonException ex)
        {
            throw new WeatherUnavailableException(
                $"The National Weather Service {what} answer was not readable JSON. {Retry}",
                ex
            );
        }
    }

    private static JsonElement Properties(JsonElement element, string what) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("properties", out var properties)
        && properties.ValueKind == JsonValueKind.Object
            ? properties
            : throw new WeatherUnavailableException(
                $"The National Weather Service {what} answer was missing its properties. {Retry}"
            );

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var number)
            ? number
            : null;

    private static DateTimeOffset? Time(JsonElement element, string name) =>
        DateTimeOffset.TryParse(
            Text(element, name),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var time
        )
            ? time
            : null;
}
