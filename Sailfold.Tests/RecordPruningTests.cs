using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Retention pruning (ADR-0024): what each period removes, what stays, and which deletes are still refused.</summary>
public sealed class RecordPruningTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    // Each side of a period, a minute from the boundary. A year back is a calendar year, as PostgreSQL counts it.
    private static DateTimeOffset NinetyDaysAgo => DateTimeOffset.UtcNow.AddDays(-90);
    private static DateTimeOffset YearAgo => DateTimeOffset.UtcNow.AddYears(-1);

    private RecordPruning Pruning => new(fx.Get<IDbContextFactory<CoreDbContext>>());

    private SmartHomeDbContext SmartHome() => fx.Get<IDbContextFactory<SmartHomeDbContext>>().CreateDbContext();

    private async Task PruneAsync() => Assert.Empty((await Pruning.PruneAsync()).Failures);

    /// <summary>Finance runs go after 90 days unless a transaction still names them.</summary>
    [DbFact]
    public async Task Finance_runs_are_removed_after_90_days_unless_referenced()
    {
        var owner = fx.NewPerson();
        await using var db = fx.Finance();
        var item = new PlaidItem { SubjectId = owner.Id, ItemId = Guid.NewGuid().ToString("N") };
        var account = new FinanceAccount
        {
            SubjectId = owner.Id,
            PlaidItemId = item.Id,
            PlaidAccountId = Guid.NewGuid().ToString("N"),
            Name = "Example checking",
            Type = "depository",
        };
        Sailfold.Lens.Finance.Models.IngestRun Run(DateTimeOffset at) =>
            new() { SubjectId = owner.Id, PlaidItemId = item.Id, StartedAt = at };
        var expired = Run(NinetyDaysAgo - Minute);
        var recent = Run(NinetyDaysAgo + Minute);
        var referenced = Run(NinetyDaysAgo.AddDays(-300));
        db.PlaidItems.Add(item);
        await db.SaveChangesAsync();
        db.Accounts.Add(account);
        db.IngestRuns.AddRange(expired, recent, referenced);
        await db.SaveChangesAsync();
        db.Transactions.Add(
            new FinanceTransaction
            {
                SubjectId = owner.Id,
                FinanceAccountId = account.Id,
                PlaidTransactionId = Guid.NewGuid().ToString("N"),
                Name = "Example purchase",
                Amount = 1,
                Date = new DateOnly(2025, 1, 1),
                IngestRunId = referenced.Id,
            }
        );
        await db.SaveChangesAsync();

        await PruneAsync();

        var left = await db.IngestRuns.Where(r => r.PlaidItemId == item.Id).Select(r => r.Id).ToListAsync();
        Assert.Equal(new[] { recent.Id, referenced.Id }.Order(), left.Order());
    }

    /// <summary>Health runs go after 90 days unless a record names them or they name a stored document's provider.</summary>
    [DbFact]
    public async Task Health_runs_are_removed_after_90_days_unless_referenced_or_needed_to_reimport()
    {
        var owner = fx.NewPerson();
        await using var db = fx.Health();
        var provider = fx.NewHealthProvider("Example clinic");
        var document = new SourceDocument
        {
            SubjectId = owner.Id,
            Domain = "health",
            FileName = "example.xml",
            ContentType = "application/xml",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            StoragePath = "Processed/example.xml",
        };
        db.Providers.Add(provider);
        db.SourceDocuments.Add(document);
        await db.SaveChangesAsync();
        Sailfold.Lens.Health.Models.IngestRun Run(DateTimeOffset at, Guid? documentId = null) =>
            new()
            {
                SubjectId = owner.Id,
                ProviderId = documentId is null ? null : provider.Id,
                SourceDocumentId = documentId,
                StartedAt = at,
            };
        var expired = Run(NinetyDaysAgo - Minute);
        var recent = Run(NinetyDaysAgo + Minute);
        var referenced = Run(NinetyDaysAgo.AddDays(-300));
        var olderOfDocument = Run(NinetyDaysAgo.AddDays(-200), document.Id);
        var newestOfDocument = Run(NinetyDaysAgo.AddDays(-100), document.Id);
        db.IngestRuns.AddRange(expired, recent, referenced, olderOfDocument, newestOfDocument);
        await db.SaveChangesAsync();
        db.Resources.Add(
            new HealthResource
            {
                SubjectId = owner.Id,
                ResourceType = "Observation",
                FhirId = Guid.NewGuid().ToString("N"),
                ContentHash = Guid.NewGuid().ToString("N"),
                IngestRunId = referenced.Id,
            }
        );
        await db.SaveChangesAsync();

        await PruneAsync();

        var left = await db.IngestRuns.Where(r => r.SubjectId == owner.Id).Select(r => r.Id).ToListAsync();
        Assert.Equal(new[] { recent.Id, referenced.Id, newestOfDocument.Id }.Order(), left.Order());
    }

    /// <summary>Smart home runs go after 90 days unless stored history still names them.</summary>
    [DbFact]
    public async Task Smart_home_runs_are_removed_after_90_days_unless_referenced()
    {
        await using var db = SmartHome();
        var connection = new SmartHomeConnection
        {
            ConnectedBy = "test",
            ConnectedAt = DateTimeOffset.UtcNow,
        };
        var entity = new SmartHomeEntity
        {
            ConnectionId = connection.Id,
            ExternalId = "sensor.example",
            Name = "Example sensor",
            Domain = "sensor",
        };
        SmartHomeSyncRun Run(DateTimeOffset at) =>
            new()
            {
                ConnectionId = connection.Id,
                Actor = "test",
                StartedAt = at,
                FinishedAt = at,
                Outcome = "ok",
            };
        var expired = Run(NinetyDaysAgo - Minute);
        var recent = Run(NinetyDaysAgo + Minute);
        var referenced = Run(NinetyDaysAgo.AddDays(-300));
        db.Add(connection);
        await db.SaveChangesAsync();
        db.Add(entity);
        db.SyncRuns.AddRange(expired, recent, referenced);
        await db.SaveChangesAsync();
        db.States.Add(
            new SmartHomeStateChange
            {
                EntityId = entity.Id,
                State = "1",
                SyncRunId = referenced.Id,
                SourceUpdatedAt = DateTimeOffset.UtcNow,
            }
        );
        await db.SaveChangesAsync();

        await PruneAsync();

        var left = await db.SyncRuns.Where(r => r.ConnectionId == connection.Id).Select(r => r.Id).ToListAsync();
        Assert.Equal(new[] { recent.Id, referenced.Id }.Order(), left.Order());
    }

    /// <summary>Inbound events go after 90 days, access log entries after a year, and a second pass removes nothing.</summary>
    [DbFact]
    public async Task Inbound_events_and_access_log_are_removed_after_their_periods_and_a_second_pass_removes_nothing()
    {
        await using var core = fx.Core();
        InboundEvent Event(DateTimeOffset at) =>
            new()
            {
                DeliveryId = Guid.NewGuid().ToString("N"),
                Type = "example",
                Title = "Example event",
                OccurredAt = at,
                ReceivedAt = at,
            };
        AccessLogEntry Read(DateTimeOffset at) =>
            new() { At = at, Actor = "test", Domain = "health", Tool = "example", Outcome = "read" };
        var oldEvent = Event(NinetyDaysAgo - Minute);
        var newEvent = Event(NinetyDaysAgo + Minute);
        var oldRead = Read(YearAgo - Minute);
        var newRead = Read(YearAgo + Minute);
        core.InboundEvents.AddRange(oldEvent, newEvent);
        core.AccessLog.AddRange(oldRead, newRead);
        await core.SaveChangesAsync();

        await PruneAsync();
        var second = await Pruning.PruneAsync();

        Assert.Empty(second.Failures);
        Assert.Equal(RecordPruning.Tables.Order(), second.Removed.Keys.Order());
        Assert.All(second.Removed.Values, count => Assert.Equal(0, count));
        Assert.False(await core.InboundEvents.AnyAsync(e => e.Id == oldEvent.Id));
        Assert.True(await core.InboundEvents.AnyAsync(e => e.Id == newEvent.Id));
        Assert.False(await core.AccessLog.AnyAsync(e => e.Id == oldRead.Id));
        Assert.True(await core.AccessLog.AnyAsync(e => e.Id == newRead.Id));
    }

    /// <summary>Monitor events go after a year, except each person's newest, which is their current consent.</summary>
    [DbFact]
    public async Task Monitor_events_are_removed_after_a_year_but_the_newest_one_stays()
    {
        var stale = fx.NewPerson();
        var active = fx.NewPerson();
        var oldest = await AddMonitorEventAsync(stale.Id, YearAgo.AddDays(-30));
        var newestButOld = await AddMonitorEventAsync(stale.Id, YearAgo - Minute);
        var expired = await AddMonitorEventAsync(active.Id, YearAgo - Minute);
        var recent = await AddMonitorEventAsync(active.Id, YearAgo + Minute);
        var latest = await AddMonitorEventAsync(active.Id, DateTimeOffset.UtcNow);

        await PruneAsync();

        await using var core = fx.Core();
        var left = await core.Database.SqlQuery<Guid>($"""SELECT version AS "Value" FROM mobile.monitor_event""").ToListAsync();
        Assert.Contains(newestButOld, left);
        Assert.Contains(recent, left);
        Assert.Contains(latest, left);
        Assert.DoesNotContain(oldest, left);
        Assert.DoesNotContain(expired, left);
    }

    /// <summary>Outside the function nothing is deleted, and switching the flag on does not free rows inside the period.</summary>
    [DbFact]
    public async Task Other_deletes_and_updates_on_the_append_only_logs_are_still_refused()
    {
        var owner = fx.NewPerson();
        await using var core = fx.Core();
        var old = new AccessLogEntry { At = YearAgo.AddDays(-1), Domain = "health" };
        var recent = new AccessLogEntry { At = YearAgo.AddDays(1), Domain = "health" };
        core.AccessLog.AddRange(old, recent);
        await core.SaveChangesAsync();
        await AddMonitorEventAsync(owner.Id, YearAgo.AddDays(-1));

        foreach (
            var sql in new[]
            {
                $"""DELETE FROM core.access_log WHERE id = '{old.Id}'""",
                $"""DELETE FROM mobile.monitor_event WHERE person_id = '{owner.Id}'""",
                $"""SET LOCAL sailfold.log_pruning = 'on'; DELETE FROM core.access_log WHERE id = '{recent.Id}'""",
                $"""SET LOCAL sailfold.log_pruning = 'on'; UPDATE core.access_log SET count = 9 WHERE id = '{old.Id}'""",
                "TRUNCATE core.access_log",
                "TRUNCATE mobile.monitor_event",
            }
        )
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => core.Database.ExecuteSqlRawAsync(sql));
            Assert.Contains("append-only", error.MessageText);
        }

        var unknown = await Assert.ThrowsAsync<PostgresException>(
            () => core.Database.ExecuteSqlRawAsync("SELECT core.prune_old_records('core.grant_event')")
        );
        Assert.Contains("no retention period for core.grant_event", unknown.MessageText);
    }

    /// <summary>A table that cannot be pruned is reported with its cause and next step, and the others are still pruned.</summary>
    [DbFact]
    public async Task A_failed_table_is_reported_and_the_others_are_still_pruned()
    {
        await using var core = fx.Core();
        var read = new AccessLogEntry { At = YearAgo.AddDays(-1), Domain = "health" };
        core.AccessLog.Add(read);
        await core.SaveChangesAsync();
        await core.Database.ExecuteSqlRawAsync("ALTER TABLE smarthome.sync_run RENAME TO sync_run_away");
        try
        {
            var result = await Pruning.PruneAsync();

            var failure = Assert.Single(result.Failures);
            Assert.Equal("smarthome.sync_run", failure.Table);
            Assert.Contains("sync_run", failure.Cause);
            Assert.Contains("--migrate", failure.NextStep);
            Assert.False(await core.AccessLog.AnyAsync(e => e.Id == read.Id));
        }
        finally
        {
            await core.Database.ExecuteSqlRawAsync("ALTER TABLE smarthome.sync_run_away RENAME TO sync_run");
        }
    }

    /// <summary>A Health Connect batch whose unreferenced run was pruned can be sent again, more than once, adding nothing.</summary>
    [DbFact]
    public async Task A_health_connect_batch_can_be_sent_again_after_its_run_was_pruned()
    {
        var owner = fx.NewPerson();
        var importer = fx.Get<HealthConnectImporter>();
        var steps = new HealthConnectItem(
            "steps", "example-day", "example.synthetic.tracker", "2025-01-01T00:00:00+00:00", "2025-01-02T00:00:00+00:00",
            new HealthConnectQuantity(225, "steps"), null, null, null, null, null, null, null);
        var first = new HealthConnectBatch("health_connect", "test-1", Guid.NewGuid(), null, [steps]);
        var duplicate = first with { BatchId = Guid.NewGuid() };
        using var _ = DbFixture.As(owner.Login);
        await importer.ImportAsync(owner.Id, first);
        var run = (await importer.ImportAsync(owner.Id, duplicate)).IngestRunId;
        await using var db = fx.Health();
        await db.IngestRuns.Where(r => r.Id == run)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.StartedAt, NinetyDaysAgo.AddDays(-1)));

        await PruneAsync();
        Assert.False(await db.IngestRuns.AnyAsync(r => r.Id == run));
        var again = await importer.ImportAsync(owner.Id, duplicate);
        var onceMore = await importer.ImportAsync(owner.Id, duplicate);

        Assert.Equal((0, 1), (again.Added, again.Skipped));
        Assert.Equal((0, 1), (onceMore.Added, onceMore.Skipped));
    }

    /// <summary>A location report goes after 24 hours or when its device is revoked or unlinked; a current one stays.</summary>
    [DbFact]
    public async Task Location_reports_are_removed_when_expired_revoked_or_unlinked()
    {
        await using var core = fx.Core();
        var location = new HouseholdLocationService(core, TimeProvider.System);
        async Task<(Guid Owner, MobileSession Phone)> ReportedAsync()
        {
            var record = fx.NewPerson();
            var member = new HouseholdCaller(record.Login, record.Id, null);
            var phone = await HouseholdLocationTests.Register(core, member);
            var sharing = await location.SetModeAsync(member, HouseholdLocationService.Foreground, null, CancellationToken.None);
            Assert.True(await location.ReportAsync(phone, new(sharing.Revision!.Value, sharing.Mode,
                HouseholdLocationService.Observed, DateTimeOffset.UtcNow, 21.13679, -141.78326, 18), CancellationToken.None));
            return (record.Id, phone);
        }
        var expired = await ReportedAsync();
        var revoked = await ReportedAsync();
        var unlinked = await ReportedAsync();
        var current = await ReportedAsync();
        await core.Database.ExecuteSqlAsync(
            $"UPDATE core.location_observation SET observed_at = now() - interval '25 hours' WHERE owner_person_id = {expired.Owner}");
        await core.Database.ExecuteSqlAsync($"UPDATE mobile.session SET revoked_at = now() WHERE id = {revoked.Phone.Id}");
        await core.PersonAccounts.Where(a => a.Id == unlinked.Phone.AccountId).ExecuteDeleteAsync();

        await PruneAsync();

        Guid[] owners = [expired.Owner, revoked.Owner, unlinked.Owner, current.Owner];
        var left = await core.Database.SqlQuery<Guid>(
            $"SELECT owner_person_id AS \"Value\" FROM core.location_observation WHERE owner_person_id = ANY({owners})"
        ).ToListAsync();
        Assert.Equal(current.Owner, Assert.Single(left));
    }

    private async Task<Guid> AddMonitorEventAsync(Guid personId, DateTimeOffset at)
    {
        await using var core = fx.Core();
        var account = await core.PersonAccounts.Where(a => a.PersonId == personId).Select(a => a.Id).SingleAsync();
        var version = Guid.NewGuid();
        await core.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO mobile.monitor_event (version,person_id,account_id,session_id,state,operation,interval_days,created_at)
            VALUES ({version},{personId},{account},{Guid.NewGuid()},'active','approve',1,{at.ToUniversalTime()})
            """
        );
        return version;
    }
}
