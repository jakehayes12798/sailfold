using System.Text.Json.Serialization;

namespace Sailfold.Lens.Wellness.Services;

/// <summary>One upload from a phone: its collector state and whole days of usage.</summary>
/// <param name="SourceSystem">Always <c>android_usage_stats</c>.</param>
/// <param name="CollectorVersion">The collector build's version.</param>
/// <param name="DeviceId">The random identifier of the app install.</param>
/// <param name="DeviceLabel">An optional short, non-personal label.</param>
/// <param name="UsageAccess">The Android Usage Access state: <c>granted</c> or <c>revoked</c>.</param>
/// <param name="CollectedAt">When the phone collected, with an explicit offset.</param>
/// <param name="TimeZone">The phone's time zone.</param>
/// <param name="Days">Whole-day replacements, at most one per date. Empty for a status-only report.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UsageBatch(
    string? SourceSystem,
    string? CollectorVersion,
    Guid DeviceId,
    string? DeviceLabel,
    string? UsageAccess,
    string? CollectedAt,
    string? TimeZone,
    IReadOnlyList<UsageDayUpload?>? Days
);

/// <summary>Every app used on one local day, replacing whatever was stored for that day.</summary>
/// <param name="Date">The local date, <c>yyyy-MM-dd</c>.</param>
/// <param name="Start">The first instant of the local day, with its offset.</param>
/// <param name="End">The end of the day, or the collection time for the current day.</param>
/// <param name="Complete">Whether the day had ended.</param>
/// <param name="TotalSeconds">Seconds with any app in the foreground, counting overlaps once.</param>
/// <param name="Apps">The per-app totals.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UsageDayUpload(
    string? Date,
    string? Start,
    string? End,
    bool Complete,
    long TotalSeconds,
    IReadOnlyList<AppUsageUpload?>? Apps
);

/// <summary>One app's usage on one day.</summary>
/// <param name="Package">The Android package name.</param>
/// <param name="Seconds">Foreground seconds, at least 1.</param>
/// <param name="Label">The display name, when readable.</param>
/// <param name="Category">The Android category, when declared.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AppUsageUpload(string? Package, long Seconds, string? Label, string? Category);

/// <summary>How many days an upload added, changed or left alone.</summary>
/// <param name="Added">Days stored for the first time.</param>
/// <param name="Updated">Days whose figures changed.</param>
/// <param name="Skipped">Days that were already stored unchanged or had newer figures.</param>
public sealed record UsageImportResult(int Added, int Updated, int Skipped);
