using System.Data;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sailfold.Core.Tools;
using Sailfold.Data;

namespace Sailfold.Gateway;

internal sealed record LocationMode(string Mode, Guid? Revision);
internal sealed record LocationPoint(double Latitude, double Longitude, double AccuracyMeters);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LocationReport(
    Guid Revision, string Mode, string State, DateTimeOffset ObservedAt,
    double? Latitude, double? Longitude, double? AccuracyMeters);
internal sealed record LocationMember(Guid Id, string Name);
internal sealed record LocationPlace(Guid Id, string Name, double Latitude, double Longitude, bool Owned);
internal sealed record LocationGrant(Guid Id, string Member, string Purpose, string? Place, DateTimeOffset? ExpiresAt);
internal sealed record LocationCollectionPolicy(int IntervalSeconds = 300, int DistanceMeters = 0)
{
    internal static LocationCollectionPolicy From(IConfiguration? configuration)
    {
        var interval = configuration?.GetValue<int?>("Gateway:Location:IntervalSeconds") ?? 300;
        var distance = configuration?.GetValue<int?>("Gateway:Location:DistanceMeters") ?? 0;
        if (interval is < 120 or > 1800 || distance is < 0 or > 1000)
            throw new ToolException("Location update settings are outside the permitted ranges. Ask the server operator to set Gateway:Location:IntervalSeconds to 120–1800 and Gateway:Location:DistanceMeters to 0–1000.");
        return new(interval, distance);
    }
}
internal sealed record LocationReading(
    Guid PersonId, string Name, string Status, LocationPoint? Point, DateTimeOffset? ObservedAt,
    DateTimeOffset? ReceivedAt, string? Device, string? CollectionMode);
internal sealed record HouseholdLocationView(
    LocationMode Sharing, IReadOnlyList<LocationReading> Members, IReadOnlyList<LocationPlace> Places,
    IReadOnlyList<LocationMember> ShareWith, IReadOnlyList<LocationGrant> Grants,
    IReadOnlyList<LocationGrant> FeatureGrants, LocationCollectionPolicy CollectionPolicy);
internal sealed record LocationProximity(
    string Purpose, Guid GrantId, string Status, string? Result, string? Source, DateTimeOffset? ObservedAt,
    DateTimeOffset? ReceivedAt, double? AccuracyMeters);

internal sealed class HouseholdLocationService(CoreDbContext db, TimeProvider clock, LocationCollectionPolicy? policy = null)
{
    internal const string Domain = "location";
    internal const string MapPurpose = "map";
    internal const string Off = "off";
    internal const string Paused = "paused";
    internal const string Foreground = "while-using";
    internal const string Background = "background";
    internal const string Observed = "observed";
    internal const string Denied = "permission-denied";
    internal const string Unavailable = "unavailable";
    internal const double ProximityRadiusMeters = 1000;

    private const string MapDomain = "location-map";
    private const string FeaturePrefix = "location-feature-";
    private static readonly TimeSpan RecentFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan OfflineAfter = TimeSpan.FromHours(1);
    private static readonly TimeSpan MaxReportAge = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxClockLead = TimeSpan.FromMinutes(2);

    private sealed record StoredReading(
        Guid PersonId, string Name, string? Mode, string? State, DateTimeOffset? ObservedAt,
        DateTimeOffset? ReceivedAt, string? Device, bool DeviceActive, double? Latitude,
        double? Longitude, double? AccuracyMeters);
    private sealed record Consent(string Mode, Guid Revision);

    internal async Task<HouseholdLocationView> ReadAsync(HouseholdCaller caller, CancellationToken ct)
    {
        var owner = caller.PersonId!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var consent = await ReadConsentAsync(owner, ct);
        var now = clock.GetUtcNow();
        var allowed = await db.AccessGrants.AsNoTracking()
            .Where(g => g.GranteeId == owner && g.Domain == MapDomain && g.Level == "read"
                && g.IncludesSensitive
                && g.CreatedBy == g.SubjectId && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now))
            .Select(g => g.SubjectId)
            .Distinct()
            .ToListAsync(ct);
        var readings = await Readings().Where(r => r.PersonId == owner
            || allowed.Contains(r.PersonId) && r.Mode != null && r.Mode != Off)
            .OrderBy(r => r.Name).ToListAsync(ct);
        var members = readings.Select(r => ToReading(r, now)).ToArray();
        // Looking at your own point is not a disclosure, and clients read every minute.
        foreach (var reading in members.Where(m => m.PersonId != owner))
            await HouseholdAccess.WriteAccessLogAsync(db, caller, reading.PersonId, Domain,
                HouseholdLocationTools.ReadTool, "allowed", reading.Point is null ? 0 : 1);

        var eligible = await db.DataSubjects.AsNoTracking()
            .Where(p => p.Kind == DataSubjectKind.Person && p.Id != owner
                && db.PersonAccounts.Any(a => a.PersonId == p.Id))
            .OrderBy(p => p.DisplayName).Select(p => new LocationMember(p.Id, p.DisplayName)).ToListAsync(ct);
        var places = await db.NamedLocations.AsNoTracking().Where(p => p.OwnerPersonId == owner || p.IsShared)
            .OrderBy(p => p.Name).Select(p => new LocationPlace(p.Id, p.Name, p.Latitude, p.Longitude, p.OwnerPersonId == owner))
            .ToListAsync(ct);
        var outgoing = await (
            from grant in db.AccessGrants.AsNoTracking()
            join member in db.DataSubjects.AsNoTracking() on grant.GranteeId equals member.Id
            where grant.SubjectId == owner && grant.CreatedBy == owner && grant.Level == "read"
                && (grant.Domain == MapDomain || grant.Domain.StartsWith(FeaturePrefix))
                && grant.RevokedAt == null && (grant.ExpiresAt == null || grant.ExpiresAt > now)
            orderby member.DisplayName
            select new { grant.Id, Member = member.DisplayName, grant.Domain, grant.ExpiresAt }
        ).ToListAsync(ct);
        var placeNames = await db.Database.SqlQuery<GrantPlace>(
            $"""
            SELECT s.grant_id AS "GrantId", p.name AS "Name"
            FROM core.location_grant_place s JOIN weather.location p ON p.id = s.place_id
            WHERE p.owner_person_id = {owner}
            """).ToDictionaryAsync(p => p.GrantId, p => p.Name, ct);
        var grants = outgoing.Where(g => g.Domain == MapDomain || placeNames.ContainsKey(g.Id))
            .Select(g => new LocationGrant(g.Id, g.Member, Purpose(g.Domain), placeNames.GetValueOrDefault(g.Id), g.ExpiresAt))
            .ToList();
        var featureGrants = await db.Database.SqlQuery<LocationGrant>(
            $"""
            SELECT g.id AS "Id", p.display_name AS "Member",
                substring(g.domain from length({FeaturePrefix}) + 1) AS "Purpose",
                l.name AS "Place", g.expires_at AS "ExpiresAt"
            FROM core.access_grant g
            JOIN core.data_subject p ON p.id = g.subject_id
            JOIN core.location_sharing c ON c.owner_person_id = g.subject_id AND c.mode <> 'off'
            JOIN core.location_grant_place s ON s.grant_id = g.id
            JOIN weather.location l ON l.id = s.place_id AND l.owner_person_id = g.subject_id
            WHERE g.grantee_id = {owner} AND g.created_by = g.subject_id AND g.level = 'read'
                AND starts_with(g.domain, {FeaturePrefix}) AND NOT g.includes_sensitive AND g.revoked_at IS NULL
                AND (g.expires_at IS NULL OR g.expires_at > {now})
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(new(consent?.Mode ?? Off, consent?.Revision), members, places, eligible,
            consent is null || consent.Mode == Off ? [] : grants, featureGrants, policy ?? new());
    }

    internal async Task<LocationMode> SetModeAsync(HouseholdCaller caller, string mode, Guid? expectedRevision, CancellationToken ct)
    {
        if (mode is not (Off or Paused or Foreground or Background))
            throw new ArgumentException("Location sharing mode is unknown. Select Off, Paused, While using or Background sharing.");
        var owner = caller.PersonId!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = await LockConsentAsync(owner, ct);
        if (current?.Mode == mode)
            return new(mode, current.Revision);
        if (current?.Revision != expectedRevision)
            throw new ToolException("Location sharing changed on another device. Refresh Household Location before changing it again.");
        var revision = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO core.location_sharing (owner_person_id, mode, revision)
            VALUES ({owner}, {mode}, {revision})
            ON CONFLICT (owner_person_id) DO UPDATE SET mode = EXCLUDED.mode, revision = EXCLUDED.revision
            """, ct);
        await db.Database.ExecuteSqlAsync($"DELETE FROM core.location_observation WHERE owner_person_id = {owner}", ct);
        if (mode == Off || current is null)
        {
            var grants = await db.AccessGrants.Where(g => g.SubjectId == owner
                && (g.Domain == MapDomain || g.Domain.StartsWith(FeaturePrefix)) && g.RevokedAt == null).ToListAsync(ct);
            foreach (var grant in grants)
                Revoke(grant, owner);
        }
        await HouseholdAccess.WriteAccessLogAsync(db, caller, owner, Domain,
            HouseholdLocationTools.ModeTool, mode, 0);
        await tx.CommitAsync(ct);
        return new(mode, revision);
    }

    internal async Task<bool> ReportAsync(MobileSession session, LocationReport report, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        Validate(report, now);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = await LockConsentAsync(session.PersonId, ct);
        if (current is null || current.Mode != report.Mode || current.Revision != report.Revision)
            throw new UnauthorizedAccessException("Location sharing mode or consent changed. Discard queued location and reopen Household Location.");
        var changed = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO core.location_observation
                (owner_person_id, session_id, state, observed_at, received_at, latitude, longitude, accuracy_meters)
            SELECT {session.PersonId}, s.id, {report.State}, {report.ObservedAt.ToUniversalTime()}, {now},
                {report.Latitude}, {report.Longitude}, {report.AccuracyMeters}
            FROM mobile.session s JOIN core.person_account a ON a.id = s.account_id AND a.person_id = s.person_id
            WHERE s.id = {session.Id} AND s.account_id = {session.AccountId} AND s.person_id = {session.PersonId}
                AND s.revoked_at IS NULL
            FOR SHARE OF s
            ON CONFLICT (owner_person_id) DO UPDATE SET session_id = EXCLUDED.session_id,
                state = EXCLUDED.state, observed_at = EXCLUDED.observed_at, received_at = EXCLUDED.received_at,
                latitude = EXCLUDED.latitude, longitude = EXCLUDED.longitude, accuracy_meters = EXCLUDED.accuracy_meters
            WHERE core.location_observation.observed_at < EXCLUDED.observed_at
                OR (core.location_observation.observed_at = EXCLUDED.observed_at
                    AND core.location_observation.session_id = EXCLUDED.session_id
                    AND core.location_observation.state = 'observed' AND EXCLUDED.state <> 'observed')
            """, ct);
        await tx.CommitAsync(ct);
        return changed == 1;
    }

    internal async Task<Guid> GrantAsync(
        HouseholdCaller caller, Guid member, string purpose, Guid? placeId, CancellationToken ct)
    {
        var domain = GrantDomain(purpose);
        var owner = caller.PersonId!.Value;
        if (member == owner || !await db.PersonAccounts.AnyAsync(a => a.PersonId == member, ct))
            throw new ArgumentException("The location recipient must be another signed-in household member. Choose a member from the sharing list.");
        if (purpose == MapPurpose && placeId is not null || purpose != MapPurpose && placeId is null)
            throw new ArgumentException("Map access applies to the current observation. Feature access requires one of your saved places. Review the selected purpose and place.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var consent = await LockConsentAsync(owner, ct);
        if (consent is null || consent.Mode == Off)
            throw new UnauthorizedAccessException("Location sharing is off. Choose a collection mode before creating a location grant.");
        if (placeId is { } place && !await db.NamedLocations.AnyAsync(
            p => p.Id == place && p.OwnerPersonId == owner, ct))
            throw new ArgumentException("This saved place is missing or belongs to another person. Select a saved place you own.");

        var now = clock.GetUtcNow();
        var active = await db.AccessGrants.Where(g => g.SubjectId == owner && g.GranteeId == member
            && g.Domain == domain && g.CreatedBy == owner && g.Level == "read"
            && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now)).ToListAsync(ct);
        var matching = placeId is null ? active.Select(g => g.Id).ToList()
            : await db.Database.SqlQuery<Guid>(
                $"SELECT grant_id AS \"Value\" FROM core.location_grant_place WHERE place_id = {placeId}"
            ).Where(id => active.Select(g => g.Id).ToArray().Contains(id)).ToListAsync(ct);
        if (matching.Count != 0)
            return matching[0];

        var grant = new AccessGrant
        {
            SubjectId = owner, GranteeId = member, Domain = domain, CreatedBy = owner, CreatedAt = now,
            IncludesSensitive = purpose == MapPurpose,
        };
        db.AccessGrants.Add(grant);
        HouseholdAccess.RecordGrantEvent(db, grant, "created", owner);
        await db.SaveChangesAsync(ct);
        if (placeId is not null)
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO core.location_grant_place (grant_id, place_id) VALUES ({grant.Id}, {placeId})", ct);
        await tx.CommitAsync(ct);
        return grant.Id;
    }

    internal async Task RevokeAsync(HouseholdCaller caller, Guid id, CancellationToken ct)
    {
        var owner = caller.PersonId!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockConsentAsync(owner, ct);
        var grant = await db.AccessGrants.SingleOrDefaultAsync(g => g.Id == id && g.SubjectId == owner
            && g.CreatedBy == owner && (g.Domain == MapDomain || g.Domain.StartsWith(FeaturePrefix)), ct);
        if (grant is null)
            throw new UnauthorizedAccessException("This location grant does not belong to you or was removed. Refresh your location grants.");
        if (grant.RevokedAt is null)
        {
            Revoke(grant, owner);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    internal async Task<LocationProximity> ProximityAsync(HouseholdCaller caller, Guid grantId, string purpose, CancellationToken ct)
    {
        if (purpose == MapPurpose)
            throw new ArgumentException("Proximity requires a feature grant. Select Pulse, Weather or Automations.");
        var domain = GrantDomain(purpose);
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var authorized = await db.AccessGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == grantId
            && g.GranteeId == caller.PersonId && g.CreatedBy == g.SubjectId && g.Domain == domain && g.Level == "read" && !g.IncludesSensitive
            && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now), ct);
        var place = authorized is null ? null : await db.Database.SqlQuery<ProximityPlace>(
            $"""
            SELECT p.latitude AS "Latitude", p.longitude AS "Longitude"
            FROM core.location_grant_place s JOIN weather.location p ON p.id = s.place_id
            WHERE s.grant_id = {grantId} AND p.owner_person_id = {authorized.SubjectId}
            """).SingleOrDefaultAsync(ct);
        if (authorized is null || place is null)
        {
            await HouseholdAccess.WriteAccessLogAsync(db, caller, null, domain,
                HouseholdLocationTools.ProximityTool, "denied", 0);
            await tx.CommitAsync(ct);
            throw new UnauthorizedAccessException("There is no active location grant for this feature and saved place. Ask the location owner to approve that purpose.");
        }
        var row = await Readings().SingleAsync(r => r.PersonId == authorized.SubjectId, ct);
        var reading = ToReading(row, now);
        var point = reading.Status == "recent" ? reading.Point : null;
        var result = point is null ? null : Near(point, place.Latitude, place.Longitude);
        await HouseholdAccess.WriteAccessLogAsync(db, caller, row.PersonId, domain,
            HouseholdLocationTools.ProximityTool, "allowed", result is null ? 0 : 1);
        await tx.CommitAsync(ct);
        return new(purpose, grantId, reading.Status, result,
            reading.ObservedAt is null ? null : "registered-device",
            reading.ObservedAt, reading.ReceivedAt, reading.Point?.AccuracyMeters);
    }

    private sealed record GrantPlace(Guid GrantId, string Name);
    private sealed record ProximityPlace(double Latitude, double Longitude);

    private IQueryable<StoredReading> Readings() => db.Database.SqlQuery<StoredReading>(
        $"""
        SELECT p.id AS "PersonId", p.display_name AS "Name", c.mode AS "Mode",
            o.state AS "State", o.observed_at AS "ObservedAt", o.received_at AS "ReceivedAt",
            s.label AS "Device", (s.revoked_at IS NULL AND a.id IS NOT NULL) AS "DeviceActive",
            o.latitude AS "Latitude", o.longitude AS "Longitude", o.accuracy_meters AS "AccuracyMeters"
        FROM core.data_subject p
        LEFT JOIN core.location_sharing c ON c.owner_person_id = p.id
        LEFT JOIN core.location_observation o ON o.owner_person_id = p.id
        LEFT JOIN mobile.session s ON s.id = o.session_id AND s.person_id = p.id
        LEFT JOIN core.person_account a ON a.id = s.account_id AND a.person_id = p.id
        WHERE p.kind = 'Person'
        """);

    private async Task<Consent?> LockConsentAsync(Guid owner, CancellationToken ct)
    {
        await db.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM core.data_subject WHERE id = {owner} FOR UPDATE"
        ).ToListAsync(ct);
        return await ReadConsentAsync(owner, ct);
    }

    private Task<Consent?> ReadConsentAsync(Guid owner, CancellationToken ct) =>
        db.Database.SqlQuery<Consent>(
            $"SELECT mode AS \"Mode\", revision AS \"Revision\" FROM core.location_sharing WHERE owner_person_id = {owner}"
        ).SingleOrDefaultAsync(ct);

    private void Revoke(AccessGrant grant, Guid owner)
    {
        grant.RevokedAt = clock.GetUtcNow();
        grant.RevokedBy = owner;
        HouseholdAccess.RecordGrantEvent(db, grant, "revoked", owner);
    }

    private static string GrantDomain(string purpose) => purpose switch
    {
        MapPurpose => MapDomain,
        "pulse" or "weather" or "automation" => FeaturePrefix + purpose,
        _ => throw new ArgumentException("Location grant purpose is unknown. Select Map, Pulse, Weather or Automations."),
    };

    private static string Purpose(string domain) => domain == MapDomain ? MapPurpose : domain[FeaturePrefix.Length..];

    internal static void Validate(LocationReport report, DateTimeOffset now)
    {
        if (report.Revision == Guid.Empty || report.Mode is not (Foreground or Background))
            throw new ArgumentException("The location report has no active collection mode or consent revision. Open Household Location to refresh sharing.");
        if (report.ObservedAt < now - MaxReportAge || report.ObservedAt > now + MaxClockLead)
            throw new ArgumentException("The location report is too old or ahead of the server clock. Check the phone clock and collect a fresh observation.");
        if (report.State == Observed && report.Latitude is >= -90 and <= 90
            && report.Longitude is >= -180 and <= 180 && report.AccuracyMeters is > 0 and <= 100_000)
            return;
        if (report.State is Denied or Unavailable && report.Latitude is null
            && report.Longitude is null && report.AccuracyMeters is null)
            return;
        throw new ArgumentException("The report has an invalid state, point or horizontal accuracy. Send a valid observation, or send permission-denied or unavailable with no point.");
    }

    internal static string Freshness(DateTimeOffset observedAt, DateTimeOffset now) =>
        now - observedAt <= RecentFor ? "recent" : now - observedAt <= OfflineAfter ? "stale" : "offline";

    private static LocationReading ToReading(StoredReading row, DateTimeOffset now)
    {
        var status = row.Mode switch
        {
            null or Off => Off,
            Paused => Paused,
            _ when row.State is null => Unavailable,
            _ when !row.DeviceActive => "device-unregistered",
            _ when row.State != Observed => row.State,
            _ => Freshness(row.ObservedAt!.Value, now),
        };
        var point = status is "recent" or "stale"
            ? new LocationPoint(row.Latitude!.Value, row.Longitude!.Value, row.AccuracyMeters!.Value)
            : null;
        var exposeMetadata = status is not (Off or Paused or "device-unregistered");
        return new(row.PersonId, row.Name, status, point, exposeMetadata ? row.ObservedAt : null,
            exposeMetadata ? row.ReceivedAt : null, exposeMetadata ? row.Device : null, exposeMetadata ? row.Mode : null);
    }

    internal static string Near(LocationPoint point, double latitude, double longitude)
    {
        static double Radians(double value) => value * Math.PI / 180;
        var halfLat = Math.Sin(Radians(latitude - point.Latitude) / 2);
        var halfLon = Math.Sin(Radians(longitude - point.Longitude) / 2);
        var haversine = halfLat * halfLat + Math.Cos(Radians(point.Latitude))
            * Math.Cos(Radians(latitude)) * halfLon * halfLon;
        var distance = 6_371_008.8 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
        if (distance + point.AccuracyMeters <= ProximityRadiusMeters)
            return "within";
        return distance - point.AccuracyMeters > ProximityRadiusMeters ? "outside" : "uncertain";
    }
}
