using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Push enrollment and dispatch: authorization before payload, duplicates, quiet hours and recovery.</summary>
public sealed class PushDispatchTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateTimeOffset Noon = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LateNight = new(2030, 1, 1, 23, 30, 0, TimeSpan.Zero);

    private sealed class FakeProvider : IPushProvider
    {
        public List<PushMessage> Sent { get; } = [];
        public PushSendOutcome Outcome { get; set; } = PushSendOutcome.Accepted;
        public bool Throw { get; set; }
        public int Timeouts { get; set; }
        public CancellationTokenSource? CancelDuringSend { get; set; }

        public Task<PushSendOutcome> SendAsync(PushMessage message, CancellationToken ct)
        {
            if (Throw)
                throw new InvalidOperationException(
                    "Synthetic provider failure for " + message.Token
                );
            if (Timeouts > 0)
            {
                Timeouts--;
                // What HttpClient throws when a request times out and the caller did not cancel.
                throw new TaskCanceledException("Synthetic provider timeout");
            }
            CancelDuringSend?.Cancel();
            ct.ThrowIfCancellationRequested();
            if (Outcome == PushSendOutcome.Accepted)
                Sent.Add(message);
            return Task.FromResult(Outcome);
        }
    }

    // HttpContextAccessor shares one ambient slot, so members built in one test would overwrite each other.
    private sealed class FixedAccessor(HttpContext context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private sealed record Member(
        Guid Id,
        string Login,
        string Name,
        MobileSession Session,
        PushTools Push
    );

    private async Task<Member> Enroll(
        string token,
        bool optIn = true,
        bool permission = true,
        int? quietStart = null,
        int? quietEnd = null
    )
    {
        var person = fx.NewPerson();
        var member = await Session(person, "device-" + token);
        using (DbFixture.As(person.Login))
        {
            var activity = new ActivityTools(
                fx.Get<IDbContextFactory<CoreDbContext>>(),
                Context(member.Session)
            );
            await activity.SetPreferences(optIn, quietStart, quietEnd, "UTC");
            await member.Push.Register("fcm", permission, permission ? token : null);
        }
        return member;
    }

    private async Task<Member> Session(
        (Guid Id, string Login, string Name) person,
        string sessionKey
    )
    {
        var parts = person.Login.Split('|', 2);
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                [new("iss", parts[0]), new("sub", parts[1]), new("sid", sessionKey)],
                "test"
            )
        );
        await using var db = fx.Core();
        var session = Assert.IsType<MobileSession>(
            await MobileSession.CheckAsync(db, principal, "sid", "android", default)
        );
        return new(
            person.Id,
            person.Login,
            person.Name,
            session,
            new PushTools(fx.Get<IDbContextFactory<CoreDbContext>>(), Context(session))
        );
    }

    private static IHttpContextAccessor Context(MobileSession session)
    {
        var context = new DefaultHttpContext();
        context.Features.Set(session);
        return new FixedAccessor(context);
    }

    private async Task<CareReminder> HealthEvent(
        Guid personId,
        string display = "Synthetic checkup"
    ) =>
        await fx.Get<CareReminderService>()
            .EnsureAsync(
                new(
                    fx.HouseholdId,
                    personId,
                    "health",
                    $"synthetic-push-{Guid.NewGuid():N}",
                    "review",
                    display,
                    new DateOnly(2030, 1, 2)
                )
            );

    private PushDispatcher Dispatcher(FakeProvider provider) =>
        new(fx.Get<IDbContextFactory<CoreDbContext>>(), provider);

    /// <summary>Quiet windows are local to the recipient and may span midnight.</summary>
    [Fact]
    public void Quiet_hours_span_midnight_and_fail_closed_for_unknown_zones()
    {
        Assert.False(PushDispatcher.InQuietHours(null, null, "UTC", LateNight));
        Assert.True(PushDispatcher.InQuietHours(1320, 420, "UTC", LateNight));
        Assert.False(PushDispatcher.InQuietHours(1320, 420, "UTC", Noon));
        Assert.True(PushDispatcher.InQuietHours(540, 600, "UTC", Noon.AddHours(-2.5)));
        Assert.False(PushDispatcher.InQuietHours(540, 600, "UTC", Noon));
        Assert.True(PushDispatcher.InQuietHours(1320, 420, "Synthetic/Unavailable", Noon));
    }

    /// <summary>Enrollment validates input, reports recovery state, and a shared phone notifies only its newest login.</summary>
    [DbFact]
    public async Task Enrollment_validates_reports_permission_state_and_moves_a_shared_token()
    {
        var oneToken = "shared-" + Guid.NewGuid().ToString("N");
        var first = await Enroll("shared-" + Guid.NewGuid().ToString("N"), permission: false);
        using (DbFixture.As(first.Login))
        {
            var status = JsonDocument.Parse(await first.Push.GetStatus()).RootElement;
            Assert.True(status.GetProperty("enrolled").GetBoolean());
            Assert.False(status.GetProperty("permissionGranted").GetBoolean());
            var unsupported = await Assert.ThrowsAsync<McpException>(() =>
                first.Push.Register("apns", true, "synthetic")
            );
            Assert.Contains("fcm", unsupported.Message);
            var missing = await Assert.ThrowsAsync<McpException>(() =>
                first.Push.Register("fcm", true, " ")
            );
            Assert.Contains("token", missing.Message);
            var registered = await first.Push.Register("fcm", true, oneToken);
            Assert.DoesNotContain(oneToken, registered);
            Assert.Equal(registered, await first.Push.Register("fcm", true, oneToken));
        }
        var second = await Session(fx.NewPerson(), "second-phone-user");
        using (DbFixture.As(second.Login))
            await second.Push.Register("fcm", true, oneToken);
        using (DbFixture.As(first.Login))
            Assert.False(
                JsonDocument
                    .Parse(await first.Push.GetStatus())
                    .RootElement.GetProperty("enrolled")
                    .GetBoolean()
            );
    }

    /// <summary>A recipient without access never has a payload built, even with notifications on and a device enrolled.</summary>
    [DbFact]
    public async Task Dispatch_authorizes_each_recipient_before_building_a_payload()
    {
        var owner = await Enroll("owner-" + Guid.NewGuid().ToString("N"));
        var other = await Enroll("other-" + Guid.NewGuid().ToString("N"));
        var secret = $"Secret-{Guid.NewGuid():N}";
        var reminder = await HealthEvent(owner.Id, secret);
        var provider = new FakeProvider();

        var result = await Dispatcher(provider).DispatchAsync(reminder.Id, Noon);

        var message = Assert.Single(provider.Sent);
        Assert.StartsWith("owner-", message.Token);
        Assert.Contains(secret, message.Body);
        Assert.Equal($"/activity/health/{reminder.Id}", message.DeepLink);
        Assert.DoesNotContain(provider.Sent, m => m.Token.StartsWith("other-"));
        Assert.True(result.NotAuthorized >= 1);
        Assert.Equal(1, result.Sent);
    }

    /// <summary>One device is notified once per event revision; a revised event notifies again.</summary>
    [DbFact]
    public async Task Dispatch_suppresses_duplicates_but_announces_a_new_revision()
    {
        var owner = await Enroll("dup-" + Guid.NewGuid().ToString("N"));
        var reminder = await HealthEvent(owner.Id);
        var provider = new FakeProvider();
        var dispatcher = Dispatcher(provider);

        await dispatcher.DispatchAsync(reminder.Id, Noon);
        var replay = await dispatcher.DispatchAsync(reminder.Id, Noon);
        Assert.Equal(0, replay.Sent);
        Assert.Equal(1, replay.Duplicates);
        Assert.Single(provider.Sent);

        await Task.Delay(20);
        await fx.Get<CareReminderService>()
            .SetDueDateAsync("health", reminder.Id, new DateOnly(2031, 3, 4));
        var revised = await dispatcher.DispatchAsync(reminder.Id, Noon);
        Assert.Equal(1, revised.Sent);
        Assert.Equal(2, provider.Sent.Count);
    }

    /// <summary>Quiet hours hold the event without consuming it, so a later dispatch delivers it once.</summary>
    [DbFact]
    public async Task Dispatch_holds_events_in_quiet_hours_then_delivers_once()
    {
        var owner = await Enroll(
            "quiet-" + Guid.NewGuid().ToString("N"),
            quietStart: 1320,
            quietEnd: 420
        );
        var reminder = await HealthEvent(owner.Id);
        var provider = new FakeProvider();
        var dispatcher = Dispatcher(provider);

        var held = await dispatcher.DispatchAsync(reminder.Id, LateNight);
        Assert.Equal(1, held.QuietHours);
        Assert.Empty(provider.Sent);

        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder.Id, Noon)).Sent);
        Assert.Equal(0, (await dispatcher.DispatchAsync(reminder.Id, Noon)).Sent);
    }

    /// <summary>Opt-out, blocked OS permission, a revoked session and a completed event each send nothing.</summary>
    [DbFact]
    public async Task Dispatch_respects_opt_out_permission_revocation_and_stale_events()
    {
        var off = await Enroll("off-" + Guid.NewGuid().ToString("N"), optIn: false);
        var blocked = await Enroll("blocked-" + Guid.NewGuid().ToString("N"), permission: false);
        var revoked = await Enroll("revoked-" + Guid.NewGuid().ToString("N"));
        using (DbFixture.As(revoked.Login))
            await new MobileDevices(
                fx.Get<IDbContextFactory<CoreDbContext>>(),
                Context(revoked.Session)
            ).RevokeDevice(revoked.Session.Id, default);
        var provider = new FakeProvider();
        var dispatcher = Dispatcher(provider);
        foreach (var member in new[] { off, blocked, revoked })
            await dispatcher.DispatchAsync((await HealthEvent(member.Id)).Id, Noon);
        Assert.Empty(provider.Sent);

        var active = await Enroll("done-" + Guid.NewGuid().ToString("N"));
        var finished = await HealthEvent(active.Id);
        await fx.Get<CareReminderService>()
            .SetStatusAsync("health", finished.Id, CareReminder.Completed);
        var stale = await dispatcher.DispatchAsync(finished.Id, Noon);
        Assert.True(stale.Stale);
        Assert.Empty(provider.Sent);
    }

    /// <summary>A transient failure releases the claim for a retry; an invalid token disables the enrollment.</summary>
    [DbFact]
    public async Task Dispatch_retries_after_transient_failure_and_drops_invalid_tokens()
    {
        var owner = await Enroll("retry-" + Guid.NewGuid().ToString("N"));
        var reminder = await HealthEvent(owner.Id);
        var provider = new FakeProvider { Throw = true };
        var dispatcher = Dispatcher(provider);

        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder.Id, Noon)).Failed);
        provider.Throw = false;
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder.Id, Noon)).Sent);

        var gone = await Enroll("gone-" + Guid.NewGuid().ToString("N"));
        var next = await HealthEvent(gone.Id);
        provider.Outcome = PushSendOutcome.TokenInvalid;
        await dispatcher.DispatchAsync(next.Id, Noon);
        provider.Outcome = PushSendOutcome.Accepted;
        var after = await dispatcher.DispatchAsync(next.Id, Noon);
        Assert.Equal(1, after.NoDevice);
        using (DbFixture.As(gone.Login))
            Assert.False(
                JsonDocument
                    .Parse(await gone.Push.GetStatus())
                    .RootElement.GetProperty("permissionGranted")
                    .GetBoolean()
            );
    }

    /// <summary>A provider timeout releases the claim and does not stop delivery to the other recipients.</summary>
    [DbFact]
    public async Task Dispatch_treats_a_provider_timeout_as_transient_and_continues()
    {
        await Enroll("slow-" + Guid.NewGuid().ToString("N"));
        await Enroll("next-" + Guid.NewGuid().ToString("N"));
        var pet = new DataSubject
        {
            HouseholdId = fx.HouseholdId,
            Kind = DataSubjectKind.Pet,
            DisplayName = "Synthetic push pet " + Guid.NewGuid().ToString("N")[..8],
        };
        await using (var db = fx.Core())
        {
            db.DataSubjects.Add(pet);
            await db.SaveChangesAsync();
        }
        var reminder = await fx.Get<CareReminderService>()
            .EnsureAsync(
                new(
                    fx.HouseholdId,
                    pet.Id,
                    "pets",
                    $"synthetic-push-{Guid.NewGuid():N}",
                    "review",
                    "Synthetic pet checkup",
                    new DateOnly(2030, 1, 2)
                )
            );
        var provider = new FakeProvider { Timeouts = 1 };
        var dispatcher = Dispatcher(provider);

        var first = await dispatcher.DispatchAsync(reminder.Id, Noon);
        Assert.Equal(1, first.Failed);
        Assert.True(first.Sent >= 1);

        var retry = await dispatcher.DispatchAsync(reminder.Id, Noon);
        Assert.Equal(1, retry.Sent);
        Assert.Equal(first.Sent, retry.Duplicates);
    }

    /// <summary>Cancelling a dispatch mid-send surfaces the cancellation and leaves the event eligible for retry.</summary>
    [DbFact]
    public async Task Dispatch_releases_the_claim_when_the_caller_cancels_mid_send()
    {
        var owner = await Enroll("cancel-" + Guid.NewGuid().ToString("N"));
        var reminder = await HealthEvent(owner.Id);
        using var cancellation = new CancellationTokenSource();
        var provider = new FakeProvider { CancelDuringSend = cancellation };
        var dispatcher = Dispatcher(provider);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            dispatcher.DispatchAsync(reminder.Id, Noon, cancellation.Token)
        );
        provider.CancelDuringSend = null;
        Assert.Equal(1, (await dispatcher.DispatchAsync(reminder.Id, Noon)).Sent);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private PushDispatchWorker Worker(FakeProvider provider, Clock clock) =>
        new(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            Dispatcher(provider),
            clock,
            NullLogger<PushDispatchWorker>.Instance
        );

    /// <summary>A pass announces a new event and a changed one, once each, with no HTTP request in scope.</summary>
    [DbFact]
    public async Task Worker_announces_new_and_changed_events_once()
    {
        var token = "sweep-" + Guid.NewGuid().ToString("N");
        var owner = await Enroll(token);
        var reminder = await HealthEvent(owner.Id);
        var provider = new FakeProvider();
        var worker = Worker(provider, new Clock(DateTimeOffset.UtcNow));

        // Other tests' household pet reminders also reach this phone, so count only this event.
        var link = $"/activity/health/{reminder.Id}";
        int Announced() => provider.Sent.Count(m => m.Token == token && m.DeepLink == link);

        await worker.SweepAsync(default);
        await worker.SweepAsync(default);
        Assert.Equal(1, Announced());

        await Task.Delay(20);
        await fx.Get<CareReminderService>()
            .SetDueDateAsync("health", reminder.Id, new DateOnly(2031, 3, 4));
        await worker.SweepAsync(default);
        Assert.Equal(2, Announced());
    }

    /// <summary>An event held by quiet hours is delivered by the first pass after they end.</summary>
    [DbFact]
    public async Task Worker_delivers_a_held_event_after_quiet_hours_end()
    {
        var now = DateTimeOffset.UtcNow;
        var minute = now.Hour * 60 + now.Minute;
        var token = "held-" + Guid.NewGuid().ToString("N");
        var owner = await Enroll(
            token,
            quietStart: (minute + 1439) % 1440,
            quietEnd: (minute + 60) % 1440
        );
        var reminder = await HealthEvent(owner.Id);
        var link = $"/activity/health/{reminder.Id}";
        var provider = new FakeProvider();
        var clock = new Clock(now);
        var worker = Worker(provider, clock);

        Assert.True((await worker.SweepAsync(default)).QuietHours >= 1);
        Assert.DoesNotContain(provider.Sent, m => m.Token == token);

        clock.Now = now.AddHours(2);
        await worker.SweepAsync(default);
        await worker.SweepAsync(default);
        Assert.Single(provider.Sent, m => m.Token == token && m.DeepLink == link);
    }

    /// <summary>An event last changed before the look-back window is not sent to a newly enrolled phone.</summary>
    [DbFact]
    public async Task Worker_does_not_announce_events_older_than_the_lookback()
    {
        var token = "old-" + Guid.NewGuid().ToString("N");
        var owner = await Enroll(token);
        await HealthEvent(owner.Id);
        var provider = new FakeProvider();
        var clock = new Clock(
            DateTimeOffset.UtcNow + PushDispatchWorker.Lookback + TimeSpan.FromMinutes(5)
        );

        await Worker(provider, clock).SweepAsync(default);

        Assert.DoesNotContain(provider.Sent, m => m.Token == token);
    }
}
