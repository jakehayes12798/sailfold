using System.Globalization;
using System.Text.RegularExpressions;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Wellness.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Wellness.Services;

/// <summary>
/// Validates and stores phone uploads (ADR-0021). A day is replaced as a whole and only by a newer collection, so a replayed or late
/// upload adds nothing and never overwrites newer figures.
/// </summary>
/// <param name="factory">Creates Wellness contexts.</param>
/// <param name="coreFactory">Creates core contexts.</param>
public sealed partial class UsageImporter(
    IDbContextFactory<WellnessDbContext> factory,
    IDbContextFactory<CoreDbContext> coreFactory
)
{
    /// <summary>The rate-limit policy and route name of the upload.</summary>
    public const string ImportName = "wellness-usage-import";

    /// <summary>The largest request body accepted.</summary>
    public const int MaximumBytes = 2 * 1024 * 1024;

    /// <summary>The most days one upload may carry.</summary>
    public const int MaximumDays = 31;

    /// <summary>The most apps one day may carry.</summary>
    public const int MaximumApps = 500;

    /// <summary>The only source system accepted.</summary>
    public const string Source = "android_usage_stats";

    private const string Timestamp = "yyyy-MM-dd'T'HH:mm:sszzz";
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>The Android application categories accepted.</summary>
    public static IReadOnlyList<string> Categories { get; } =
    ["game", "audio", "video", "image", "social", "news", "maps", "productivity", "accessibility"];

    /// <summary>Stores one upload from the signed-in person's own phone.</summary>
    /// <param name="personId">The person linked to the native session.</param>
    /// <param name="batch">The upload.</param>
    /// <param name="ct">Cancels the work.</param>
    /// <returns>The day counts.</returns>
    /// <exception cref="ToolException">The upload is invalid, or the device was removed.</exception>
    /// <exception cref="UnauthorizedAccessException">The device belongs to someone else.</exception>
    public async Task<UsageImportResult> ImportAsync(
        Guid personId,
        UsageBatch batch,
        CancellationToken ct
    )
    {
        var (collectedAt, days) = Validate(batch, DateTimeOffset.UtcNow);
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var householdId = await core
            .DataSubjects.Where(s => s.Id == personId && s.Kind == DataSubjectKind.Person)
            .Select(s => (Guid?)s.HouseholdId)
            .SingleOrDefaultAsync(ct)
            ?? throw new UnauthorizedAccessException(
                "This sign-in is not linked to a person in this household. Ask the household administrator to link it, then sign in again."
            );

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // One upload per device at a time, so two retries cannot both insert the same day.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({batch.DeviceId.ToString()}, 0))",
            ct
        );
        var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == batch.DeviceId, ct);
        if (device is null)
        {
            device = new UsageDevice
            {
                Id = batch.DeviceId,
                HouseholdId = householdId,
                SubjectId = personId,
                LastCollectedAt = DateTimeOffset.MinValue,
            };
            db.Devices.Add(device);
        }
        else if (device.SubjectId != personId)
        {
            var caller = await HouseholdAccess.ResolveCallerAsync(core);
            await HouseholdAccess.WriteAccessLogAsync(
                core,
                caller,
                device.SubjectId,
                UsageService.Domain,
                ImportName,
                "denied",
                0
            );
            throw new UnauthorizedAccessException(
                "This phone's app usage is registered to another household member, so nothing was stored. Upload only from your own phone. If the phone changed hands, the previous owner or their guardian can remove it with delete_usage_device, then reinstall Sailfold."
            );
        }
        else if (device.RemovedAt is not null)
        {
            throw new ToolException(
                "This phone was removed from Digital Wellness, so nothing was stored. To start again, choose Register as a new phone on the app usage card in Devices."
            );
        }

        if (collectedAt >= device.LastCollectedAt)
        {
            device.LastCollectedAt = collectedAt;
            device.Access = batch.UsageAccess!;
            device.TimeZone = batch.TimeZone!;
            device.Label = batch.DeviceLabel?.Trim() ?? device.Label;
        }
        device.LastSyncedAt = DateTimeOffset.UtcNow;

        var dates = days.Select(d => d.Date).ToArray();
        var stored = await db
            .Days.Include(d => d.Apps)
            .Where(d => d.DeviceId == batch.DeviceId && dates.Contains(d.Date))
            .ToDictionaryAsync(d => d.Date, ct);
        int added = 0,
            updated = 0,
            skipped = 0;
        foreach (var day in days)
        {
            day.DeviceId = batch.DeviceId;
            day.HouseholdId = householdId;
            day.SubjectId = personId;
            day.TimeZone = batch.TimeZone!;
            day.CollectedAt = collectedAt;
            foreach (var app in day.Apps)
            {
                app.DeviceId = batch.DeviceId;
                app.Date = day.Date;
                app.HouseholdId = householdId;
                app.SubjectId = personId;
            }
            if (!stored.TryGetValue(day.Date, out var prior))
            {
                db.Days.Add(day);
                added++;
            }
            else if (prior.CollectedAt >= collectedAt)
            {
                skipped++;
            }
            else if (Same(prior, day))
            {
                prior.CollectedAt = collectedAt;
                skipped++;
            }
            else
            {
                db.Days.Remove(prior);
                await db.SaveChangesAsync(ct);
                db.Days.Add(day);
                updated++;
            }
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new UsageImportResult(added, updated, skipped);
    }

    private static bool Same(UsageDay a, UsageDay b) =>
        a.TotalSeconds == b.TotalSeconds
        && a.Complete == b.Complete
        && a.StartsAt == b.StartsAt
        && a.EndsAt == b.EndsAt
        && a.TimeZone == b.TimeZone
        && a.Apps.Select(x => (x.Package, x.Seconds, x.Label, x.Category))
            .OrderBy(x => x.Package, StringComparer.Ordinal)
            .SequenceEqual(
                b.Apps.Select(x => (x.Package, x.Seconds, x.Label, x.Category))
                    .OrderBy(x => x.Package, StringComparer.Ordinal)
            );

    /// <summary>Checks an upload and maps its days, before anything is written.</summary>
    /// <param name="batch">The upload.</param>
    /// <param name="now">The server's clock.</param>
    /// <returns>The collection time and the days, not yet bound to a person.</returns>
    /// <exception cref="ToolException">A field is missing or out of range; the message names it.</exception>
    public static (DateTimeOffset CollectedAt, IReadOnlyList<UsageDay> Days) Validate(
        UsageBatch batch,
        DateTimeOffset now
    )
    {
        if (batch.SourceSystem != Source)
            throw Invalid($"sourceSystem must be {Source}");
        if (string.IsNullOrWhiteSpace(batch.CollectorVersion) || batch.CollectorVersion.Length > 50)
            throw Invalid("collectorVersion must be 1 to 50 characters");
        if (batch.DeviceId == Guid.Empty)
            throw Invalid("deviceId must be a nonzero UUID");
        if (batch.DeviceLabel is not null && !Text(batch.DeviceLabel, 48))
            throw Invalid("deviceLabel must be 1 to 48 printable characters");
        if (batch.UsageAccess is not ("granted" or "revoked"))
            throw Invalid("usageAccess must be granted or revoked");
        if (batch.TimeZone is null || batch.TimeZone.Length > 64 || !ZonePattern().IsMatch(batch.TimeZone))
            throw Invalid("timeZone must be a time zone ID of at most 64 characters");
        var collectedAt = Time(batch.CollectedAt, "collectedAt");
        if (collectedAt > now + ClockSkew)
            throw Invalid("collectedAt is in the future; set the phone's clock to automatic time and sync again");
        if (batch.Days is null || batch.Days.Count > MaximumDays)
            throw Invalid($"days must be a list of at most {MaximumDays} days");
        if (batch.UsageAccess == "revoked" && batch.Days.Count > 0)
            throw Invalid("a revoked report must not carry days");

        var days = new List<UsageDay>();
        var dates = new HashSet<DateOnly>();
        foreach (var (upload, index) in batch.Days.Select((d, i) => (d, i)))
        {
            var at = $"days[{index}]";
            if (upload is null)
                throw Invalid(at + " is null");
            if (
                !DateOnly.TryParseExact(upload.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date.Year < 2015
                || !dates.Add(date)
            )
                throw Invalid(at + ".date must be a distinct yyyy-MM-dd date from 2015 on");
            var start = Time(upload.Start, at + ".start");
            var end = Time(upload.End, at + ".end");
            var span = end - start;
            if (DateOnly.FromDateTime(start.DateTime) != date)
                throw Invalid(at + ".start must fall on the day's date");
            // Daylight saving makes a local day 23 to 25 hours long; a little slack covers unusual zones.
            if (span <= TimeSpan.Zero || span > TimeSpan.FromHours(26) || (upload.Complete && span < TimeSpan.FromHours(22)))
                throw Invalid(at + ".end must follow start by one local day, or by less for a day still in progress");
            if (end > collectedAt + ClockSkew)
                throw Invalid(at + ".end must not be after collectedAt");
            if (upload.TotalSeconds < 0 || upload.TotalSeconds > (long)span.TotalSeconds)
                throw Invalid(at + ".totalSeconds must be between 0 and the length of the day");
            if (upload.Apps is null || upload.Apps.Count > MaximumApps)
                throw Invalid($"{at}.apps must be a list of at most {MaximumApps} apps");
            var packages = new HashSet<string>(StringComparer.Ordinal);
            var apps = new List<AppUsage>();
            foreach (var (app, n) in upload.Apps.Select((a, i) => (a, i)))
            {
                var name = $"{at}.apps[{n}]";
                if (app?.Package is not { Length: <= 255 } package || !PackagePattern().IsMatch(package) || !packages.Add(package))
                    throw Invalid(name + ".package must be a distinct Android package name");
                if (app.Seconds < 1 || app.Seconds > upload.TotalSeconds)
                    throw Invalid(name + ".seconds must be between 1 and the day's totalSeconds");
                if (app.Label is not null && !Text(app.Label, 100))
                    throw Invalid(name + ".label must be 1 to 100 printable characters");
                if (app.Category is not null && !Categories.Contains(app.Category))
                    throw Invalid(name + ".category must be one of " + string.Join(", ", Categories));
                apps.Add(
                    new AppUsage
                    {
                        Package = package,
                        Seconds = (int)app.Seconds,
                        Label = app.Label,
                        Category = app.Category,
                    }
                );
            }
            days.Add(
                new UsageDay
                {
                    Date = date,
                    StartsAt = start.ToUniversalTime(),
                    EndsAt = end.ToUniversalTime(),
                    Complete = upload.Complete,
                    TotalSeconds = (int)upload.TotalSeconds,
                    Apps = apps,
                }
            );
        }
        return (collectedAt.ToUniversalTime(), days);
    }

    private static DateTimeOffset Time(string? value, string field) =>
        DateTimeOffset.TryParseExact(value, Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : throw Invalid(field + " must be an ISO 8601 time with seconds and an explicit offset");

    private static bool Text(string value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && !value.Any(char.IsControl);

    private static ToolException Invalid(string cause) =>
        new($"The app usage upload was rejected and nothing was stored: {cause}. Update Sailfold on the phone, discard the pending upload and sync again.");

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)*\z")]
    private static partial Regex PackagePattern();

    [GeneratedRegex(@"^[A-Za-z0-9_+:/\-]+\z")]
    private static partial Regex ZonePattern();
}
