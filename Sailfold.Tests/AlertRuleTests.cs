using System.Globalization;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Alert rules over operational state, event snooze and the daily notification limit.</summary>
public sealed class AlertRuleTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateTimeOffset Noon = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeProvider : IPushProvider
    {
        public List<PushMessage> Sent { get; } = [];

        public Task<PushSendOutcome> SendAsync(PushMessage message, CancellationToken ct)
        {
            Sent.Add(message);
            return Task.FromResult(PushSendOutcome.Accepted);
        }
    }

    private sealed class FixedAccessor(HttpContext context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private sealed record Member(
        Guid Id,
        string Login,
        string Token,
        ActivityTools Activity,
        PushTools Push
    );

    private IDbContextFactory<CoreDbContext> Factory => fx.Get<IDbContextFactory<CoreDbContext>>();

    private async Task<Member> Enroll()
    {
        var person = fx.NewPerson();
        var parts = person.Login.Split('|', 2);
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                [new("iss", parts[0]), new("sub", parts[1]), new("sid", "alert-" + person.Name)],
                "test"
            )
        );
        MobileSession session;
        await using (var db = fx.Core())
            session = Assert.IsType<MobileSession>(
                await MobileSession.CheckAsync(db, principal, "sid", "android", default)
            );
        var context = new DefaultHttpContext();
        context.Features.Set(session);
        var accessor = new FixedAccessor(context);
        var member = new Member(
            person.Id,
            person.Login,
            "alert-" + Guid.NewGuid().ToString("N"),
            new ActivityTools(Factory, accessor),
            new PushTools(Factory, accessor)
        );
        using (DbFixture.As(member.Login))
        {
            await member.Activity.SetPreferences(true);
            await member.Push.Register("fcm", true, member.Token);
        }
        return member;
    }

    private AlertRules Rules(DateTimeOffset now) =>
        new(
            Factory,
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<CareReminderService>(),
            new Clock(now)
        );

    private async Task<CareReminder> HealthEvent(Guid personId) =>
        await fx.Get<CareReminderService>()
            .EnsureAsync(
                new(
                    personId,
                    "health",
                    $"synthetic-alert-test-{Guid.NewGuid():N}",
                    "medication",
                    "Synthetic checkup",
                    new DateOnly(2030, 1, 2)
                )
            );

    private async Task<List<CareReminder>> Alerts(Guid personId)
    {
        await using var db = fx.Core();
        return await db
            .CareReminders.AsNoTracking()
            .Where(r => r.SubjectId == personId)
            .OrderBy(r => r.ItemKind)
            .ToListAsync();
    }

    private async Task<JsonElement> Feed(Member member)
    {
        using var _ = DbFixture.As(member.Login);
        return JsonDocument
            .Parse(await member.Activity.List(100))
            .RootElement.GetProperty("events");
    }

    /// <summary>Each condition raises one alert, only its owner sees it, sources are untouched and it clears itself.</summary>
    [DbFact]
    public async Task A_connection_being_disconnected_raises_no_alert()
    {
        var owner = await Enroll();
        var now = DateTimeOffset.UtcNow;
        await using (var health = fx.Health())
        {
            var provider = new Provider { Name = "Synthetic disconnect provider " + Guid.NewGuid().ToString("N") };
            health.Providers.Add(provider);
            health.HealthConnections.Add(new HealthConnection
            {
                SubjectId = owner.Id,
                ProviderId = provider.Id,
                FhirBase = "https://fhir.test.example",
                PatientFhirId = "synthetic-disconnecting",
                RefreshTokenSecretId = "synthetic",
                Status = HealthConnection.Disconnecting,
                ConnectedAt = now.AddDays(-30),
                LastSyncedAt = now.AddDays(-10),
            });
            await health.SaveChangesAsync();
        }

        await Rules(now).EvaluateAsync();

        Assert.Empty(await Alerts(owner.Id));
    }

    [DbFact]
    public async Task Rules_raise_one_owner_only_alert_per_condition_and_resolve_it()
    {
        var owner = await Enroll();
        var other = await Enroll();
        var now = DateTimeOffset.UtcNow;
        var connection = new HealthConnection
        {
            SubjectId = owner.Id,
            FhirBase = "https://fhir.test.example",
            PatientFhirId = "synthetic",
            RefreshTokenSecretId = "synthetic",
            ConnectedAt = now.AddDays(-30),
            LastSyncedAt = now.AddDays(-10),
        };
        await using (var health = fx.Health())
        {
            var provider = new Provider
            {
                Name = "Synthetic alert provider " + Guid.NewGuid().ToString("N"),
            };
            health.Providers.Add(provider);
            connection.ProviderId = provider.Id;
            health.HealthConnections.Add(connection);
            await health.SaveChangesAsync();
        }
        var share = new AccessGrant
        {
            SubjectId = owner.Id,
            GranteeId = other.Id,
            Domain = "health",
            ExpiresAt = now.AddDays(3),
        };
        await using (var db = fx.Core())
        {
            db.AccessGrants.Add(share);
            await db.SaveChangesAsync();
        }

        await Rules(now).EvaluateAsync();
        var first = await Alerts(owner.Id);
        await Rules(now).EvaluateAsync();
        var replay = await Alerts(owner.Id);

        Assert.Equal(
            [AlertRules.ShareExpiring, AlertRules.StaleSync],
            first.Select(a => a.ItemKind)
        );
        Assert.Equal(
            first.Select(a => (a.Id, a.UpdatedAt)),
            replay.Select(a => (a.Id, a.UpdatedAt))
        );
        Assert.Empty(await Alerts(other.Id));
        Assert.DoesNotContain(
            (await Feed(other)).EnumerateArray(),
            e => first.Any(a => a.Id == e.GetProperty("id").GetGuid())
        );
        var stale = (await Feed(owner))
            .EnumerateArray()
            .Single(e => e.GetProperty("itemKind").GetString() == AlertRules.StaleSync);
        var evidence = stale.GetProperty("evidence");
        Assert.Equal("alert.health-sync-stale", evidence.GetProperty("rule").GetProperty("id").GetString());
        Assert.Contains(
            evidence.GetProperty("sources").EnumerateArray(),
            s => s.GetProperty("id").GetGuid() == connection.Id
        );
        await using (var health = fx.Health())
        {
            var source = await health.HealthConnections.SingleAsync(c => c.Id == connection.Id);
            Assert.Equal(HealthConnection.Active, source.Status);
            Assert.InRange(
                (source.LastSyncedAt!.Value - connection.LastSyncedAt!.Value).Duration(),
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(1)
            );
            source.LastSyncedAt = now;
            await health.SaveChangesAsync();
        }
        await using (var db = fx.Core())
        {
            (await db.AccessGrants.SingleAsync(g => g.Id == share.Id)).RevokedAt = now;
            await db.SaveChangesAsync();
        }

        await Rules(now).EvaluateAsync();

        Assert.All(await Alerts(owner.Id), a => Assert.Equal(CareReminder.Completed, a.Status));
    }

    /// <summary>An alert is dated by the household's day, not the UTC date of the instant.</summary>
    [DbFact]
    public async Task An_expiring_share_alert_is_dated_on_the_households_day()
    {
        var owner = await Enroll();
        var other = await Enroll();
        // Near the present, so the rules do not treat other tests' connections as long stale.
        var today = DateTime.UtcNow.Date;
        var share = new AccessGrant
        {
            SubjectId = owner.Id,
            GranteeId = other.Id,
            Domain = "health",
            ExpiresAt = new DateTimeOffset(today.AddDays(3).AddHours(2), TimeSpan.Zero),
        };
        await using (var db = fx.Core())
        {
            db.AccessGrants.Add(share);
            await db.SaveChangesAsync();
        }
        var clock = new HouseholdTestClock(
            today.AddHours(12).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            -5
        );

        await new AlertRules(
            Factory,
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<CareReminderService>(),
            clock
        ).EvaluateAsync();

        var alert = Assert.Single(await Alerts(owner.Id));
        var day = DateOnly.FromDateTime(today.AddDays(2));
        Assert.Equal(day, alert.DueOn);
        Assert.EndsWith(
            day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            alert.ItemDisplay
        );
    }

    /// <summary>A snooze holds delivery for that account only, and ending it announces the event once more.</summary>
    [DbFact]
    public async Task Snooze_holds_an_event_then_announces_it_once_more()
    {
        var owner = await Enroll();
        var reminder = await HealthEvent(owner.Id);
        var provider = new FakeProvider();
        var dispatcher = new PushDispatcher(Factory, provider);
        var start = DateTimeOffset.UtcNow;
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder.Id, start)).Sent);

        using (DbFixture.As(owner.Login))
            await owner.Activity.SnoozeEvent(reminder.Id, 2);

        var held = await dispatcher.DispatchAsync(reminder.Id, start.AddHours(1));
        Assert.Equal(1, held.Snoozed);
        Assert.Equal(0, held.Sent);
        var listed = (await Feed(owner))
            .EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == reminder.Id);
        Assert.Equal(JsonValueKind.String, listed.GetProperty("snoozedUntil").ValueKind);

        var after = start.AddHours(3);
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder.Id, after)).Sent);
        Assert.Equal(0, (await dispatcher.DispatchAsync(reminder.Id, after)).Sent);
        Assert.Equal(2, provider.Sent.Count(m => m.Token == owner.Token));
    }

    /// <summary>The worker picks an event up again after its snooze ends, however long ago the event changed.</summary>
    [DbFact]
    public async Task Worker_announces_an_old_event_when_its_snooze_ends()
    {
        var owner = await Enroll();
        var reminder = await HealthEvent(owner.Id);
        using (DbFixture.As(owner.Login))
            await owner.Activity.SnoozeEvent(reminder.Id, 100);
        var provider = new FakeProvider();
        var worker = new PushDispatchWorker(
            Factory,
            new PushDispatcher(Factory, provider),
            new Clock(DateTimeOffset.UtcNow.AddHours(101)),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PushDispatchWorker>.Instance
        );

        await worker.SweepAsync(default);

        Assert.Single(
            provider.Sent,
            m => m.Token == owner.Token && m.DeepLink.EndsWith(reminder.Id.ToString())
        );
    }

    /// <summary>The daily limit holds later events, frees up a day later, and survives a save that omits it.</summary>
    [DbFact]
    public async Task Daily_limit_holds_further_events_until_the_window_frees()
    {
        var owner = await Enroll();
        using (DbFixture.As(owner.Login))
        {
            await owner.Activity.SetPreferences(true, dailyLimit: 1);
            var kept = await owner.Activity.SetPreferences(true);
            Assert.Contains("\"dailyLimit\":1", kept);
        }
        var first = await HealthEvent(owner.Id);
        var second = await HealthEvent(owner.Id);
        var dispatcher = new PushDispatcher(Factory, new FakeProvider());

        Assert.Equal(1, (await dispatcher.DispatchAsync(first.Id, Noon)).Sent);
        var held = await dispatcher.DispatchAsync(second.Id, Noon.AddHours(1));
        Assert.Equal(1, held.Capped);
        Assert.Equal(0, held.Sent);
        Assert.Equal(1, (await dispatcher.DispatchAsync(second.Id, Noon.AddHours(25))).Sent);

        using (DbFixture.As(owner.Login))
            Assert.Contains(
                "\"dailyLimit\":null",
                await owner.Activity.SetPreferences(true, dailyLimit: 0)
            );
    }

    /// <summary>Out-of-range values and another person's event are refused with the next step.</summary>
    [DbFact]
    public async Task Snooze_and_limit_reject_bad_values_and_unauthorized_events()
    {
        var owner = await Enroll();
        var other = await Enroll();
        var reminder = await HealthEvent(owner.Id);

        using (DbFixture.As(other.Login))
        {
            var denied = await Assert.ThrowsAsync<McpException>(() =>
                other.Activity.SnoozeEvent(reminder.Id, 1)
            );
            Assert.Contains("Refresh Activity", denied.Message);
        }
        using (DbFixture.As(owner.Login))
        {
            var hours = await Assert.ThrowsAsync<McpException>(() =>
                owner.Activity.SnoozeEvent(reminder.Id, 721)
            );
            Assert.Contains("721", hours.Message);
            var limit = await Assert.ThrowsAsync<McpException>(() =>
                owner.Activity.SetPreferences(true, dailyLimit: 101)
            );
            Assert.Contains("101", limit.Message);
        }
    }
}
