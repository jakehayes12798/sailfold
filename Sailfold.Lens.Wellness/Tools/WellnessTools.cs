using Sailfold.Core;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Lens.Wellness.Models;
using Sailfold.Lens.Wellness.Services;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Wellness.Tools;

/// <summary>The Digital Wellness Lens's MCP tools.</summary>
/// <param name="usage">The usage service.</param>
/// <param name="clock">The clock that decides the household's day; the system clock when null.</param>
[McpServerToolType]
public sealed class WellnessTools(UsageService usage, TimeProvider? clock = null)
{
    private const int MaximumRange = 366;

    /// <summary>Screen time by day over a period.</summary>
    /// <param name="person">"me" or a child's name.</param>
    /// <param name="from">First date.</param>
    /// <param name="to">Last date.</param>
    /// <param name="deviceId">One device.</param>
    /// <param name="combineDevices">Whether to add devices together.</param>
    /// <returns>JSON totals.</returns>
    [
        McpServerTool(Name = "get_screen_time", ReadOnly = true),
        Description(
            "Screen time (time with any app in the foreground) by day and for the period, from an Android phone's usage statistics. Devices are reported separately unless combineDevices is true. A missing day is unknown, not zero, and a day with complete=false was still in progress."
        )
    ]
    public Task<string> GetScreenTime(
        [Description("\"me\" (default) or a child's name")] string? person = null,
        [Description("First date, yyyy-MM-dd; default six days before 'to'")] string? from = null,
        [Description("Last date, yyyy-MM-dd; default today")] string? to = null,
        [Description("Device id from list_usage_devices")] Guid? deviceId = null,
        [Description("Add all devices together. Overlapping use of two devices is counted twice.")] bool combineDevices = false
    ) =>
        ToolErrors.RunAsync("get_screen_time", async () =>
        {
            var period = await ReadAsync("get_screen_time", person, from, to, deviceId);
            object Summary(IEnumerable<UsageDay> days) =>
                new
                {
                    totalSeconds = days.Sum(d => (long)d.TotalSeconds),
                    days = days.GroupBy(d => d.Date)
                        .Select(g => new
                        {
                            date = g.Key,
                            totalSeconds = g.Sum(d => (long)d.TotalSeconds),
                            complete = g.All(d => d.Complete),
                        }),
                };
            return Response(period, combineDevices, Summary);
        });

    /// <summary>Per-app or per-category usage over a period.</summary>
    /// <param name="person">"me" or a child's name.</param>
    /// <param name="from">First date.</param>
    /// <param name="to">Last date.</param>
    /// <param name="deviceId">One device.</param>
    /// <param name="app">A package or app name to filter by.</param>
    /// <param name="groupBy">app or category.</param>
    /// <param name="limit">The most rows per group.</param>
    /// <param name="combineDevices">Whether to add devices together.</param>
    /// <returns>JSON rows, largest first.</returns>
    [
        McpServerTool(Name = "get_app_usage", ReadOnly = true),
        Description(
            "Foreground time per app over a period, largest first, so it also answers which apps were used most. Set groupBy to category for Android app categories. Devices are reported separately unless combineDevices is true."
        )
    ]
    public Task<string> GetAppUsage(
        [Description("\"me\" (default) or a child's name")] string? person = null,
        [Description("First date, yyyy-MM-dd; default six days before 'to'")] string? from = null,
        [Description("Last date, yyyy-MM-dd; default today")] string? to = null,
        [Description("Device id from list_usage_devices")] Guid? deviceId = null,
        [Description("Only apps whose package or name contains this")] string? app = null,
        [Description("app (default) or category")] string groupBy = "app",
        [Description("Most rows to return, 1 to 500; default 25")] int limit = 25,
        [Description("Add all devices together")] bool combineDevices = false
    ) =>
        ToolErrors.RunAsync("get_app_usage", async () =>
        {
            if (groupBy is not ("app" or "category"))
                throw new ArgumentException($"groupBy '{groupBy}' is not supported. Use app or category.");
            if (limit is < 1 or > UsageImporter.MaximumApps)
                throw new ArgumentException($"limit {limit} is out of range. Use 1 to {UsageImporter.MaximumApps}.");
            var period = await ReadAsync("get_app_usage", person, from, to, deviceId);
            var filter = app?.Trim();
            bool Matches(AppUsage a) =>
                string.IsNullOrEmpty(filter)
                || a.Package.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || a.Label?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true;
            object Summary(IEnumerable<UsageDay> days)
            {
                var apps = days.OrderBy(d => d.Date).SelectMany(d => d.Apps).Where(Matches);
                return groupBy == "category"
                    ? new
                    {
                        categories = apps.GroupBy(a => a.Category ?? "uncategorized")
                            .Select(g => new { category = g.Key, seconds = g.Sum(a => (long)a.Seconds) })
                            .OrderByDescending(r => r.seconds)
                            .Take(limit),
                    }
                    : new
                    {
                        apps = apps.GroupBy(a => a.Package)
                            .Select(g => new
                            {
                                package = g.Key,
                                // The newest readable name, kept after an app is renamed or removed.
                                label = g.Select(a => a.Label).LastOrDefault(l => l is not null),
                                category = g.Select(a => a.Category).LastOrDefault(c => c is not null),
                                seconds = g.Sum(a => (long)a.Seconds),
                            })
                            .OrderByDescending(r => r.seconds)
                            .Take(limit),
                    };
            }
            return Response(period, combineDevices, Summary);
        });

    /// <summary>The person's devices and collector status.</summary>
    /// <param name="person">"me" or a child's name.</param>
    /// <returns>JSON devices.</returns>
    [
        McpServerTool(Name = "list_usage_devices", ReadOnly = true),
        Description(
            "The Android phones reporting app usage for a person: Usage Access state, last collection, last sync and the stored date range."
        )
    ]
    public Task<string> ListUsageDevices(
        [Description("\"me\" (default) or a child's name")] string? person = null
    ) =>
        ToolErrors.RunAsync("list_usage_devices", async () =>
        {
            var (subject, caller) = await usage.ResolveAsync(person, "list_usage_devices");
            var devices = await usage.DevicesAsync(subject);
            await usage.LogReadAsync(caller, subject.Id, "list_usage_devices", devices.Count);
            return Json(new { person = subject.Name, devices });
        });

    /// <summary>Deletes a device's usage and disconnects it.</summary>
    /// <param name="deviceId">The device.</param>
    /// <returns>JSON with the deleted day count.</returns>
    [
        McpServerTool(Name = "delete_usage_device", Destructive = true),
        Description(
            "Permanently delete all stored app usage from one phone and disconnect it. Only the person or their guardian may do this. Confirm the exact device first; it cannot be undone."
        )
    ]
    public Task<string> DeleteUsageDevice([Description("Device id from list_usage_devices")] Guid deviceId) =>
        ToolErrors.RunAsync("delete_usage_device", async () =>
            Json(new { deviceId, deletedDays = await usage.DeleteDeviceAsync(deviceId, "delete_usage_device") })
        );

    private sealed record Period(string Person, DateOnly From, DateOnly To, IReadOnlyList<UsageDay> Days, IReadOnlyList<UsageDeviceStatus> Devices);

    private async Task<Period> ReadAsync(string tool, string? person, string? from, string? to, Guid? deviceId)
    {
        var last = Date(to, "to") ?? clock.Today();
        var first = Date(from, "from") ?? last.AddDays(-6);
        if (first > last || last.DayNumber - first.DayNumber >= MaximumRange)
            throw new ArgumentException(
                $"The period {first:yyyy-MM-dd} to {last:yyyy-MM-dd} is not valid. 'from' must not be after 'to', and the period may cover at most {MaximumRange} days."
            );
        var (subject, caller) = await usage.ResolveAsync(person, tool);
        var days = await usage.DaysAsync(subject, first, last, deviceId);
        var devices = await usage.DevicesAsync(subject);
        await usage.LogReadAsync(caller, subject.Id, tool, days.Count);
        return new Period(subject.Name, first, last, days, devices);
    }

    private static string Response(Period period, bool combine, Func<IEnumerable<UsageDay>, object> summary) =>
        Json(
            combine
                ? new { person = period.Person, from = period.From, to = period.To, combined = summary(period.Days), devices = (object?)null }
                : new
                {
                    person = period.Person,
                    from = period.From,
                    to = period.To,
                    combined = (object)null!,
                    devices = (object?)period.Days.GroupBy(d => d.DeviceId)
                        .Select(g => new
                        {
                            deviceId = g.Key,
                            label = period.Devices.FirstOrDefault(d => d.Id == g.Key)?.Label,
                            usage = summary(g),
                        }),
                }
        );

    private static DateOnly? Date(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? null
        : DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : throw new ArgumentException($"'{name}' value '{value}' is not a date. Use yyyy-MM-dd.");

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static string Json(object value) => JsonSerializer.Serialize(value, Options);
}
