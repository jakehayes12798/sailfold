using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sailfold.Core.Tools;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>Why a request to the hub failed.</summary>
public enum HomeAssistantFailure
{
    /// <summary>Nothing answered, or the request timed out.</summary>
    Unreachable,

    /// <summary>The hub rejected the token.</summary>
    Unauthorized,

    /// <summary>GuardianEye refused to send the request (address, redirect or read-only rule).</summary>
    Refused,

    /// <summary>The hub answered with something unusable.</summary>
    BadResponse,

    /// <summary>The reply was larger than <see cref="HomeAssistantClient.MaxResponseBytes">MaxResponseBytes</see>.</summary>
    TooLarge,
}

/// <summary>A failed hub request, with a message safe to show: it holds no token and no response body.</summary>
/// <param name="failure">The kind of failure.</param>
/// <param name="message">What failed, why and what to do next.</param>
/// <param name="inner">The underlying error, for the log.</param>
public sealed class HomeAssistantException(
    HomeAssistantFailure failure,
    string message,
    Exception? inner = null
) : ToolException(message, inner)
{
    /// <summary>The kind of failure.</summary>
    public HomeAssistantFailure Failure { get; } = failure;
}

/// <summary>Version and time zone reported by the hub.</summary>
/// <param name="Version">The Home Assistant version.</param>
/// <param name="TimeZone">The hub's time zone name.</param>
public sealed record HomeAssistantInfo(string? Version, string? TimeZone);

/// <summary>One state object, reduced to what GuardianEye keeps. Times are UTC at microsecond precision.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="State">The state value.</param>
/// <param name="Name">The friendly name, or the entity id.</param>
/// <param name="Attributes">The kept attributes as a JSON object.</param>
/// <param name="HasLocation">Whether the hub attached location attributes (which are never kept).</param>
/// <param name="ChangedAt">When the value last changed.</param>
/// <param name="UpdatedAt">When the value or attributes last changed.</param>
/// <param name="ReportedAt">When the entity last reported.</param>
public sealed record HomeAssistantState(
    string EntityId,
    string State,
    string Name,
    string Attributes,
    bool HasLocation,
    DateTimeOffset ChangedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset ReportedAt
);

/// <summary>
/// The read client for Home Assistant (ADR-0020). Home Assistant access tokens act with all of their user's permissions, so the
/// first release's read-only rule is enforced here: every request passes a handler that rejects anything but a GET of the few
/// paths below. Redirects, proxies and cookies are off, and every connection re-checks the address. If device control is added
/// later, it belongs in a separate client with its own opt-in permission, so that reading never gains the ability to write.
/// </summary>
public sealed partial class HomeAssistantClient : IDisposable
{
    /// <summary>The largest response accepted.</summary>
    public const int MaxResponseBytes = 10 * 1024 * 1024;

    private static readonly string[] KeptAttributes =
    [
        "friendly_name",
        "unit_of_measurement",
        "device_class",
        "state_class",
        "current_temperature",
        "temperature",
        "current_humidity",
        "humidity",
        "brightness",
        "hvac_action",
        "current_position",
    ];

    private readonly HttpClient _http;

    /// <summary>Creates the client.</summary>
    /// <param name="resolve">Overrides name resolution, for tests.</param>
    public HomeAssistantClient(Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
    {
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            // A fresh connection now and then makes a changed address be resolved and checked again.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        sockets.ConnectCallback = async (context, ct) =>
            await HomeAssistantAddress.ConnectAsync(
                context.DnsEndPoint,
                context.InitialRequestMessage.RequestUri!.Scheme,
                resolve,
                ct
            );
        _http = new HttpClient(new ReadOnlyHandler { InnerHandler = sockets })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxResponseBytes,
        };
    }

    /// <summary>Whether a text is a well-formed entity id. Only such ids are ever put in a request path.</summary>
    /// <param name="entityId">The candidate.</param>
    /// <returns>True for <c>domain.object_id</c>.</returns>
    public static bool IsEntityId(string? entityId) =>
        entityId is { Length: > 0 and <= 255 } && EntityIdPattern().IsMatch(entityId);

    /// <summary>Reads the hub's version and time zone; also proves the token works.</summary>
    /// <param name="origin">The approved origin.</param>
    /// <param name="token">The access token.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The hub information.</returns>
    /// <exception cref="HomeAssistantException">The request failed.</exception>
    public async Task<HomeAssistantInfo> GetInfoAsync(
        string origin,
        string token,
        CancellationToken ct
    )
    {
        using var json = await GetAsync(origin, token, "/api/config", ct)
            ?? throw NotHomeAssistant(origin);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw NotHomeAssistant(origin);
        return new HomeAssistantInfo(
            Text(json.RootElement, "version", 50),
            Text(json.RootElement, "time_zone", 100)
        );
    }

    /// <summary>Lists every state the token's user can read. Used only to choose what to allowlist; nothing is stored.</summary>
    /// <param name="origin">The approved origin.</param>
    /// <param name="token">The access token.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The states with well-formed entity ids.</returns>
    /// <exception cref="HomeAssistantException">The request failed.</exception>
    public async Task<IReadOnlyList<HomeAssistantState>> GetStatesAsync(
        string origin,
        string token,
        CancellationToken ct
    )
    {
        using var json = await GetAsync(origin, token, "/api/states", ct)
            ?? throw NotHomeAssistant(origin);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
            throw NotHomeAssistant(origin);
        return json
            .RootElement.EnumerateArray()
            .Select(e => Parse(e, fallbackEntityId: null))
            .OfType<HomeAssistantState>()
            .ToList();
    }

    /// <summary>Reads one entity's current state.</summary>
    /// <param name="origin">The approved origin.</param>
    /// <param name="token">The access token.</param>
    /// <param name="entityId">A well-formed entity id.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The state, or null when the hub has no such entity.</returns>
    /// <exception cref="HomeAssistantException">The request failed or the state is malformed.</exception>
    public async Task<HomeAssistantState?> GetStateAsync(
        string origin,
        string token,
        string entityId,
        CancellationToken ct
    )
    {
        Require(entityId);
        using var json = await GetAsync(origin, token, "/api/states/" + entityId, ct);
        if (json is null)
            return null;
        return
            Parse(json.RootElement, fallbackEntityId: null) is { } state
            && state.EntityId == entityId
            ? state
            : throw Malformed(entityId);
    }

    /// <summary>Reads one entity's state changes in a window, without the synthetic state at the start of the window.</summary>
    /// <param name="origin">The approved origin.</param>
    /// <param name="token">The access token.</param>
    /// <param name="entityId">A well-formed entity id.</param>
    /// <param name="from">Window start.</param>
    /// <param name="to">Window end.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The changes the hub recorded.</returns>
    /// <exception cref="HomeAssistantException">The request failed or a record is malformed.</exception>
    public async Task<IReadOnlyList<HomeAssistantState>> GetHistoryAsync(
        string origin,
        string token,
        string entityId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct
    )
    {
        Require(entityId);
        static string Time(DateTimeOffset value) =>
            Uri.EscapeDataString(
                value.UtcDateTime.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'",
                    CultureInfo.InvariantCulture
                )
            );
        var path =
            $"/api/history/period/{Time(from)}?filter_entity_id={entityId}&end_time={Time(to)}&significant_changes_only=0&skip_initial_state";
        using var json = await GetAsync(origin, token, path, ct) ?? throw NotHomeAssistant(origin);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
            throw Malformed(entityId);
        var result = new List<HomeAssistantState>();
        foreach (var series in json.RootElement.EnumerateArray())
        {
            if (series.ValueKind != JsonValueKind.Array)
                throw Malformed(entityId);
            foreach (var item in series.EnumerateArray())
            {
                var state = Parse(item, entityId) ?? throw Malformed(entityId);
                if (state.EntityId == entityId)
                    result.Add(state);
            }
        }
        return result;
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    private static void Require(string entityId)
    {
        if (!IsEntityId(entityId))
            throw new ArgumentException(
                "That is not a Home Assistant entity id. Use the form domain.name, such as sensor.hallway_temperature, from list_home_assistant_entities."
            );
    }

    private async Task<JsonDocument?> GetAsync(
        string origin,
        string token,
        string path,
        CancellationToken ct
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, origin + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await _http.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            if (status is 401 or 403)
                throw new HomeAssistantException(
                    HomeAssistantFailure.Unauthorized,
                    $"Home Assistant rejected the access token (HTTP {status}). It may have been deleted in Home Assistant. Create a new long-lived token and connect again with start_home_assistant_connection."
                );
            if (status is >= 300 and < 400)
                throw new HomeAssistantException(
                    HomeAssistantFailure.Refused,
                    $"Home Assistant answered with a redirect (HTTP {status}), which Sailfold does not follow. Approve the address that serves the API directly."
                );
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (!response.IsSuccessStatusCode)
                throw new HomeAssistantException(
                    HomeAssistantFailure.Unreachable,
                    $"Home Assistant answered HTTP {status}. Check the hub's own log; Sailfold tries again on the next sync."
                );
            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        }
        catch (HttpRequestException ex)
        {
            // The connect callback's own refusal arrives wrapped; keep its message.
            if (ex.InnerException is HomeAssistantException inner)
                throw inner;
            var tooLarge = ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded;
            throw new HomeAssistantException(
                tooLarge ? HomeAssistantFailure.TooLarge : HomeAssistantFailure.Unreachable,
                tooLarge
                    ? $"Home Assistant's reply was larger than {MaxResponseBytes / (1024 * 1024)} MB, so it was not read. Allowlist fewer or quieter entities."
                    : $"Home Assistant could not be reached ({ex.HttpRequestError}). Check that the hub is running and, for https, that its certificate is trusted by the Sailfold PC.",
                ex
            );
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new HomeAssistantException(
                HomeAssistantFailure.Unreachable,
                "Home Assistant did not reply in time. Check that the hub is running; Sailfold tries again on the next sync.",
                ex
            );
        }
        catch (JsonException ex)
        {
            throw new HomeAssistantException(
                HomeAssistantFailure.BadResponse,
                "The reply from the Home Assistant address was not JSON. Check that the approved address is the Home Assistant API itself.",
                ex
            );
        }
    }

    private static HomeAssistantException NotHomeAssistant(string origin) =>
        new(
            HomeAssistantFailure.BadResponse,
            $"'{origin}' did not answer like a Home Assistant API. Check the approved address and that the api integration is enabled."
        );

    private static HomeAssistantException Malformed(string entityId) =>
        new(
            HomeAssistantFailure.BadResponse,
            $"Home Assistant sent an incomplete record for '{entityId}' (a state or a timestamp with a UTC offset is missing), so nothing from that reply was stored. Check the hub version."
        );

    private static HomeAssistantState? Parse(JsonElement e, string? fallbackEntityId)
    {
        if (e.ValueKind != JsonValueKind.Object)
            return null;
        var entityId = Text(e, "entity_id", 255) ?? fallbackEntityId;
        if (!IsEntityId(entityId))
            return null;
        if (!e.TryGetProperty("state", out var s) || s.ValueKind != JsonValueKind.String)
            return null;
        if (Time(e, "last_updated") is not { } updated)
            return null;
        var changed = Time(e, "last_changed") ?? updated;
        var kept = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var hasLocation = false;
        if (e.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object)
        {
            hasLocation =
                a.TryGetProperty("latitude", out _) || a.TryGetProperty("longitude", out _);
            foreach (var name in KeptAttributes)
                if (a.TryGetProperty(name, out var v))
                {
                    if (v.ValueKind == JsonValueKind.String)
                        kept[name] = Limit(v.GetString()!, 200);
                    else if (
                        v.ValueKind
                        is JsonValueKind.Number
                            or JsonValueKind.True
                            or JsonValueKind.False
                    )
                        kept[name] = v.Clone();
                }
        }
        var friendly = kept.TryGetValue("friendly_name", out var f) && f is string text ? text : "";
        return new HomeAssistantState(
            entityId!,
            Limit(s.GetString()!, 255),
            friendly.Length > 0 ? friendly : Limit(entityId!, 200),
            JsonSerializer.Serialize(kept),
            hasLocation,
            changed,
            updated,
            Time(e, "last_reported") ?? updated
        );
    }

    private static string Limit(string value, int length)
    {
        // PostgreSQL text cannot hold NUL.
        var clean = value.Replace("\0", "", StringComparison.Ordinal);
        return clean.Length <= length ? clean : clean[..length];
    }

    private static string? Text(JsonElement e, string name, int length) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? Limit(v.GetString()!, length)
            : null;

    private static DateTimeOffset? Time(JsonElement e, string name)
    {
        if (Text(e, name, 64) is not { } text || !OffsetPattern().IsMatch(text))
            return null;
        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var value
        )
            ? Microseconds(value)
            : null;
    }

    /// <summary>Converts to UTC and drops what PostgreSQL cannot keep, so a stored time compares equal to the same time read again.</summary>
    /// <param name="value">The time.</param>
    /// <returns>The UTC time at microsecond precision.</returns>
    internal static DateTimeOffset Microseconds(DateTimeOffset value) =>
        new(value.UtcTicks - value.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);

    [GeneratedRegex(@"^[a-z0-9_]+\.[a-z0-9_]+\z")]
    private static partial Regex EntityIdPattern();

    [GeneratedRegex(@"(Z|[+-]\d{2}:?\d{2})\z")]
    private static partial Regex OffsetPattern();

    /// <summary>Rejects every request that is not a GET of a known read path, whatever code built it.</summary>
    internal sealed partial class ReadOnlyHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            if (request.Method != HttpMethod.Get || !ReadPath().IsMatch(path))
                throw new HomeAssistantException(
                    HomeAssistantFailure.Refused,
                    "This Sailfold release only reads from Home Assistant, so this request was not sent. Controlling devices is not available."
                );
            return base.SendAsync(request, cancellationToken);
        }

        [GeneratedRegex(
            @"^/api/(config|states|states/[a-z0-9_]+\.[a-z0-9_]+|history/period/[^/]+)\z"
        )]
        private static partial Regex ReadPath();
    }
}
