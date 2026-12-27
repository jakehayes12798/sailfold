using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Wellness.Services;
using Sailfold.Lens.Wellness.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Verifies app-usage uploads, their idempotency, who may read or delete them, and the query tools. All data is synthetic.</summary>
public sealed class WellnessUsageTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Day = "2025-03-01";
    private const string Collected = "2025-03-02T10:00:00+00:00";

    private static UsageDayUpload DayOf(
        string date = Day,
        long total = 900,
        params (string Package, long Seconds)[] apps
    ) =>
        new(
            date,
            date + "T00:00:00+00:00",
            DateOnly.Parse(date).AddDays(1).ToString("yyyy-MM-dd") + "T00:00:00+00:00",
            true,
            total,
            [
                .. (apps.Length == 0 ? [("example.synthetic.reader", 600), ("example.synthetic.game", 300)] : apps)
                    .Select(a => new AppUsageUpload(a.Item1, a.Item2, "Synthetic " + a.Item1.Split('.')[^1], a.Item1.EndsWith("game") ? "game" : null)),
            ]
        );

    private static UsageBatch Batch(Guid device, string collected, params UsageDayUpload[] days) =>
        new("android_usage_stats", "test-1", device, "Test phone", "granted", collected, "Etc/UTC", days);

    private UsageImporter Importer => fx.Get<UsageImporter>();

    private Task<UsageImportResult> Upload(Guid person, string login, UsageBatch batch)
    {
        using var _ = DbFixture.As(login);
        return Importer.ImportAsync(person, batch, default);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private Guid NewGuardian(out string login, Guid child)
    {
        var guardian = fx.NewPerson("UsageGuardian");
        login = guardian.Login;
        using var core = fx.Core();
        core.Guardianships.Add(
            new Guardianship
            {
                HouseholdId = fx.HouseholdId,
                GuardianId = guardian.Id,
                ChildId = child,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
            }
        );
        core.SaveChanges();
        return guardian.Id;
    }

    /// <summary>A replayed or older upload changes nothing; a newer collection replaces the whole day, including removed apps.</summary>
    [DbFact]
    public async Task Repeat_uploads_add_nothing_and_only_newer_collections_replace_a_day()
    {
        var owner = fx.NewPerson("Usage");
        var device = Guid.NewGuid();
        var first = Batch(device, Collected, DayOf());

        Assert.Equal(new UsageImportResult(1, 0, 0), await Upload(owner.Id, owner.Login, first));
        Assert.Equal(new UsageImportResult(0, 0, 1), await Upload(owner.Id, owner.Login, first));
        var newer = Batch(device, "2025-03-02T11:00:00+00:00", DayOf(total: 700, apps: ("example.synthetic.reader", 700)));
        Assert.Equal(new UsageImportResult(0, 1, 0), await Upload(owner.Id, owner.Login, newer));
        // The older upload arrives late, as from a saved offline queue.
        Assert.Equal(new UsageImportResult(0, 0, 1), await Upload(owner.Id, owner.Login, first));

        using var _ = DbFixture.As(owner.Login);
        var app = Assert.Single(
            Parse(await fx.Get<WellnessTools>().GetAppUsage(from: Day, to: Day))
                .GetProperty("devices")[0].GetProperty("usage").GetProperty("apps").EnumerateArray()
        );
        Assert.Equal(700, app.GetProperty("seconds").GetInt64());
    }

    /// <summary>Totals, app and category breakdowns stay per device unless combining is asked for.</summary>
    [DbFact]
    public async Task Queries_keep_devices_apart_unless_combined()
    {
        var owner = fx.NewPerson("UsageQuery");
        await Upload(owner.Id, owner.Login, Batch(Guid.NewGuid(), Collected, DayOf()));
        await Upload(owner.Id, owner.Login, Batch(Guid.NewGuid(), Collected, DayOf()));
        using var _ = DbFixture.As(owner.Login);
        var tools = fx.Get<WellnessTools>();

        var apart = Parse(await tools.GetScreenTime(from: Day, to: Day));
        Assert.Equal(2, apart.GetProperty("devices").GetArrayLength());
        Assert.False(apart.TryGetProperty("combined", out var none) && none.ValueKind != JsonValueKind.Null);

        var combined = Parse(await tools.GetScreenTime(from: Day, to: Day, combineDevices: true));
        Assert.Equal(1800, combined.GetProperty("combined").GetProperty("totalSeconds").GetInt64());

        var categories = Parse(await tools.GetAppUsage(from: Day, to: Day, groupBy: "category", combineDevices: true))
            .GetProperty("combined").GetProperty("categories").EnumerateArray()
            .ToDictionary(c => c.GetProperty("category").GetString()!, c => c.GetProperty("seconds").GetInt64());
        Assert.Equal(1200, categories["uncategorized"]);
        Assert.Equal(600, categories["game"]);

        var top = Parse(await tools.GetAppUsage(from: Day, to: Day, limit: 1, combineDevices: true))
            .GetProperty("combined").GetProperty("apps");
        Assert.Equal("example.synthetic.reader", Assert.Single(top.EnumerateArray()).GetProperty("package").GetString());

        var empty = Parse(await tools.GetScreenTime(from: "2025-04-01", to: "2025-04-07", combineDevices: true));
        Assert.Equal(0, empty.GetProperty("combined").GetProperty("days").GetArrayLength());
    }

    /// <summary>A guardian reads and deletes a child's usage with a log entry; anyone else is refused and logged.</summary>
    [DbFact]
    public async Task Only_the_person_and_their_guardian_can_read_or_delete()
    {
        var child = fx.NewPerson("UsageChild");
        var stranger = fx.NewPerson("UsageStranger");
        var guardian = NewGuardian(out var guardianLogin, child.Id);
        var device = Guid.NewGuid();
        await Upload(child.Id, child.Login, Batch(device, Collected, DayOf()));
        var tools = fx.Get<WellnessTools>();

        using (DbFixture.As(stranger.Login))
        {
            var read = await Assert.ThrowsAsync<McpException>(() => tools.GetScreenTime(person: child.Name, from: Day, to: Day));
            Assert.Contains("do not have access", read.Message);
            await Assert.ThrowsAsync<McpException>(() => tools.ListUsageDevices(child.Name));
            var delete = await Assert.ThrowsAsync<McpException>(() => tools.DeleteUsageDevice(device));
            Assert.Contains("list_usage_devices", delete.Message);
            var mine = Parse(await tools.GetScreenTime(from: Day, to: Day));
            Assert.Equal(0, mine.GetProperty("devices").GetArrayLength());
            var other = await Assert.ThrowsAsync<McpException>(() => tools.GetScreenTime(deviceId: device, from: Day, to: Day));
            Assert.Contains("not one of this person's devices", other.Message);
        }

        using (DbFixture.As(guardianLogin))
        {
            var read = Parse(await tools.GetScreenTime(person: child.Name, from: Day, to: Day));
            Assert.Equal(900, read.GetProperty("devices")[0].GetProperty("usage").GetProperty("totalSeconds").GetInt64());
            Assert.Equal(1, Parse(await tools.DeleteUsageDevice(device)).GetProperty("deletedDays").GetInt32());
        }

        await using var core = fx.Core();
        var log = await core.AccessLog.Where(l => l.SubjectId == child.Id && l.Domain == "wellness").ToListAsync();
        Assert.Contains(log, l => l.CallerPersonId == stranger.Id && l.Outcome == "denied");
        Assert.Contains(log, l => l.CallerPersonId == guardian && l.Outcome == "allowed");
        Assert.Contains(log, l => l.CallerPersonId == guardian && l.Outcome == "deleted" && l.Count == 1);
    }

    /// <summary>A second person cannot upload to someone's device, and a removed device cannot quietly come back.</summary>
    [DbFact]
    public async Task A_device_belongs_to_one_person_and_stays_removed()
    {
        var owner = fx.NewPerson("UsageOwner");
        var other = fx.NewPerson("UsageOther");
        var device = Guid.NewGuid();
        await Upload(owner.Id, owner.Login, Batch(device, Collected, DayOf()));

        var shared = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Upload(other.Id, other.Login, Batch(device, Collected, DayOf("2025-02-28"))));
        Assert.Contains("another household member", shared.Message);

        using (DbFixture.As(owner.Login))
            await fx.Get<WellnessTools>().DeleteUsageDevice(device);
        var removed = await Assert.ThrowsAsync<ToolException>(() =>
            Upload(owner.Id, owner.Login, Batch(device, "2025-03-03T00:00:00+00:00", DayOf())));
        Assert.Contains("Register as a new phone", removed.Message);

        using var _ = DbFixture.As(owner.Login);
        var listed = Parse(await fx.Get<WellnessTools>().ListUsageDevices()).GetProperty("devices")[0];
        Assert.True(listed.GetProperty("removed").GetBoolean());
        Assert.False(listed.TryGetProperty("firstDay", out var day) && day.ValueKind != JsonValueKind.Null);
    }

    /// <summary>A revoked Usage Access report updates the device's state and keeps its history.</summary>
    [DbFact]
    public async Task A_revoked_report_changes_status_and_keeps_history()
    {
        var owner = fx.NewPerson("UsageRevoked");
        var device = Guid.NewGuid();
        await Upload(owner.Id, owner.Login, Batch(device, Collected, DayOf()));
        await Upload(owner.Id, owner.Login, Batch(device, "2025-03-04T00:00:00+00:00") with { UsageAccess = "revoked" });

        using var _ = DbFixture.As(owner.Login);
        var listed = Parse(await fx.Get<WellnessTools>().ListUsageDevices()).GetProperty("devices")[0];
        Assert.Equal("revoked", listed.GetProperty("usageAccess").GetString());
        Assert.Equal(Day, listed.GetProperty("lastDay").GetString());
    }

    /// <summary>Each rejection names the field and the next step, before anything is stored.</summary>
    [Fact]
    public void Invalid_uploads_are_rejected_with_the_cause()
    {
        var good = Batch(Guid.NewGuid(), Collected, DayOf());
        var day = DayOf();
        var app = new AppUsageUpload("example.synthetic.app", 5, null, null);
        UsageBatch With(UsageDayUpload changed) => good with { Days = [changed] };
        var cases = new (UsageBatch Batch, string Cause)[]
        {
            (good with { SourceSystem = "other" }, "sourceSystem"),
            (good with { CollectorVersion = "" }, "collectorVersion"),
            (good with { DeviceId = Guid.Empty }, "deviceId"),
            (good with { DeviceLabel = "a\nb" }, "deviceLabel"),
            (good with { UsageAccess = "maybe" }, "usageAccess"),
            (good with { TimeZone = "bad zone" }, "timeZone"),
            (good with { CollectedAt = "2025-03-02T10:00:00" }, "collectedAt"),
            (good with { CollectedAt = "2099-01-01T00:00:00+00:00" }, "future"),
            (good with { Days = null }, "days"),
            (good with { UsageAccess = "revoked" }, "revoked"),
            (good with { Days = [day, day] }, "distinct"),
            (good with { Days = [null] }, "null"),
            (With(day with { Start = "2025-02-28T00:00:00+00:00" }), ".start"),
            (With(day with { End = day.Start }), ".end"),
            (With(day with { End = "2025-03-01T05:00:00+00:00" }), ".end"),
            (With(day with { TotalSeconds = 100_000 }), "totalSeconds"),
            (With(day with { Apps = null }), ".apps"),
            (With(day with { Apps = [app with { Package = "not a package" }] }), ".package"),
            (With(day with { Apps = [app, app] }), ".package"),
            (With(day with { Apps = [app with { Seconds = 0 }] }), ".seconds"),
            (With(day with { Apps = [app with { Seconds = 901 }] }), ".seconds"),
            (With(day with { Apps = [app with { Label = " " }] }), ".label"),
            (With(day with { Apps = [app with { Category = "other" }] }), ".category"),
        };
        foreach (var (batch, cause) in cases)
        {
            var error = Assert.Throws<ToolException>(() => UsageImporter.Validate(batch, DateTimeOffset.UtcNow));
            Assert.Contains(cause, error.Message);
            Assert.Contains("nothing was stored", error.Message);
        }
    }

    /// <summary>A 23-hour daylight-saving day and a day still in progress are accepted.</summary>
    [Fact]
    public void Short_and_in_progress_days_are_accepted()
    {
        var spring = DayOf("2025-03-09") with { Start = "2025-03-09T00:00:00-05:00", End = "2025-03-10T00:00:00-04:00" };
        var today = DayOf("2025-03-10") with { Start = "2025-03-10T00:00:00-04:00", End = "2025-03-10T01:00:00-04:00", Complete = false };
        var (_, days) = UsageImporter.Validate(
            Batch(Guid.NewGuid(), "2025-03-10T05:00:00+00:00", spring, today),
            DateTimeOffset.UtcNow
        );
        Assert.Equal(2, days.Count);
    }

    /// <summary>The upload route requires a session and write access, and refuses unknown fields.</summary>
    [DbFact]
    public async Task Upload_route_checks_the_session_and_payload()
    {
        var owner = fx.NewPerson("UsageHttp");
        var login = owner.Login.Split('|', 2);
        DefaultHttpContext Request(string json, string access = "write", bool session = true)
        {
            var context = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(
                    new ClaimsIdentity(
                        [new("iss", login[0]), new("sub", login[1]), new(GatewayPolicy.AccessClaim, access)],
                        "test"
                    )
                ),
            };
            context.Request.Scheme = "https";
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
            context.Request.ContentLength = context.Request.Body.Length;
            if (session)
                context.Features.Set(new MobileSession(Guid.NewGuid(), owner.Id, Guid.NewGuid()));
            return context;
        }
        async Task<int> Status(HttpContext context) =>
            ((IStatusCodeHttpResult)await UsageEndpoint.ImportAsync(context, Importer)).StatusCode!.Value;
        var json = JsonSerializer.Serialize(Batch(Guid.NewGuid(), Collected, DayOf()), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(401, await Status(Request(json, session: false)));
        Assert.Equal(403, await Status(Request(json, access: "read")));
        Assert.Equal(400, await Status(Request("{\"notification\":\"x\"}")));
        Assert.Equal(200, await Status(Request(json)));
    }
}
