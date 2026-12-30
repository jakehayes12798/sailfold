using System.Security.Claims;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Home server status: who may ask, and which conditions a status file raises. Synthetic drives and services, no database.</summary>
public sealed class HostStatusTests : IDisposable
{
    private const string Admin = "https://test.example/|admin";
    private const string Member = "https://test.example/|member";
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string path = Path.Combine(Path.GetTempPath(), $"sf-host-status-{Guid.NewGuid():N}.json");

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Accessor(HttpContext context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    public void Dispose() => File.Delete(path);

    private static GatewayOptions Options() =>
        new() { HostWatch = new() { Administrators = [Admin] } };

    private static HttpContext Caller(string login)
    {
        var parts = login.Split('|', 2);
        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new("iss", parts[0]), new("sub", parts[1]), new(GatewayPolicy.AccessClaim, "write")],
                    "test"
                )
            ),
        };
    }

    private HostStatusTools Tools(string login) =>
        new(
            Options(),
            new ConfigurationBuilder()
                .AddInMemoryCollection([new("Gateway:HostWatch:StatusPath", path)])
                .Build(),
            new Accessor(Caller(login)),
            new FixedClock()
        );

    private static HostSnapshot Snapshot(
        bool low = false,
        bool? stale = false,
        TimeSpan age = default
    ) =>
        new(
            Now - age,
            [new("C:", 1000, 500, false), new("D:", 2000, low ? 1 : 900, low)],
            [new("Synthetic disk", "SSD", "Healthy")],
            stale is { } value ? new(Now.AddHours(-2), value) : null,
            Now,
            [new("D:", "SyntheticFolder", 42, true)],
            []
        );

    private void Write(HostSnapshot snapshot) =>
        File.WriteAllText(path, JsonSerializer.Serialize(snapshot, JsonSerializerOptions.Web));

    /// <summary>An administrator gets the current values.</summary>
    [Fact]
    public async Task An_administrator_gets_the_current_status()
    {
        Write(Snapshot(low: true) with { MediaServerRunning = false });

        var reply = JsonDocument.Parse(await Tools(Admin).GetStorageStatus()).RootElement;

        Assert.False(reply.GetProperty("outOfDate").GetBoolean());
        var status = reply.GetProperty("status");
        Assert.Equal(2, status.GetProperty("drives").GetArrayLength());
        Assert.Equal(1, status.GetProperty("drives")[1].GetProperty("freeBytes").GetInt64());
        Assert.Equal("Healthy", status.GetProperty("driveHealth")[0].GetProperty("status").GetString());
        Assert.False(status.GetProperty("mediaServerRunning").GetBoolean());
        Assert.Equal("SyntheticFolder", status.GetProperty("folders")[0].GetProperty("name").GetString());
    }

    /// <summary>Another member does not see the tool and is refused if they call it.</summary>
    [Fact]
    public async Task Another_member_is_refused()
    {
        Write(Snapshot());

        Assert.False(GatewayPolicy.MayCall(Options(), Caller(Member), HostStatusTools.ToolName));
        Assert.True(GatewayPolicy.MayCall(Options(), Caller(Admin), HostStatusTools.ToolName));
        var refusal = await Assert.ThrowsAsync<McpException>(() => Tools(Member).GetStorageStatus());
        Assert.Contains("administrators", refusal.Message);
        Assert.DoesNotContain("SyntheticFolder", refusal.Message);
    }

    /// <summary>With no HostWatch list, the database explorer's administrators are used; with neither, nobody is one.</summary>
    [Fact]
    public void Administrators_default_to_the_admin_explorer_users()
    {
        Assert.True(new GatewayOptions { Admin = new() { Users = [Admin] } }.IsHostAdministrator(Admin));
        Assert.False(new GatewayOptions().IsHostAdministrator(Admin));
        Assert.False(new GatewayOptions().HasHostAdministrators);
    }

    /// <summary>A missing or damaged file names the next step.</summary>
    [Theory]
    [InlineData(null, "watch-host.ps1 -Register")]
    [InlineData("not json", "could not be read")]
    [InlineData("{}", "no drives")]
    public async Task An_unusable_status_file_names_the_next_step(string? content, string expected)
    {
        if (content is not null)
            await File.WriteAllTextAsync(path, content);

        var failure = await Assert.ThrowsAsync<McpException>(() => Tools(Admin).GetStorageStatus());

        Assert.Contains(expected, failure.Message);
    }

    /// <summary>Each problem raises its own condition, and no alert text names a folder.</summary>
    [Fact]
    public void Each_problem_raises_its_condition()
    {
        var conditions = HostStatus.Conditions(Snapshot(low: true, stale: true), Now);

        Assert.Equal(
            ["space:D:", "backup"],
            conditions.Where(c => c.Active).Select(c => c.Key)
        );
        Assert.All(conditions, c => Assert.DoesNotContain("SyntheticFolder", c.Problem + c.Recovery));
        Assert.DoesNotContain(HostStatus.Conditions(Snapshot(), Now), c => c.Active);
    }

    /// <summary>A media server that stops answering is its own condition, and it clears when it answers again.</summary>
    [Fact]
    public void A_stopped_media_server_raises_and_clears_its_condition()
    {
        var down = HostStatus.Conditions(Snapshot() with { MediaServerRunning = false }, Now);
        var up = HostStatus.Conditions(Snapshot() with { MediaServerRunning = true }, Now);

        Assert.Equal("media-server", Assert.Single(down, c => c.Active).Key);
        Assert.False(Assert.Single(up, c => c.Key == "media-server").Active);
    }

    /// <summary>A value the check could not tell neither raises nor clears an alert.</summary>
    [Fact]
    public void Unchecked_services_are_left_out()
    {
        var keys = HostStatus.Conditions(Snapshot(stale: null), Now).Select(c => c.Key);

        Assert.Equal(["watch", "space:C:", "space:D:"], keys);
    }

    /// <summary>A stopped check is its own problem and settles nothing else.</summary>
    [Fact]
    public void An_old_status_only_says_the_check_stopped()
    {
        var condition = Assert.Single(
            HostStatus.Conditions(Snapshot(low: true, age: TimeSpan.FromHours(1)), Now)
        );

        Assert.Equal("watch", condition.Key);
        Assert.True(condition.Active);
    }

    /// <summary>A mount path is not repeated in an alert.</summary>
    [Fact]
    public void A_mount_path_is_not_put_in_an_alert()
    {
        var snapshot = Snapshot() with { Drives = [new("/mnt/private-name", 10, 1, true)] };

        var condition = HostStatus.Conditions(snapshot, Now).Single(c => c.Active);

        Assert.DoesNotContain("private-name", condition.Problem + condition.Recovery);
    }
}

/// <summary>Alert state and delivery: one alert per problem, one recovery, administrators only.</summary>
public sealed class HostAlertTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateTimeOffset Noon = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeProvider : IPushProvider
    {
        public List<PushMessage> Sent { get; } = [];
        public PushSendOutcome Outcome { get; set; } = PushSendOutcome.Accepted;

        public Task<PushSendOutcome> SendAsync(PushMessage message, CancellationToken ct)
        {
            if (Outcome == PushSendOutcome.Accepted)
                Sent.Add(message);
            return Task.FromResult(Outcome);
        }
    }

    private IDbContextFactory<CoreDbContext> Factory => fx.Get<IDbContextFactory<CoreDbContext>>();

    private async Task<(string Login, Guid Person, string Token)> Browser()
    {
        var person = fx.NewPerson();
        var token = "https://push.example/" + Guid.NewGuid().ToString("N");
        await using var db = fx.Core();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO notifications.push_registration (id,person_id,account_id,provider,token,permission_granted,updated_at,p256dh,auth,signed_in_at)
            SELECT {Guid.NewGuid()},a.person_id,a.id,'webpush',{token},true,now(),'synthetic-key','synthetic-auth',{Noon}
            FROM core.person_account a WHERE a.login={person.Login}
            """
        );
        return (person.Login, person.Id, token);
    }

    // Alerts are shared rows, so each test reads only the ones it raised.
    private static List<string> Bodies(FakeProvider provider, string token, string key) =>
        [.. provider.Sent.Where(m => m.Token == token && m.Body.Contains(key)).Select(m => m.PublicBody!)];

    private static Task Set(HostAlerts alerts, string key, bool active, DateTimeOffset at) =>
        alerts.SetAsync(key, active, key + " problem", key + " recovered", at);

    /// <summary>A persisting problem alerts once and its end once, to administrators only.</summary>
    [DbFact]
    public async Task One_alert_and_one_recovery_reach_only_administrators()
    {
        var admin = await Browser();
        var other = await Browser();
        var provider = new FakeProvider();
        var alerts = new HostAlerts(Factory, provider, login => login == admin.Login);
        var key = "test-" + Guid.NewGuid().ToString("N");

        await Set(alerts, key, false, Noon);
        await alerts.DeliverAsync(Noon);
        Assert.Empty(Bodies(provider, admin.Token, key));

        for (var minute = 1; minute <= 3; minute++)
        {
            await Set(alerts, key, true, Noon.AddMinutes(minute));
            await alerts.DeliverAsync(Noon.AddMinutes(minute));
        }
        for (var minute = 4; minute <= 6; minute++)
        {
            await Set(alerts, key, false, Noon.AddMinutes(minute));
            await alerts.DeliverAsync(Noon.AddMinutes(minute));
        }

        Assert.Equal([key + " problem", key + " recovered"], Bodies(provider, admin.Token, key));
        Assert.DoesNotContain(provider.Sent, m => m.Token == other.Token);

        await Set(alerts, key, true, Noon.AddMinutes(7));
        await alerts.DeliverAsync(Noon.AddMinutes(7));
        Assert.Equal(3, Bodies(provider, admin.Token, key).Count);
    }

    /// <summary>A failed send is retried, and a problem that ended before it was sent brings no lone recovery.</summary>
    [DbFact]
    public async Task A_failed_send_is_retried_and_an_unsent_problem_has_no_recovery()
    {
        var admin = await Browser();
        var provider = new FakeProvider { Outcome = PushSendOutcome.TransientFailure };
        var alerts = new HostAlerts(Factory, provider, login => login == admin.Login);
        var kept = "test-" + Guid.NewGuid().ToString("N");
        var gone = "test-" + Guid.NewGuid().ToString("N");

        await Set(alerts, kept, true, Noon);
        await Set(alerts, gone, true, Noon);
        var (sent, failed) = await alerts.DeliverAsync(Noon);
        Assert.Equal(0, sent);
        Assert.True(failed >= 2);

        await Set(alerts, gone, false, Noon.AddMinutes(1));
        provider.Outcome = PushSendOutcome.Accepted;
        await alerts.DeliverAsync(Noon.AddMinutes(1));

        Assert.Equal([kept + " problem"], Bodies(provider, admin.Token, kept));
        Assert.Empty(Bodies(provider, admin.Token, gone));
    }

    /// <summary>Quiet hours hold an alert until they end.</summary>
    [DbFact]
    public async Task Quiet_hours_hold_the_alert()
    {
        var admin = await Browser();
        await using (var db = fx.Core())
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO notifications.activity_preference (account_id,person_id,care_reminders,quiet_start,quiet_end,time_zone)
                SELECT id,person_id,false,660,780,'UTC' FROM core.person_account WHERE login={admin.Login}
                """
            );
        var provider = new FakeProvider();
        var alerts = new HostAlerts(Factory, provider, login => login == admin.Login);
        var key = "test-" + Guid.NewGuid().ToString("N");

        await Set(alerts, key, true, Noon);
        await alerts.DeliverAsync(Noon);
        Assert.Empty(Bodies(provider, admin.Token, key));

        await alerts.DeliverAsync(Noon.AddHours(2));
        Assert.Equal([key + " problem"], Bodies(provider, admin.Token, key));
    }
}
