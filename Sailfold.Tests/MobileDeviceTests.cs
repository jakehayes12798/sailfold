using Sailfold.Core;
using System.Security.Claims;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Health.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Native sessions are scoped to a linked login, even on a shared phone.</summary>
public sealed class MobileDeviceTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private async Task<MobileSession?> Check(
        string login,
        string? session,
        Action<string>? reject = null
    )
    {
        var parts = login.Split('|', 2);
        var identity = new ClaimsIdentity(
            [new Claim("iss", parts[0]), new Claim("sub", parts[1])],
            "test"
        );
        if (session is not null)
            identity.AddClaim(new Claim("sid", session));
        await using var db = fx.Core();
        return await MobileSession.CheckAsync(
            db,
            new ClaimsPrincipal(identity),
            "sid",
            "android",
            default,
            reject
        );
    }

    private static IHttpContextAccessor ContextFor(MobileSession session)
    {
        var context = new DefaultHttpContext();
        context.Features.Set(session);
        return new HttpContextAccessor { HttpContext = context };
    }

    /// <summary>Removing a login invalidates its sessions even after the same login is linked again.</summary>
    [DbFact]
    public async Task Unlink_preserves_session_tombstones()
    {
        var owner = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "first"));
        Assert.NotNull(await Check(owner.Login, "second"));
        await new MobileDevices(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            ContextFor(session)
        ).RevokeDevice(session.Id, default);
        await using var db = fx.Core();
        await db.PersonAccounts.Where(a => a.Id == session.AccountId).ExecuteDeleteAsync();
        Assert.Null(await Check(owner.Login, "second"));
        db.PersonAccounts.Add(
            new PersonAccount
            {
                PersonId = owner.Id,
                Login = owner.Login,
            }
        );
        await db.SaveChangesAsync();
        Assert.Null(await Check(owner.Login, "first"));
        Assert.Null(await Check(owner.Login, "second"));
        Assert.NotNull(await Check(owner.Login, "fresh"));
    }

    /// <summary>Registration is idempotent, login-specific and permanently rejects a revoked session.</summary>
    [DbFact]
    public async Task Revocation_survives_renewal_and_cannot_target_another_member()
    {
        var a = fx.NewPerson();
        var b = fx.NewPerson();
        var causes = new List<string>();
        Assert.Null(await Check(a.Login, null, causes.Add));
        Assert.Null(await Check("https://example.invalid/|unknown", "session", causes.Add));
        Assert.Equal(["missing-session-claim", "unlinked-login"], causes);
        var first = Assert.IsType<MobileSession>(await Check(a.Login, "session-one"));
        Assert.Equal(first, await Check(a.Login, "session-one"));
        var second = Assert.IsType<MobileSession>(await Check(a.Login, "session-two"));
        var other = Assert.IsType<MobileSession>(await Check(b.Login, "session-one"));
        var tools = new MobileDevices(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            ContextFor(first)
        );
        var list = await tools.ListDevices(default);
        Assert.Contains(second.Id.ToString(), list);
        Assert.DoesNotContain(other.Id.ToString(), list);
        Assert.DoesNotContain("session-one", list);
        foreach (var invalid in new[] { " ", new string('a', 49), "a\nb" })
            await Assert.ThrowsAsync<McpException>(() =>
                tools.RenameDevice(first.Id, invalid, default)
            );
        await Assert.ThrowsAsync<McpException>(() =>
            tools.RenameDevice(other.Id, "Tablet", default)
        );
        await Assert.ThrowsAsync<McpException>(() => tools.RevokeDevice(other.Id, default));
        await tools.RenameDevice(second.Id, "Tablet", default);
        Assert.Contains("Tablet", await tools.ListDevices(default));
        await tools.RevokeDevice(second.Id, default);
        Assert.Null(await Check(a.Login, "session-two", causes.Add));
        Assert.Equal("revoked-or-relinked-session", causes.Last());
        Assert.DoesNotContain("Tablet", await tools.ListDevices(default));
        Assert.Equal(first, await Check(a.Login, "session-one"));
        Assert.Equal(other, await Check(b.Login, "session-one"));
    }

    /// <summary>Requires a signed native member and validates the public feed limit before reading.</summary>
    [Fact]
    public async Task Activity_requires_a_native_session_and_a_valid_limit()
    {
        const string name = "list_activity_events";
        var session = new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.False(SessionToolFilter.Available(null, name));
        Assert.True(SessionToolFilter.Available(ContextFor(session).HttpContext, name));
        Assert.True(GatewayPolicy.Allows("read", name));
        Assert.False(GatewayPolicy.Allows(null, name));
        var unauthenticated = new ActivityTools(
            null!,
            new HttpContextAccessor { HttpContext = null }
        );
        var denied = await Assert.ThrowsAsync<McpException>(() => unauthenticated.List());
        Assert.Contains("Sailfold phone or web app", denied.Message);
        var authenticated = new ActivityTools(null!, ContextFor(session));
        foreach (var invalid in new[] { 0, 101 })
        {
            var error = await Assert.ThrowsAsync<McpException>(() => authenticated.List(invalid));
            Assert.Contains("between 1 and 100", error.Message);
            Assert.Contains("retry", error.Message);
        }
    }

    /// <summary>Activity checks the signed-in account and each Lens's subject type before copying labels.</summary>
    [DbFact]
    public async Task Activity_scopes_each_lens_to_the_current_account()
    {
        var caller = fx.NewPerson();
        var otherMember = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(caller.Login, "activity-read"));
        var pet = new DataSubject
        {
            Kind = DataSubjectKind.Pet,
            DisplayName = "Synthetic household pet " + Guid.NewGuid().ToString("N")[..8],
        };
        await using (var db = fx.Core())
        {
            db.DataSubjects.Add(pet);
            await db.SaveChangesAsync();
        }
        var service = fx.Get<CareReminderService>();
        var own = await service.EnsureAsync(ActivityReminder(caller.Id, "health"));
        var privateEvent = await service.EnsureAsync(
            ActivityReminder(otherMember.Id, "health")
        );
        var petEvent = await service.EnsureAsync(ActivityReminder(pet.Id, "pets"));
        var mismatchedEvent = await service.EnsureAsync(
            ActivityReminder(otherMember.Id, "pets")
        );
        // Household pet reminders are shared, so the feed can also hold undated rows from other tests.
        var undatedEvent = await service.EnsureAsync(
            ActivityReminder(pet.Id, "pets") with
            {
                DueOn = null,
            }
        );

        var tool = new ActivityTools(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            ContextFor(session)
        );
        using (DbFixture.As(caller.Login))
        {
            using var feed = JsonDocument.Parse(await tool.List());
            Assert.Equal(1, feed.RootElement.GetProperty("schemaVersion").GetInt32());
            var events = feed.RootElement.GetProperty("events").EnumerateArray().ToArray();
            var ids = events.Select(e => e.GetProperty("id").GetGuid()).ToArray();
            Assert.Contains(own.Id, ids);
            Assert.Contains(petEvent.Id, ids);
            Assert.Contains(undatedEvent.Id, ids);
            Assert.DoesNotContain(privateEvent.Id, ids);
            Assert.DoesNotContain(mismatchedEvent.Id, ids);
            Assert.All(events, e =>
                Assert.Equal("care-reminder", e.GetProperty("type").GetString())
            );
            Assert.DoesNotContain(own.EventKey, feed.RootElement.GetRawText());
            Assert.All(events, e =>
            {
                var evidence = e.GetProperty("evidence");
                Assert.Equal("deterministic", evidence.GetProperty("confidence").GetString());
                var source = Assert.Single(evidence.GetProperty("sources").EnumerateArray());
                Assert.Equal(
                    e.GetProperty("lens").GetString(),
                    source.GetProperty("lens").GetString()
                );
                Assert.Equal(e.GetProperty("id").GetGuid(), source.GetProperty("id").GetGuid());
                Assert.Equal(
                    e.GetProperty("updatedAt").GetDateTimeOffset(),
                    source.GetProperty("recordedAt").GetDateTimeOffset()
                );
                var rule = evidence.GetProperty("rule");
                var undated = e.GetProperty("scheduledOn").ValueKind == JsonValueKind.Null;
                Assert.Equal(
                    undated ? "care-reminder.no-due-date" : "care-reminder.due-date",
                    rule.GetProperty("id").GetString()
                );
                Assert.Contains(
                    undated ? "none is implied" : "No date was inferred",
                    rule.GetProperty("explanation").GetString()
                );
            });
            // Evidence of an unauthorized event must never be serialized.
            Assert.DoesNotContain(privateEvent.Id.ToString(), feed.RootElement.GetRawText());
            Assert.DoesNotContain(mismatchedEvent.Id.ToString(), feed.RootElement.GetRawText());
        }
        using (DbFixture.As(otherMember.Login))
        {
            var denied = await Assert.ThrowsAsync<McpException>(() => tool.List());
            Assert.Contains("login link for this session changed", denied.Message);
        }
    }

    /// <summary>Repeated source synchronization does not manufacture activity and corrected source dates update the existing identity.</summary>
    [DbFact]
    public async Task Activity_remains_stable_on_replay_and_updates_the_same_event_on_correction()
    {
        var owner = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "activity-replay"));
        var reminders = fx.Get<CareReminderService>();
        var source = ActivityReminder(owner.Id, "health");
        var first = await reminders.EnsureAsync(source);
        var tool = new ActivityTools(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            ContextFor(session)
        );
        using var scope = DbFixture.As(owner.Login);
        var initially = await tool.List();
        var replayed = await reminders.EnsureAsync(source);
        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(initially, await tool.List());

        var correctedDue = source.DueOn!.Value.AddDays(3);
        var corrected = await reminders.EnsureAsync(source with { DueOn = correctedDue });
        Assert.Equal(first.Id, corrected.Id);
        using var feed = JsonDocument.Parse(await tool.List());
        var updated = Assert.Single(feed.RootElement.GetProperty("events").EnumerateArray(), e =>
            e.GetProperty("id").GetGuid() == first.Id
        );
        Assert.Equal(first.Id, updated.GetProperty("id").GetGuid());
        Assert.Equal(
            correctedDue.ToString("yyyy-MM-dd"),
            updated.GetProperty("scheduledOn").GetString()
        );
        Assert.NotEqual(initially, feed.RootElement.GetRawText());
        // The evidence follows the corrected revision rather than the superseded one.
        Assert.Equal(
            updated.GetProperty("updatedAt").GetDateTimeOffset(),
            updated
                .GetProperty("evidence")
                .GetProperty("sources")[0]
                .GetProperty("recordedAt")
                .GetDateTimeOffset()
        );
    }

    /// <summary>A reminder with no due date explains that none is implied.</summary>
    [Fact]
    public void Activity_evidence_states_when_no_due_date_exists_and_when_one_was_manual()
    {
        var id = Guid.NewGuid();
        var none = JsonSerializer.Serialize(
            ActivityTools.Evidence("pets", id, null, false, DateTimeOffset.UnixEpoch)
        );
        Assert.Contains("care-reminder.no-due-date", none);
        Assert.Contains("no due date, so none is implied", none);
        var manual = JsonSerializer.Serialize(
            ActivityTools.Evidence(
                "health",
                id,
                new DateOnly(2030, 1, 2),
                true,
                DateTimeOffset.UnixEpoch
            )
        );
        Assert.Contains("a person entered this due date", manual);
    }

    private static CareDueEvent ActivityReminder(Guid subjectId, string lens) =>
        new(
            subjectId,
            lens,
            $"synthetic-source-{Guid.NewGuid():N}",
            "medication",
            "Synthetic due event",
            new DateOnly(2030, 1, 2)
        );

    /// <summary>Read receipts are account-owned, repeatable and bound to the exact activity revision.</summary>
    [DbFact]
    public async Task Activity_receipts_survive_reload_without_affecting_other_members_or_revisions()
    {
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        var one = Assert.IsType<MobileSession>(await Check(first.Login, "read-state"));
        var two = Assert.IsType<MobileSession>(await Check(second.Login, "read-state"));
        var privateEvent = await fx.Get<CareReminderService>()
            .EnsureAsync(ActivityReminder(second.Id, "health"));
        var pet = new DataSubject
        {
            Kind = DataSubjectKind.Pet,
            DisplayName = "Synthetic receipt pet " + Guid.NewGuid().ToString("N")[..8],
        };
        await using (var seed = fx.Core())
        {
            seed.DataSubjects.Add(pet);
            await seed.SaveChangesAsync();
        }
        var source = ActivityReminder(pet.Id, "pets");
        var shared = await fx.Get<CareReminderService>().EnsureAsync(source);
        var context = ContextFor(one);
        var tool = new ActivityTools(fx.Get<IDbContextFactory<CoreDbContext>>(), context);

        using (DbFixture.As(first.Login))
        {
            var original = await Event(tool, shared.Id);
            Assert.False(original.GetProperty("read").GetBoolean());
            var revision = original.GetProperty("updatedAt").GetDateTimeOffset();
            var denied = await Assert.ThrowsAsync<McpException>(() =>
                tool.MarkRead(privateEvent.Id, privateEvent.UpdatedAt)
            );
            Assert.Contains("no longer visible", denied.Message);
            await tool.MarkRead(shared.Id, revision);
            await tool.MarkRead(shared.Id, revision);
            Assert.True((await Event(tool, shared.Id)).GetProperty("read").GetBoolean());
            await using var db = fx.Core();
            Assert.Equal(
                1L,
                await db
                    .Database.SqlQuery<long>(
                        $"""SELECT COUNT(*) AS "Value" FROM notifications.activity_read_receipt WHERE account_id={one.AccountId} AND event_id={shared.Id}"""
                    )
                    .SingleAsync()
            );
            await fx.Get<CareReminderService>()
                .EnsureAsync(source with { DueOn = source.DueOn!.Value.AddDays(1) });
            Assert.False((await Event(tool, shared.Id)).GetProperty("read").GetBoolean());
            await Assert.ThrowsAsync<McpException>(() => tool.MarkRead(shared.Id, revision));
        }
        context.HttpContext!.Features.Set(two);
        using (DbFixture.As(second.Login))
            Assert.False((await Event(tool, shared.Id)).GetProperty("read").GetBoolean());
    }

    /// <summary>Notification choices default off, reject invalid times, and persist per linked account.</summary>
    [DbFact]
    public async Task Activity_preferences_are_opt_in_validated_and_account_specific()
    {
        var first = fx.NewPerson();
        var second = fx.NewPerson();
        var one = Assert.IsType<MobileSession>(await Check(first.Login, "preferences"));
        var two = Assert.IsType<MobileSession>(await Check(second.Login, "preferences"));
        var context = ContextFor(one);
        var tool = new ActivityTools(fx.Get<IDbContextFactory<CoreDbContext>>(), context);
        using (DbFixture.As(first.Login))
        {
            Assert.Contains("\"careReminders\":false", await tool.GetPreferences());
            foreach (var window in new (int?, int?)[] { (60, null), (-1, 7), (0, 1440), (9, 9) })
            {
                var invalid = await Assert.ThrowsAsync<McpException>(() =>
                    tool.SetPreferences(true, window.Item1, window.Item2)
                );
                Assert.Contains("distinct local times", invalid.Message);
            }
            var zoneError = await Assert.ThrowsAsync<McpException>(() =>
                tool.SetPreferences(true, timeZone: "Synthetic/Unavailable")
            );
            Assert.Contains("time zone", zoneError.Message);
            var saved = await tool.SetPreferences(true, 1320, 420);
            Assert.Equal(saved, await tool.SetPreferences(true, 1320, 420));
            Assert.Equal(saved, await tool.GetPreferences());
            Assert.Contains("\"quietStart\":1320", saved);
            Assert.Contains("\"quietEnd\":420", saved);
            var cleared = await tool.SetPreferences(false);
            Assert.Contains("\"quietStart\":null", cleared);
            Assert.Contains("\"quietEnd\":null", cleared);
            Assert.Equal(cleared, await tool.GetPreferences());
        }
        context.HttpContext!.Features.Set(two);
        using (DbFixture.As(second.Login))
        {
            var other = await tool.GetPreferences();
            Assert.Contains("\"careReminders\":false", other);
            Assert.Contains("\"quietStart\":null", other);
        }
    }

    private static async Task<JsonElement> Event(ActivityTools tool, Guid id)
    {
        using var payload = JsonDocument.Parse(await tool.List());
        return payload
            .RootElement.GetProperty("events")
            .EnumerateArray()
            .Single(row => row.GetProperty("id").GetGuid() == id)
            .Clone();
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;

        /// <summary>Supplies a controlled UTC time for consent and check intervals.</summary>
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static Guid Version(string json) =>
        JsonSerializer.Deserialize<JsonElement>(json).GetProperty("version").GetGuid();

    /// <summary>Confirmation is scoped to its own session and exact details and is idempotent across requests.</summary>
    [DbFact]
    public async Task Confirmed_action_binds_the_session_proof_and_executes_once()
    {
        var owner = fx.NewPerson();
        var unrelated = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "action-one"));
        var otherSession = Assert.IsType<MobileSession>(await Check(owner.Login, "action-two"));
        var stranger = Assert.IsType<MobileSession>(await Check(unrelated.Login, "action-one"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var clock = new Clock();
        var http = ContextFor(session);
        var monitor = new MonitorTools(factory, http, fx.Get<HealthTools>(), clock);
        var actions = new ConfirmedActionTools(
            factory,
            http,
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance
        );
        using var scope = DbFixture.As(owner.Login);
        var version = Version(await monitor.Change("daily", Guid.Empty, default));
        await monitor.Change("approve", version, default);

        var invalid = await Assert.ThrowsAsync<McpException>(() =>
            actions.Prepare("unknown", default)
        );
        Assert.Contains("list_sailfold_actions", invalid.Message);
        using var preview = JsonDocument.Parse(
            await actions.Prepare("pause_personal_reminder_monitor", default)
        );
        var proposal = preview.RootElement.GetProperty("proposalId").GetGuid();
        var hash = preview.RootElement.GetProperty("hash").GetString()!;
        var key = preview.RootElement.GetProperty("idempotencyKey").GetGuid();
        Assert.Contains(
            "Pause new foreground reminder checks",
            preview.RootElement.GetProperty("effect").GetString()
        );
        Assert.Contains("\"state\":\"active\"", await monitor.Inspect(default));

        var altered = await Assert.ThrowsAsync<McpException>(() =>
            actions.Confirm(proposal, new string('0', 64), key, default)
        );
        Assert.Contains("Prepare and review a new proposal", altered.Message);
        await Assert.ThrowsAsync<McpException>(() =>
            actions.Confirm(proposal, hash, Guid.NewGuid(), default)
        );
        http.HttpContext!.Features.Set(otherSession);
        await Assert.ThrowsAsync<McpException>(() => actions.Confirm(proposal, hash, key, default));
        using (DbFixture.As(unrelated.Login))
        {
            http.HttpContext!.Features.Set(stranger);
            await Assert.ThrowsAsync<McpException>(() =>
                actions.Confirm(proposal, hash, key, default)
            );
        }
        http.HttpContext!.Features.Set(session);
        var confirmations = await Task.WhenAll(
            actions.Confirm(proposal, hash, key, default),
            actions.Confirm(proposal, hash, key, default)
        );
        Assert.Equal(confirmations[0], confirmations[1]);
        using var receipt = JsonDocument.Parse(confirmations[0]);
        Assert.Equal("applied", receipt.RootElement.GetProperty("outcome").GetString());
        Assert.NotEqual(Guid.Empty, receipt.RootElement.GetProperty("receiptId").GetGuid());
        using var inspected = JsonDocument.Parse(await monitor.Inspect(default));
        Assert.Equal("paused", inspected.RootElement.GetProperty("state").GetString());
        Assert.Single(inspected.RootElement.GetProperty("history").EnumerateArray(), entry =>
            entry.GetProperty("operation").GetString() == "pause"
        );
    }

    /// <summary>Expired and changed proposals record an outcome without altering the monitor.</summary>
    [DbFact]
    public async Task Expired_and_changed_action_proposals_do_not_execute()
    {
        var owner = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "expiry"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var clock = new Clock();
        var http = ContextFor(session);
        var monitor = new MonitorTools(factory, http, fx.Get<HealthTools>(), clock);
        var actions = new ConfirmedActionTools(
            factory,
            http,
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance
        );
        using var scope = DbFixture.As(owner.Login);
        var version = Version(await monitor.Change("daily", Guid.Empty, default));
        await monitor.Change("approve", version, default);

        async Task<JsonElement> Prepare() =>
            JsonSerializer.Deserialize<JsonElement>(
                await actions.Prepare("pause_personal_reminder_monitor", default)
            );
        async Task<string> Confirm(JsonElement proposal) =>
            await actions.Confirm(
                proposal.GetProperty("proposalId").GetGuid(),
                proposal.GetProperty("hash").GetString()!,
                proposal.GetProperty("idempotencyKey").GetGuid(),
                default
            );

        var expires = await Prepare();
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Contains("\"outcome\":\"expired\"", await Confirm(expires));
        Assert.Contains("\"state\":\"active\"", await monitor.Inspect(default));
        var changed = await Prepare();
        await monitor.Change("emergency", Guid.Empty, default);
        Assert.Contains("\"outcome\":\"resource-changed\"", await Confirm(changed));
        Assert.Contains("\"state\":\"emergency\"", await monitor.Inspect(default));
    }

    /// <summary>Credit-report deletion requires an unexpired approval from the preparing native session.</summary>
    [DbFact]
    public async Task Credit_report_deletion_requires_current_proof_and_rechecks_guardianship()
    {
        var owner = fx.NewPerson();
        var child = fx.NewPerson();
        var stranger = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "report-delete"));
        var otherSession = Assert.IsType<MobileSession>(await Check(owner.Login, "report-other"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var finance = fx.Get<IDbContextFactory<FinanceDbContext>>();
        var clock = new Clock();
        var http = ContextFor(session);
        using var scope = DbFixture.As(owner.Login);
        var creditReports = fx.Get<CreditReportImportFlow>();
        var tools = new ConfirmedActionTools(
            factory,
            http,
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance,
            creditReports: creditReports
        );
        var guardianship = new Guardianship
        {
            GuardianId = owner.Id,
            ChildId = child.Id,
            StartsOn = TimeProvider.System.Today().AddDays(-1),
        };
        await using (var core = await factory.CreateDbContextAsync())
        {
            core.Guardianships.Add(guardianship);
            await core.SaveChangesAsync();
        }

        CreditReport Report(Guid subject) =>
            new()
            {
                SubjectId = subject,
                Bureau = CreditReportBureaus.Equifax,
                ReportDate = new DateOnly(2025, 1, 15),
                PageCount = 1,
                ContentHash = Guid.NewGuid().ToString("N"),
                ExtractedPages = "[\"Synthetic text stays out of the preview\"]",
            };
        var ownReport = Report(owner.Id);
        var childReport = Report(child.Id);
        var otherReport = Report(stranger.Id);
        await using (var db = await finance.CreateDbContextAsync())
        {
            db.CreditReports.AddRange(ownReport, childReport, otherReport);
            await db.SaveChangesAsync();
        }

        await using (var core = await factory.CreateDbContextAsync())
        {
            await using var transaction = await core.Database.BeginTransactionAsync();
            var account = await core.PersonAccounts.SingleAsync(row => row.Id == session.AccountId);
            Assert.True(
                await creditReports.DeleteConfirmedAsync(core, account, ownReport.Id, default)
            );
            await transaction.RollbackAsync();
        }

        async Task<JsonElement> Prepare(Guid target) =>
            JsonSerializer.Deserialize<JsonElement>(
                await tools.Prepare(ConfirmedActionTools.DeleteReport, default, target.ToString())
            );
        Task<string> Confirm(JsonElement proposal, string? hash = null) =>
            tools.Confirm(
                proposal.GetProperty("proposalId").GetGuid(),
                hash ?? proposal.GetProperty("hash").GetString()!,
                proposal.GetProperty("idempotencyKey").GetGuid(),
                default
            );

        Assert.Contains(
            "reportId from list_credit_reports",
            (
                await Assert.ThrowsAsync<McpException>(() =>
                    tools.Prepare(ConfirmedActionTools.DeleteReport, default, "wrong")
                )
            ).Message
        );
        Assert.Contains(
            "unavailable for deletion",
            (await Assert.ThrowsAsync<McpException>(() => Prepare(otherReport.Id))).Message
        );
        var expired = await Prepare(ownReport.Id);
        var effect = expired.GetProperty("effect").GetString();
        Assert.Contains(owner.Name, effect);
        Assert.Contains("2025-01-15", effect);
        Assert.Contains(ownReport.Id.ToString(), effect);
        Assert.DoesNotContain("Synthetic text", effect);
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Contains("\"outcome\":\"expired\"", await Confirm(expired));

        var childProposal = await Prepare(childReport.Id);
        await using (var core = await factory.CreateDbContextAsync())
            await core.Guardianships.Where(row => row.Id == guardianship.Id).ExecuteDeleteAsync();
        Assert.Contains("\"outcome\":\"resource-changed\"", await Confirm(childProposal));
        // Both refusals are on record: preparing against someone else's report, and confirming after losing guardianship.
        await using (var core = await factory.CreateDbContextAsync())
            foreach (var subject in new[] { stranger.Id, child.Id })
                Assert.Equal(
                    1,
                    await core.AccessLog.CountAsync(row =>
                        row.SubjectId == subject
                        && row.CallerPersonId == owner.Id
                        && row.Tool == ConfirmedActionTools.DeleteReport
                        && row.Outcome == "denied"
                    )
                );
        await using (var db = await finance.CreateDbContextAsync())
            Assert.True(await db.CreditReports.AnyAsync(report => report.Id == childReport.Id));

        var proposal = await Prepare(ownReport.Id);
        Assert.Contains(
            "confirmation fields",
            (
                await Assert.ThrowsAsync<McpException>(() => Confirm(proposal, new string('0', 64)))
            ).Message
        );
        http.HttpContext!.Features.Set(otherSession);
        Assert.Contains(
            "does not match this session",
            (await Assert.ThrowsAsync<McpException>(() => Confirm(proposal))).Message
        );
        http.HttpContext.Features.Set(session);
        await using (var db = await finance.CreateDbContextAsync())
            Assert.True(await db.CreditReports.AnyAsync(report => report.Id == ownReport.Id));

        var receipt = await Confirm(proposal);
        Assert.Contains("\"outcome\":\"applied\"", receipt);
        Assert.Equal(receipt, await Confirm(proposal));
        await using (var core = await factory.CreateDbContextAsync())
            Assert.Equal(
                1,
                await core.AccessLog.CountAsync(row =>
                    row.SubjectId == owner.Id
                    && row.Tool == ConfirmedActionTools.DeleteReport
                    && row.Outcome == "allowed"
                )
            );
        await using (var db = await finance.CreateDbContextAsync())
        {
            Assert.False(await db.CreditReports.AnyAsync(report => report.Id == ownReport.Id));
            Assert.True(await db.CreditReports.AnyAsync(report => report.Id == childReport.Id));
            Assert.True(await db.CreditReports.AnyAsync(report => report.Id == otherReport.Id));
            Assert.Equal(
                1,
                await db.ChangeLog.CountAsync(row =>
                    row.RecordId == ownReport.Id
                    && row.Kind == "credit_report"
                    && row.Action == "delete"
                )
            );
        }
    }

    /// <summary>Native credit-report deletes go through preparation and confirmation.</summary>
    [Fact]
    public void Native_credit_report_deletion_blocks_the_direct_tool()
    {
        var native = ContextFor(
            new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())
        ).HttpContext;
        Assert.False(
            ConfirmedActionTools.DirectCallAllowed(native, ConfirmedActionTools.DeleteReport)
        );
        Assert.True(ConfirmedActionTools.DirectCallAllowed(native, "list_credit_reports"));
        Assert.True(
            ConfirmedActionTools.DirectCallAllowed(
                new DefaultHttpContext(),
                ConfirmedActionTools.DeleteReport
            )
        );
    }

    /// <summary>Revoking a health share needs a fresh proposal bound to the share and session, and fails closed otherwise.</summary>
    [DbFact]
    public async Task Health_share_revocation_requires_valid_current_proof()
    {
        var owner = fx.NewPerson();
        var friend = fx.NewPerson();
        var access = fx.Get<Sailfold.Lens.Health.Services.AccessService>();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "share-revoke"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var clock = new Clock();
        var http = ContextFor(session);
        var actions = new ConfirmedActionTools(
            factory,
            http,
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance,
            access: access
        );
        using var scope = DbFixture.As(owner.Login);
        async Task<Guid> Share() =>
            (
                await access.CreateGrantAsync(
                    await access.GetCallerAsync(),
                    owner.Id,
                    friend.Id,
                    false,
                    null,
                    null
                )
            ).Id;
        async Task<bool> Active(Guid id)
        {
            await using var core = await factory.CreateDbContextAsync();
            return (await core.AccessGrants.AsNoTracking().SingleAsync(g => g.Id == id)).RevokedAt
                is null;
        }
        async Task<JsonElement> Prepare(Guid id) =>
            JsonSerializer.Deserialize<JsonElement>(
                await actions.Prepare("revoke_health_share", default, id.ToString())
            );
        Task<string> Confirm(JsonElement p, string? hash = null) =>
            actions.Confirm(
                p.GetProperty("proposalId").GetGuid(),
                hash ?? p.GetProperty("hash").GetString()!,
                p.GetProperty("idempotencyKey").GetGuid(),
                default
            );

        // Missing or malformed target and a share that does not exist are refused before any proposal exists.
        await Assert.ThrowsAsync<McpException>(() =>
            actions.Prepare("revoke_health_share", default)
        );
        await Assert.ThrowsAsync<McpException>(() =>
            actions.Prepare("revoke_health_share", default, "not-a-guid")
        );
        await Assert.ThrowsAnyAsync<Exception>(() =>
            actions.Prepare("revoke_health_share", default, Guid.NewGuid().ToString())
        );

        // Invalid proof: a blank hash, an altered hash, and a wrong key leave the share active.
        var shareId = await Share();
        var proposal = await Prepare(shareId);
        Assert.Contains(
            "Withdraw the named health share",
            proposal.GetProperty("effect").GetString()
        );
        Assert.True(await Active(shareId));
        await Assert.ThrowsAsync<McpException>(() => Confirm(proposal, "abc"));
        await Assert.ThrowsAsync<McpException>(() => Confirm(proposal, new string('0', 64)));
        await Assert.ThrowsAsync<McpException>(() =>
            actions.Confirm(
                proposal.GetProperty("proposalId").GetGuid(),
                proposal.GetProperty("hash").GetString()!,
                Guid.NewGuid(),
                default
            )
        );
        Assert.True(await Active(shareId));

        // Explicit confirmation applies once; an identical retry returns the same receipt.
        var first = await Confirm(proposal);
        Assert.Contains("\"outcome\":\"applied\"", first);
        Assert.Equal(first, await Confirm(proposal));
        Assert.False(await Active(shareId));

        // Stale: the proposal expires, or the share is withdrawn after preparation.
        var expiring = await Prepare(await Share());
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Contains("\"outcome\":\"expired\"", await Confirm(expiring));
        var changedId = await Share();
        var changed = await Prepare(changedId);
        await access.RevokeGrantAsync(await access.GetCallerAsync(), changedId);
        Assert.Contains("\"outcome\":\"resource-changed\"", await Confirm(changed));
        await Assert.ThrowsAsync<McpException>(() => Prepare(changedId));
    }

    /// <summary>A native session deletes health data only through prepare and confirm, and only what it reviewed.</summary>
    [DbFact]
    public async Task Health_data_deletion_is_confirmed_against_the_reviewed_counts()
    {
        var owner = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "delete-health"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var clock = new Clock();
        var actions = new ConfirmedActionTools(
            factory,
            ContextFor(session),
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance,
            access: fx.Get<Sailfold.Lens.Health.Services.AccessService>(),
            healthData: fx.Get<Sailfold.Lens.Health.Services.HealthDataDeletionService>()
        );
        using var scope = DbFixture.As(owner.Login);
        var reminders = fx.Get<CareReminderService>();
        Task<CareReminder> Remind(string key) =>
            reminders.EnsureAsync(
                ActivityReminder(owner.Id, "health") with
                {
                    EventKey = key + owner.Id,
                }
            );
        async Task<int> Count()
        {
            await using var core = await factory.CreateDbContextAsync();
            return await core.CareReminders.CountAsync(r => r.SubjectId == owner.Id);
        }
        async Task<string> PrepareAndConfirm(Func<Task>? between = null)
        {
            var p = JsonSerializer.Deserialize<JsonElement>(
                await actions.Prepare("delete_health_data", default, "me")
            );
            Assert.Contains("cannot be undone", p.GetProperty("effect").GetString());
            if (between is not null)
                await between();
            return await actions.Confirm(
                p.GetProperty("proposalId").GetGuid(),
                p.GetProperty("hash").GetString()!,
                p.GetProperty("idempotencyKey").GetGuid(),
                default
            );
        }

        await Assert.ThrowsAsync<McpException>(() =>
            actions.Prepare("delete_health_data", default, "me")
        );
        await Remind("first");

        Assert.Contains(
            "\"outcome\":\"resource-changed\"",
            await PrepareAndConfirm(() => Remind("second"))
        );
        Assert.Equal(2, await Count());
        Assert.Contains("\"outcome\":\"applied\"", await PrepareAndConfirm());
        Assert.Equal(0, await Count());

        var native = ContextFor(session).HttpContext;
        Assert.False(ConfirmedActionTools.DirectCallAllowed(native, "delete_health_data"));
    }

    /// <summary>A native session disconnects a health system only through prepare and confirm, and can finish a failed token removal.</summary>
    [DbFact]
    public async Task Health_system_disconnection_is_prepared_confirmed_and_finished()
    {
        var owner = fx.NewPerson();
        var stranger = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "disconnect-health"));
        var other = Assert.IsType<MobileSession>(await Check(stranger.Login, "disconnect-health"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var provider = fx.NewHealthProvider("Disconnect");
        var connection = new Sailfold.Lens.Health.Models.HealthConnection
        {
            SubjectId = owner.Id,
            ProviderId = provider.Id,
            FhirBase = "https://fhir.example.test",
            PatientFhirId = "synthetic-" + owner.Id,
            RefreshTokenSecretId = "synthetic-secret",
        };
        await using (var health = fx.Health())
        {
            health.Providers.Add(provider);
            health.HealthConnections.Add(connection);
            await health.SaveChangesAsync();
        }
        var tokens = new FlakyTokens();
        var gate = new Sailfold.Lens.Health.Services.HealthSyncGate("Global\\Sailfold.Tests." + Guid.NewGuid().ToString("N"));
        var disconnection = new Sailfold.Lens.Health.Services.HealthConnectionDisconnectService(
            fx.Get<IDbContextFactory<Sailfold.Lens.Health.HealthDbContext>>(),
            factory,
            fx.Get<Sailfold.Lens.Health.Services.AccessService>(),
            tokens,
            gate
        );
        var http = ContextFor(session);
        var actions = new ConfirmedActionTools(
            factory,
            http,
            new Clock(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance,
            healthConnections: disconnection
        );
        async Task<JsonElement> Prepare() =>
            JsonSerializer.Deserialize<JsonElement>(
                await actions.Prepare("disconnect_health_connection", default, connection.Id.ToString())
            );
        Task<string> Confirm(JsonElement p) =>
            actions.Confirm(
                p.GetProperty("proposalId").GetGuid(),
                p.GetProperty("hash").GetString()!,
                p.GetProperty("idempotencyKey").GetGuid(),
                default
            );

        Assert.False(ConfirmedActionTools.DirectCallAllowed(http.HttpContext, "disconnect_health_connection"));
        using (DbFixture.As(stranger.Login))
        {
            http.HttpContext!.Features.Set(other);
            await Assert.ThrowsAsync<McpException>(() => Prepare());
        }
        http.HttpContext!.Features.Set(session);
        using var scope = DbFixture.As(owner.Login);
        var first = await Prepare();
        Assert.Contains(provider.Name, first.GetProperty("effect").GetString());

        using (await gate.TryEnterAsync(TimeSpan.Zero))
            Assert.Contains("\"outcome\":\"sync-running\"", await Confirm(first));

        tokens.Fail = true;
        Assert.Contains("\"outcome\":\"cleanup-pending\"", await Confirm(await Prepare()));
        tokens.Fail = false;
        Assert.Contains("\"outcome\":\"applied\"", await Confirm(await Prepare()));

        await using (var health = fx.Health())
            Assert.False(await health.HealthConnections.AnyAsync(c => c.Id == connection.Id));
        await Assert.ThrowsAsync<McpException>(() => Prepare());
    }

    private sealed class FlakyTokens : Sailfold.Lens.Health.Services.IRefreshTokenStore
    {
        public bool Fail { get; set; }

        public Task<string> CreateAsync(string name, string value, CancellationToken ct) =>
            Task.FromResult("synthetic-secret");

        public Task<string> ReadAsync(string secretId, CancellationToken ct) => Task.FromResult("");

        public Task WriteAsync(string secretId, string value, CancellationToken ct) => Task.CompletedTask;

        public Task DeleteAsync(string secretId, CancellationToken ct) =>
            Fail ? throw new InvalidOperationException("synthetic refusal") : Task.CompletedTask;
    }

    /// <summary>Native sessions cannot call the direct share revocation tool; other clients and tools are unaffected.</summary>
    [Fact]
    public void Native_sessions_must_use_prepared_share_revocation()
    {
        var native = new DefaultHttpContext();
        native.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.False(ConfirmedActionTools.DirectCallAllowed(native, "revoke_health_share"));
        Assert.False(ConfirmedActionTools.DirectCallAllowed(native, "disconnect_bank_connection"));
        Assert.True(
            ConfirmedActionTools.DirectCallAllowed(
                new DefaultHttpContext(),
                "disconnect_bank_connection"
            )
        );
        Assert.True(ConfirmedActionTools.DirectCallAllowed(native, "list_health_shares"));
        Assert.True(
            ConfirmedActionTools.DirectCallAllowed(new DefaultHttpContext(), "revoke_health_share")
        );
        Assert.True(ConfirmedActionTools.DirectCallAllowed(null, "revoke_health_share"));
    }

    /// <summary>A denied proposal never executes, history shows each decision, and pending proposals are capped.</summary>
    [DbFact]
    public async Task Denied_action_never_executes_and_history_and_pending_limit_are_enforced()
    {
        var owner = fx.NewPerson();
        var unrelated = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "deny-one"));
        var stranger = Assert.IsType<MobileSession>(await Check(unrelated.Login, "deny-one"));
        var factory = fx.Get<IDbContextFactory<CoreDbContext>>();
        var clock = new Clock();
        var http = ContextFor(session);
        var monitor = new MonitorTools(factory, http, fx.Get<HealthTools>(), clock);
        var actions = new ConfirmedActionTools(
            factory,
            http,
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedActionTools>.Instance
        );
        using var scope = DbFixture.As(owner.Login);
        var version = Version(await monitor.Change("daily", Guid.Empty, default));
        await monitor.Change("approve", version, default);

        async Task<JsonElement> Prepare() =>
            JsonSerializer.Deserialize<JsonElement>(
                await actions.Prepare("pause_personal_reminder_monitor", default)
            );
        var first = await Prepare();
        var firstId = first.GetProperty("proposalId").GetGuid();
        using (DbFixture.As(unrelated.Login))
        {
            http.HttpContext!.Features.Set(stranger);
            var foreign = await Assert.ThrowsAsync<McpException>(() =>
                actions.Deny(firstId, default)
            );
            Assert.Contains("list_sailfold_action_history", foreign.Message);
            using var theirs = JsonDocument.Parse(await actions.History(default));
            Assert.Empty(theirs.RootElement.EnumerateArray());
        }
        http.HttpContext!.Features.Set(session);
        await Assert.ThrowsAsync<McpException>(() => actions.Deny(Guid.Empty, default));

        var denied = await actions.Deny(firstId, default);
        Assert.Contains("\"outcome\":\"denied\"", denied);
        Assert.Equal(denied, await actions.Deny(firstId, default));
        Assert.Contains(
            "\"outcome\":\"denied\"",
            await actions.Confirm(
                firstId,
                first.GetProperty("hash").GetString()!,
                first.GetProperty("idempotencyKey").GetGuid(),
                default
            )
        );
        Assert.Contains("\"state\":\"active\"", await monitor.Inspect(default));

        var pending = new List<JsonElement>();
        for (var i = 0; i < 3; i++)
            pending.Add(await Prepare());
        var capped = await Assert.ThrowsAsync<McpException>(() =>
            actions.Prepare("pause_personal_reminder_monitor", default)
        );
        Assert.Contains("deny_sailfold_action", capped.Message);
        await actions.Deny(pending[0].GetProperty("proposalId").GetGuid(), default);
        await Prepare();
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Contains(
            "\"outcome\":\"expired\"",
            await actions.Deny(pending[1].GetProperty("proposalId").GetGuid(), default)
        );

        using var history = JsonDocument.Parse(await actions.History(default));
        var statuses = history
            .RootElement.EnumerateArray()
            .Select(row => row.GetProperty("status").GetString())
            .ToList();
        Assert.Equal(5, statuses.Count);
        Assert.Equal(2, statuses.Count(status => status == "denied"));
        Assert.Equal(3, statuses.Count(status => status == "expired"));
        Assert.DoesNotContain("hash", history.RootElement.GetRawText());
    }

    /// <summary>Checking is opt-in, serialized, rate limited across devices, and stopped by either pause.</summary>
    [DbFact]
    public async Task Monitor_requires_current_consent_and_respects_limits()
    {
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "one"));
        var second = Assert.IsType<MobileSession>(await Check(owner.Login, "two"));
        var unrelated = Assert.IsType<MobileSession>(await Check(other.Login, "one"));
        var clock = new Clock();
        var http = ContextFor(session);
        var tools = new MonitorTools(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            http,
            fx.Get<HealthTools>(),
            clock
        );
        using var scope = DbFixture.As(owner.Login);
        Assert.Equal("[]", await tools.Check(default));
        var proposal = Version(await tools.Change("daily", Guid.Empty, default));
        Assert.Equal("[]", await tools.Check(default));
        using (DbFixture.As(other.Login))
        {
            await Assert.ThrowsAsync<McpException>(() => tools.Inspect(default));
            await Assert.ThrowsAsync<McpException>(() =>
                tools.Change("approve", proposal, default)
            );
            http.HttpContext!.Features.Set(unrelated);
            Assert.Equal(Guid.Empty, Version(await tools.Inspect(default)));
            await Assert.ThrowsAsync<McpException>(() =>
                tools.Change("approve", proposal, default)
            );
            Assert.Equal("[]", await tools.Check(default));
        }
        http.HttpContext!.Features.Set(second);
        var denied = Version(await tools.Change("deny", proposal, default));
        await Assert.ThrowsAsync<McpException>(() => tools.Change("approve", proposal, default));
        proposal = Version(await tools.Change("daily", denied, default));
        clock.Now = clock.Now.AddMinutes(11);
        await Assert.ThrowsAsync<McpException>(() => tools.Change("approve", proposal, default));
        var updated = Version(await tools.Change("weekly", proposal, default));
        var active = Version(await tools.Change("approve", updated, default));
        await Assert.ThrowsAsync<McpException>(() => tools.Change("approve", updated, default));
        await Assert.ThrowsAsync<McpException>(() => tools.Change("daily", active, default));
        var results = await Task.WhenAll(tools.Check(default), tools.Check(default));
        Assert.Single(results, x => x.Contains("\"due\":0"));
        Assert.Single(results, x => x == "[]");
        http.HttpContext.Features.Set(session);
        clock.Now = clock.Now.AddDays(6);
        Assert.Equal("[]", await tools.Check(default));
        clock.Now = clock.Now.AddDays(1);
        Assert.Contains("\"due\":0", await tools.Check(default));
        var paused = Version(
            await tools.Change("pause", Version(await tools.Inspect(default)), default)
        );
        clock.Now = clock.Now.AddDays(8);
        Assert.Equal("[]", await tools.Check(default));
        await Assert.ThrowsAsync<McpException>(() => tools.Change("approve", paused, default));
        var daily = Version(await tools.Change("daily", paused, default));
        await tools.Change("approve", daily, default);
        var stopped = Version(await tools.Change("emergency", Guid.Empty, default));
        Assert.Equal("[]", await tools.Check(default));
        await Assert.ThrowsAsync<McpException>(() => tools.Change("approve", daily, default));
        await tools.Change("revoke", stopped, default);
        Assert.Equal("[]", await tools.Check(default));
        var history = await tools.Inspect(default);
        Assert.Contains("emergency", history);
        Assert.Contains("checked", history);
        await using (var db = fx.Core())
        {
            await db
                .PersonAccounts.Where(account => account.Id == session.AccountId)
                .ExecuteDeleteAsync();
            var events = await db
                .Database.SqlQuery<Guid>(
                    $"""SELECT version AS "Value" FROM mobile.monitor_event WHERE account_id={session.AccountId}"""
                )
                .ToListAsync();
            Assert.Contains(stopped, events);
        }
        await Assert.ThrowsAsync<McpException>(() => tools.Inspect(default));
        Assert.DoesNotContain(owner.Login, history);
        Assert.DoesNotContain(owner.Name, history);
        http.HttpContext.Features.Set<MobileSession>(null);
        await Assert.ThrowsAsync<McpException>(() => tools.Check(default));
    }

    /// <summary>A reminder counts as due from the household's day, which can be ahead of the UTC date.</summary>
    [DbFact]
    public async Task A_monitor_check_counts_reminders_due_on_the_households_day()
    {
        var owner = fx.NewPerson();
        var session = Assert.IsType<MobileSession>(await Check(owner.Login, "monitor-day"));
        // Still 28 February in UTC, already 1 March five hours east.
        var clock = new HouseholdTestClock("2030-02-28T22:00:00Z", 5);
        var health = ActivatorUtilities.CreateInstance<HealthTools>(fx.Services!, clock);
        var monitor = new MonitorTools(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            ContextFor(session),
            health,
            clock
        );
        using var scope = DbFixture.As(owner.Login);
        await health.AddSelfReportedHealthFact(
            """{"resourceType":"ServiceRequest","status":"active","occurrenceDateTime":"2030-03-01","code":{"text":"Synthetic monitored panel"}}"""
        );
        using var reminders = JsonDocument.Parse(await health.GetHealthReminders("me"));
        var id = Assert.Single(reminders.RootElement.EnumerateArray()).GetProperty("id").GetString()!;
        await health.SetHealthReminderOptIn(id, true, "me");
        var version = Version(await monitor.Change("daily", Guid.Empty, default));
        await monitor.Change("approve", version, default);

        Assert.Contains("\"due\":1", await monitor.Check(default));
    }
}
