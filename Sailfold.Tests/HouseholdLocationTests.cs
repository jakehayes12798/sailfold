using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>Tests consent, revocation and data minimization with real Gateway storage and synthetic members.</summary>
public sealed class HouseholdLocationTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 4, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string Move = HouseholdLocationService.Foreground;

    /// <summary>Validates all shapes without putting coordinate values in returned errors.</summary>
    [Fact]
    public void Reports_validate_consent_time_state_and_point()
    {
        var good = Point(Guid.NewGuid(), Now);
        HouseholdLocationService.Validate(good, Now);
        HouseholdLocationService.Validate(good with
        {
            State = "permission-denied", Latitude = null, Longitude = null, AccuracyMeters = null,
        }, Now);
        foreach (var (report, error) in new (LocationReport, string)[]
        {
            (good with { Revision = Guid.Empty }, "revision"),
            (good with { Mode = "paused" }, "mode"),
            (good with { ObservedAt = Now.AddDays(-2) }, "fresh observation"),
            (good with { ObservedAt = Now.AddMinutes(3) }, "phone clock"),
            (good with { Latitude = 92.00123 }, "horizontal accuracy"),
            (good with { Longitude = double.NaN }, "horizontal accuracy"),
            (good with { Longitude = 181 }, "horizontal accuracy"),
            (good with { AccuracyMeters = 0 }, "horizontal accuracy"),
            (good with { AccuracyMeters = 100001 }, "horizontal accuracy"),
            (good with { AccuracyMeters = null }, "horizontal accuracy"),
            (good with { State = "permission-denied" }, "no point"),
            (good with { State = "unknown" }, "invalid state"),
        })
        {
            var refusal = Assert.Throws<ArgumentException>(() => HouseholdLocationService.Validate(report, Now));
            Assert.Contains(error, refusal.Message);
            Assert.DoesNotContain("92.00123", refusal.Message);
        }
    }

    /// <summary>No minimum distance by default, so a stationary phone keeps reporting at the interval.</summary>
    [Fact]
    public void Collection_has_no_minimum_distance_by_default()
    {
        Assert.Equal(0, new LocationCollectionPolicy().DistanceMeters);
        Assert.Equal(0, LocationCollectionPolicy.From(null).DistanceMeters);
    }

    /// <summary>A read logs each other member it returns and nothing for the caller's own observation.</summary>
    [DbFact]
    public async Task Reads_are_logged_for_other_members_only()
    {
        var owner = NewMember();
        var viewer = NewMember();
        await using var db = fx.Core();
        var service = new HouseholdLocationService(db, new Clock());
        await service.SetModeAsync(owner, Move, null, Ct);
        await service.GrantAsync(owner, viewer.PersonId!.Value, "map", null, Ct);

        await service.ReadAsync(viewer, Ct);

        var reads = await db.AccessLog.Where(l => l.Tool == HouseholdLocationTools.ReadTool
            && (l.SubjectId == owner.PersonId || l.SubjectId == viewer.PersonId)).ToListAsync();
        Assert.Equal(owner.PersonId, Assert.Single(reads).SubjectId);
    }

    /// <summary>Freshness thresholds and accuracy boundaries produce conservative states.</summary>
    [Fact]
    public void Observed_time_and_accuracy_control_freshness_and_proximity()
    {
        Assert.Equal("recent", HouseholdLocationService.Freshness(Now.AddMinutes(-10), Now));
        Assert.Equal("stale", HouseholdLocationService.Freshness(Now.AddMinutes(-11), Now));
        Assert.Equal("offline", HouseholdLocationService.Freshness(Now.AddHours(-2), Now));
        Assert.Equal("within", HouseholdLocationService.Near(new(0, 179.999, 20), 0, -179.999));
        Assert.Equal("outside", HouseholdLocationService.Near(new(0, 0, 50), 0, .02));
        Assert.Equal("uncertain", HouseholdLocationService.Near(new(0, 0, 150), 0, .009));
    }

    /// <summary>An observation needs current owner consent and its registered device, and late retries never overwrite it.</summary>
    [DbFact]
    public async Task Observation_retries_permissions_and_replaced_devices()
    {
        var owner = NewMember();
        await using var db = fx.Core();
        var time = new Clock();
        var service = new HouseholdLocationService(db, time);
        var phone = await Register(db, owner);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ReportAsync(phone, Point(Guid.NewGuid(), Now), Ct));
        Assert.Contains("Discard queued location", denied.Message);

        var sharing = await service.SetModeAsync(owner, Move, null, Ct);
        var first = Point(sharing.Revision!.Value, Now);
        Assert.True(await service.ReportAsync(phone, first, Ct));
        Assert.False(await service.ReportAsync(phone, first, Ct));
        Assert.False(await service.ReportAsync(phone, first with { ObservedAt = Now.AddSeconds(-1), Latitude = 42 }, Ct));
        time.Current = Now.AddMinutes(11);
        var marked = Assert.Single((await service.ReadAsync(owner, Ct)).Members);
        Assert.Equal("stale", marked.Status);
        Assert.Equal(first.Latitude, marked.Point!.Latitude);
        Assert.Equal(Now, marked.ReceivedAt);

        var permission = first with
        {
            State = "permission-denied", ObservedAt = time.Current,
            Latitude = null, Longitude = null, AccuracyMeters = null,
        };
        Assert.True(await service.ReportAsync(phone, permission, Ct));
        Assert.False(await service.ReportAsync(phone, first, Ct));
        var declined = Assert.Single((await service.ReadAsync(owner, Ct)).Members);
        Assert.Equal("permission-denied", declined.Status);
        Assert.Null(declined.Point);

        await db.Database.ExecuteSqlAsync($"UPDATE mobile.session SET revoked_at = now() WHERE id = {phone.Id}", Ct);
        var disconnected = Assert.Single((await service.ReadAsync(owner, Ct)).Members);
        Assert.Equal("device-unregistered", disconnected.Status);
        var next = first with { ObservedAt = time.Current.AddSeconds(1) };
        Assert.False(await service.ReportAsync(phone, next, Ct));
        var replacement = await Register(db, owner, "replacement");
        Assert.True(await service.ReportAsync(replacement, next, Ct));
        Assert.Equal("recent", Assert.Single((await service.ReadAsync(owner, Ct)).Members).Status);

        var pause = await service.SetModeAsync(owner, "paused", sharing.Revision, Ct);
        var paused = Assert.Single((await service.ReadAsync(owner, Ct)).Members);
        Assert.Equal("paused", paused.Status);
        Assert.Null(paused.Point);
        await Assert.ThrowsAsync<ToolException>(() => service.SetModeAsync(owner, Move, sharing.Revision, Ct));
        await service.SetModeAsync(owner, Move, pause.Revision, Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ReportAsync(replacement, next, Ct));
    }

    /// <summary>Location and feature grants are distinct, owner-only and rechecked on each request.</summary>
    [DbFact]
    public async Task Grants_are_purpose_scoped_revocable_and_independent_of_places()
    {
        var owner = NewMember();
        var viewer = NewMember();
        var feature = NewMember();
        var stranger = NewMember();
        await using var db = fx.Core();
        var clock = new Clock();
        var service = new HouseholdLocationService(db, clock);
        var home = new NamedLocation { Name = "synthetic home", OwnerPersonId = owner.PersonId!.Value, IsShared = true };
        db.NamedLocations.Add(home);
        await db.SaveChangesAsync();
        Assert.Contains((await service.ReadAsync(stranger, Ct)).Places, p => p.Id == home.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GrantAsync(owner, viewer.PersonId!.Value, "map", null, Ct));

        var sharing = await service.SetModeAsync(owner, Move, null, Ct);
        var map = await service.GrantAsync(owner, viewer.PersonId!.Value, "map", null, Ct);
        Assert.Equal(map, await service.GrantAsync(owner, viewer.PersonId!.Value, "map", null, Ct));
        var scoped = await service.GrantAsync(owner, feature.PersonId!.Value, "pulse", home.Id, Ct);
        await Assert.ThrowsAsync<ArgumentException>(() => service.GrantAsync(owner, viewer.PersonId.Value, "map", home.Id, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GrantAsync(owner, viewer.PersonId.Value, "weather", null, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RevokeAsync(viewer, map, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ProximityAsync(viewer, map, "pulse", Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ProximityAsync(feature, scoped, "weather", Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ProximityAsync(stranger, scoped, "pulse", Ct));

        var phone = await Register(db, owner);
        var sample = Point(sharing.Revision!.Value, Now);
        Assert.True(await service.ReportAsync(phone, sample, Ct));
        var row = Assert.Single((await service.ReadAsync(viewer, Ct)).Members, p => p.PersonId == owner.PersonId);
        Assert.Equal(sample.Latitude, row.Point!.Latitude);
        Assert.DoesNotContain((await service.ReadAsync(stranger, Ct)).Members, p => p.PersonId == owner.PersonId);
        Assert.DoesNotContain((await service.ReadAsync(feature, Ct)).Members, p => p.PersonId == owner.PersonId);
        var result = await service.ProximityAsync(feature, scoped, "pulse", Ct);
        Assert.Equal("outside", result.Result);
        var json = JsonSerializer.Serialize(result, ToolJson.Options);
        Assert.DoesNotContain("latitude", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("longitude", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("21.13679", json);

        var paused = await service.SetModeAsync(owner, "paused", sharing.Revision, Ct);
        row = Assert.Single((await service.ReadAsync(viewer, Ct)).Members, p => p.PersonId == owner.PersonId);
        Assert.Equal("paused", row.Status);
        Assert.Null(row.Point);
        Assert.Null((await service.ProximityAsync(feature, scoped, "pulse", Ct)).Result);
        await service.RevokeAsync(owner, map, Ct);
        Assert.DoesNotContain((await service.ReadAsync(viewer, Ct)).Members, p => p.PersonId == owner.PersonId);
        await service.SetModeAsync(owner, "off", paused.Revision, Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ProximityAsync(feature, scoped, "pulse", Ct));
        Assert.Contains((await service.ReadAsync(viewer, Ct)).Places, p => p.Id == home.Id);
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"SELECT count(*)::int AS \"Value\" FROM core.location_observation WHERE owner_person_id = {owner.PersonId}").SingleAsync());
        var audit = await db.AccessLog.Where(l => l.Domain == "location" || l.Domain == "location-feature-pulse").ToListAsync();
        Assert.Contains(audit, l => l.SubjectId == owner.PersonId && l.Tool == HouseholdLocationTools.ReadTool);
        Assert.Contains(audit, l => l.Outcome == "denied" && l.Tool == HouseholdLocationTools.ProximityTool);
        Assert.DoesNotContain("21.13679", JsonSerializer.Serialize(audit));
    }

    /// <summary>An ordinary MCP connector may read but cannot consent or grant access for the member.</summary>
    [Fact]
    public async Task Gateway_keeps_explicit_consent_in_member_sessions()
    {
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        Assert.True(SessionToolFilter.Available(context.HttpContext, HouseholdLocationTools.ReadTool));
        Assert.True(GatewayPolicy.Allows("read", HouseholdLocationTools.ReadTool));
        Assert.False(SessionToolFilter.Available(context.HttpContext, HouseholdLocationTools.ModeTool));
        var tools = new HouseholdLocationTools(null!, context, new Clock());
        var denied = await Assert.ThrowsAsync<McpException>(() => tools.Grant(Guid.NewGuid(), "map", Ct));
        Assert.Contains("Sign in again", denied.Message);
    }

    private HouseholdCaller NewMember()
    {
        var record = fx.NewPerson();
        return new(record.Login, record.Id, null);
    }

    internal static async Task<MobileSession> Register(CoreDbContext db, HouseholdCaller member, string sid = "synthetic")
    {
        var login = member.Login.Split('|', 2);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("iss", login[0]), new Claim("sub", login[1]), new Claim("sid", sid)], "synthetic"));
        return Assert.IsType<MobileSession>(await MobileSession.CheckAsync(db, principal, "sid", "android", Ct));
    }

    private static LocationReport Point(Guid revision, DateTimeOffset observedAt) =>
        new(revision, Move, "observed", observedAt, 21.13679, -141.78326, 18);

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Current { get; set; } = Now;
        public override DateTimeOffset GetUtcNow() => Current;
    }
}
