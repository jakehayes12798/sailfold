using System.Globalization;
using System.Text.Json;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>The hub connection as a household member may see it.</summary>
/// <param name="Status"><c>not_connected</c> or a <see cref="SmartHomeConnection">SmartHomeConnection</see> status.</param>
/// <param name="Address">The hub address, shown only to the owner.</param>
/// <param name="TimeZone">The hub's time zone; all times returned are UTC.</param>
/// <param name="LastAttemptAt">When reading was last tried.</param>
/// <param name="LastSuccessAt">When everything was last read.</param>
/// <param name="LastError">Why the last attempt failed.</param>
/// <param name="VisibleEntities">How many selected entities the caller can see.</param>
public sealed record SmartHomeStatus(
    string Status,
    string? Address,
    string? TimeZone,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? LastSuccessAt,
    string? LastError,
    int VisibleEntities
);

/// <summary>One entity's last reading.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="Name">The friendly name.</param>
/// <param name="Audience"><c>household</c> or the person's name.</param>
/// <param name="Condition"><c>ok</c>, <c>unavailable</c>, <c>unknown</c>, <c>missing</c> or <c>not_read</c>.</param>
/// <param name="State">The state value.</param>
/// <param name="Attributes">Unit, device class and similar.</param>
/// <param name="ChangedAt">Hub time the value last changed (UTC).</param>
/// <param name="ReportedAt">Hub time the entity last reported (UTC).</param>
/// <param name="RefreshedAt">When Sailfold last read it (UTC).</param>
/// <param name="Stale">True when it has not been read for three sync intervals.</param>
public sealed record SmartHomeReading(
    string EntityId,
    string Name,
    string Audience,
    string Condition,
    string? State,
    JsonElement? Attributes,
    DateTimeOffset? ChangedAt,
    DateTimeOffset? ReportedAt,
    DateTimeOffset? RefreshedAt,
    bool Stale
);

/// <summary>One history record.</summary>
/// <param name="State">The state.</param>
/// <param name="Unit">Its unit.</param>
/// <param name="ChangedAt">Hub time the value last changed (UTC).</param>
/// <param name="UpdatedAt">Hub time of the record (UTC).</param>
/// <param name="RecordedAt">When Sailfold stored it (UTC).</param>
/// <param name="Source">Where it came from.</param>
public sealed record SmartHomePoint(
    string State,
    string? Unit,
    DateTimeOffset ChangedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset RecordedAt,
    string Source
);

/// <summary>Trend figures over the numeric records in a window.</summary>
/// <param name="Count">How many numeric records.</param>
/// <param name="Min">Lowest.</param>
/// <param name="Max">Highest.</param>
/// <param name="Mean">Unweighted mean of the records, not a time-weighted average.</param>
/// <param name="First">Earliest value.</param>
/// <param name="Last">Latest value.</param>
public sealed record SmartHomeTrend(
    int Count,
    double Min,
    double Max,
    double Mean,
    double First,
    double Last
);

/// <summary>History of one entity.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="From">Window start (UTC).</param>
/// <param name="To">Window end (UTC).</param>
/// <param name="Total">Records the caller may see in the window.</param>
/// <param name="Truncated">True when older records were left out of <paramref name="Points">Points</paramref>.</param>
/// <param name="Trend">Numeric trend, when values are numbers.</param>
/// <param name="Points">The newest records, oldest first.</param>
/// <param name="TrendTruncated">
/// True when the window holds more records than the trend reads, so <paramref name="Trend">Trend</paramref> covers only the
/// newest ones.
/// </param>
public sealed record SmartHomeHistory(
    string EntityId,
    DateTimeOffset From,
    DateTimeOffset To,
    int Total,
    bool Truncated,
    SmartHomeTrend? Trend,
    IReadOnlyList<SmartHomePoint> Points,
    bool TrendTruncated
);

/// <summary>
/// Read side of the Lens. Current readings are filtered by the entity's audience now; history by the audience each record was
/// captured with. Reads of a child's data by a guardian, and refusals, are written to the access log.
/// </summary>
public sealed class SmartHomeQueries(
    IDbContextFactory<SmartHomeDbContext> factory,
    SmartHomeAccess access,
    SmartHomeOptions options,
    TimeProvider clock
)
{
    /// <summary>The newest records the trend reads. Settable so that tests need not store this many.</summary>
    internal int MaxTrendRows { get; set; } = 20_000;

    /// <summary>The connection status.</summary>
    /// <returns>The status.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<SmartHomeStatus> StatusAsync()
    {
        const string tool = "get_smart_home_status";
        var viewer = await access.ViewerAsync(tool);
        var owner = access.IsOwner(viewer.Caller);
        await using var db = await factory.CreateDbContextAsync();
        var connection = await db
            .Connections.AsNoTracking()
            .OrderByDescending(c => c.ConnectedAt)
            .FirstOrDefaultAsync();
        if (connection is null)
            return new("not_connected", null, null, null, null, null, 0);
        var people = viewer.People;
        var visible = await db.Entities.CountAsync(e =>
            e.ConnectionId == connection.Id
            && e.Active
            && (e.SubjectId == null || people.Contains(e.SubjectId.Value))
        );
        return new(
            connection.Status,
            owner ? connection.Origin : null,
            connection.HubTimeZone,
            connection.LastSyncAt,
            connection.LastSuccessAt,
                // An error can name an entity or address the caller may not see.
                owner ? connection.LastError
                : connection.LastError is null ? null
                : "The last read did not fully succeed. The household owner can see why.",
            visible
        );
    }

    /// <summary>The last reading of each selected entity the caller may see.</summary>
    /// <returns>The readings.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<IReadOnlyList<SmartHomeReading>> CurrentAsync()
    {
        const string tool = "get_smart_home_states";
        var viewer = await access.ViewerAsync(tool);
        var names = await access.PeopleAsync();
        var people = viewer.People;
        await using var db = await factory.CreateDbContextAsync();
        var entities = await db
            .Entities.AsNoTracking()
            .Where(e => e.Active && (e.SubjectId == null || people.Contains(e.SubjectId.Value)))
            .OrderBy(e => e.ExternalId)
            .ToListAsync();
        await LogOthersAsync(viewer, entities.Select(e => e.SubjectId), tool);
        var staleBefore = clock.GetUtcNow() - options.SyncInterval * 3;
        return entities
            .Select(e => new SmartHomeReading(
                e.ExternalId,
                e.Name,
                e.SubjectId is { } id
                    ? names.GetValueOrDefault(id, "a household member")
                    : "household",
                e.Missing ? "missing"
                    : e.State is null ? "not_read"
                    : e.State is "unavailable" or "unknown" ? e.State
                    : "ok",
                e.State,
                Parse(e.Attributes),
                e.SourceChangedAt,
                e.SourceReportedAt,
                e.RefreshedAt,
                e.RefreshedAt is null || e.RefreshedAt < staleBefore
            ))
            .ToList();
    }

    /// <summary>The recorded history of one entity.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="from">Window start with a UTC offset; default one day before <paramref name="to">to</paramref>.</param>
    /// <param name="to">Window end with a UTC offset; default now.</param>
    /// <param name="limit">How many records to return, 1 to 1000.</param>
    /// <returns>The history.</returns>
    /// <exception cref="ArgumentException">A time or limit is invalid.</exception>
    /// <exception cref="UnauthorizedAccessException">The entity is unknown or the caller may see none of it.</exception>
    public async Task<SmartHomeHistory> HistoryAsync(
        string entityId,
        string? from,
        string? to,
        int limit = 200
    )
    {
        const string tool = "get_smart_home_history";
        var viewer = await access.ViewerAsync(tool);
        if (limit is < 1 or > 1000)
            throw new ArgumentException($"limit is {limit}. Use a number from 1 to 1000.");
        var end = ParseTime(to, "to") ?? clock.GetUtcNow();
        var start = ParseTime(from, "from") ?? end - TimeSpan.FromDays(1);
        if (start >= end)
            throw new ArgumentException(
                "from must be earlier than to. Correct the two times and try again."
            );

        var people = viewer.People;
        var id = entityId?.Trim() ?? "";
        await using var db = await factory.CreateDbContextAsync();
        var entities = await db
            .Entities.AsNoTracking()
            .Where(e => e.ExternalId == id)
            .ToListAsync();
        var ids = entities.Select(e => e.Id).ToList();
        var visible = db
            .States.AsNoTracking()
            .Where(s =>
                ids.Contains(s.EntityId)
                && (s.SubjectId == null || people.Contains(s.SubjectId.Value))
            );
        if (!entities.Any(e => e.Active && viewer.CanSee(e.SubjectId)) && !await visible.AnyAsync())
        {
            var subject = entities.Select(e => e.SubjectId).FirstOrDefault(s => s is not null);
            await access.LogAsync(viewer.Caller, subject, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                "No smart home history for that entity is available to you. Use get_smart_home_states for the entities you can see."
            );
        }
        var window = visible.Where(s => s.SourceUpdatedAt >= start && s.SourceUpdatedAt <= end);
        var total = await window.CountAsync();
        var rows = await window
            .OrderByDescending(s => s.SourceUpdatedAt)
            .Take(MaxTrendRows)
            .ToListAsync();
        rows.Reverse();
        await LogOthersAsync(viewer, rows.Select(r => r.SubjectId), tool);
        var numbers = rows.Select(r =>
                double.TryParse(
                    r.State,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var v
                ) && double.IsFinite(v)
                    ? v
                    : (double?)null
            )
            .OfType<double>()
            .ToList();
        return new SmartHomeHistory(
            id,
            start,
            end,
            total,
            total > limit,
            numbers.Count == 0
                ? null
                : new SmartHomeTrend(
                    numbers.Count,
                    numbers.Min(),
                    numbers.Max(),
                    numbers.Average(),
                    numbers[0],
                    numbers[^1]
                ),
            rows.TakeLast(limit)
                .Select(r => new SmartHomePoint(
                    r.State,
                    Parse(r.Attributes) is { } a
                    && a.TryGetProperty("unit_of_measurement", out var u)
                        ? u.ToString()
                        : null,
                    r.SourceChangedAt,
                    r.SourceUpdatedAt,
                    r.RecordedAt,
                    "home_assistant"
                ))
                .ToList(),
            total > MaxTrendRows
        );
    }

    private async Task LogOthersAsync(
        SmartHomeViewer viewer,
        IEnumerable<Guid?> subjects,
        string tool
    )
    {
        foreach (var group in subjects.OfType<Guid>().GroupBy(s => s))
            if (group.Key != viewer.Caller.PersonId)
                await access.LogAsync(viewer.Caller, group.Key, tool, "allowed", group.Count());
    }

    private static DateTimeOffset? ParseTime(string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var value = text.Trim();
        var hasOffset =
            value.EndsWith('Z') || (value.Length > 16 && value.LastIndexOfAny(['+', '-']) > 10);
        return
            hasOffset
            && DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed
            )
            ? parsed.ToUniversalTime()
            : throw new ArgumentException(
                $"{name} must be a date and time with a UTC offset, such as 2026-01-31T08:00:00-05:00 or 2026-01-31T13:00:00Z."
            );
    }

    private static JsonElement? Parse(string? json)
    {
        if (json is null)
            return null;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
