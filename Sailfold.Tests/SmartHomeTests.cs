using System.Net;
using Sailfold.Core.Configuration;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.SmartHome.Models;
using Sailfold.Lens.SmartHome.Services;
using Sailfold.Lens.SmartHome.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>The Smart Home Lens end to end against a fake hub and the scratch database, with synthetic people and devices.</summary>
public sealed partial class SmartHomeTests(DbFixture fx) : IClassFixture<DbFixture>, IAsyncLifetime
{
    private sealed class MemorySecrets : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public bool FailDelete { get; set; }

        public Task<string> CreateAsync(string name, string value, CancellationToken ct)
        {
            var id = "synthetic-secret-" + Guid.NewGuid().ToString("N");
            Values[id] = value;
            return Task.FromResult(id);
        }

        public Exception? FailRead { get; set; }

        public Action? BeforeRead { get; set; }

        public Task<string> ReadAsync(string secretId, CancellationToken ct)
        {
            BeforeRead?.Invoke();
            return FailRead is null
                ? Task.FromResult(Values[secretId])
                : Task.FromException<string>(FailRead);
        }

        public Task WriteAsync(string secretId, string value, CancellationToken ct)
        {
            Values[secretId] = value;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string secretId, CancellationToken ct)
        {
            if (FailDelete)
                throw new InvalidOperationException("synthetic delete failure");
            Values.Remove(secretId);
            return Task.CompletedTask;
        }
    }

    private FakeHomeAssistant _hub = null!;
    private ServiceProvider _services = null!;
    private readonly MemorySecrets _secrets = new();
    private (Guid Id, string Login, string Name) _owner;

    /// <summary>Unique per test, because the scratch household keeps history between tests.</summary>
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    public async ValueTask InitializeAsync()
    {
        if (fx.ConnectionString is null)
            return;
        _hub = await FakeHomeAssistant.StartAsync();
        _owner = fx.NewPerson("Owner");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sailfold:SmartHome:AllowedOrigins:0"] = _hub.Origin,
                    ["Sailfold:SmartHome:Owner"] = _owner.Login,
                    ["Sailfold:SmartHome:TokenProjectId"] = "synthetic-project",
                    ["Gateway:PublicUrl"] = "https://gateway.test.example",
                }
            )
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSmartHomeLens(fx.ConnectionString, config);
        services.AddSingleton<ISecretStore>(_secrets);
        services.AddSingleton(_ => FakeHomeAssistant.Client());
        services.AddSingleton(_ => FakeHomeAssistant.ControlClient());
        services.AddSingleton(_ => FakeHomeAssistant.LiveClient());
        services.AddSingleton<SmartHomeTools>();
        services.AddSingleton<SmartHomeControlTools>();
        _services = services.BuildServiceProvider();
        // One hub per household: end whatever an earlier test left connected.
        await using var db = Db();
        await db.Connections.ExecuteUpdateAsync(s =>
            s.SetProperty(c => c.Status, SmartHomeConnection.Disconnected)
                .SetProperty(c => c.TokenSecretId, (string?)null)
        );
        await db.Entities.ExecuteUpdateAsync(s => s.SetProperty(e => e.Active, false));
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();
        if (_hub is not null)
            await _hub.DisposeAsync();
    }

    private T Get<T>()
        where T : notnull => _services.GetRequiredService<T>();

    private SmartHomeDbContext Db() =>
        Get<IDbContextFactory<SmartHomeDbContext>>().CreateDbContext();

    private string Id(string name, string domain = "sensor") => $"{domain}.{name}_{_tag}";

    private static DateTimeOffset Ago(int minutes) => DateTimeOffset.UtcNow.AddMinutes(-minutes);

    private async Task<string> ConnectAsync()
    {
        using var _ = DbFixture.As(_owner.Login);
        var (url, _, _) = await Get<SmartHomeConnections>().StartAsync(null);
        var state = url.Split("state=")[1];
        var result = await Get<SmartHomeConnections>()
            .CompleteAsync(state, FakeHomeAssistant.Token);
        Assert.True(result.Connected, result.Message);
        return state;
    }

    private async Task AllowAsync(string entityId, string audience)
    {
        using var _ = DbFixture.As(_owner.Login);
        await Get<SmartHomeConnections>().AllowAsync(entityId, audience);
    }

    private async Task<SmartHomeSyncResult> SyncAsync() => await Get<SmartHomeSync>().RunAsync();

    private async Task<IReadOnlyList<SmartHomeReading>> CurrentAsync(string login)
    {
        using var _ = DbFixture.As(login);
        return await Get<SmartHomeQueries>().CurrentAsync();
    }

    private async Task<SmartHomeHistory> HistoryAsync(string login, string entityId)
    {
        using var _ = DbFixture.As(login);
        return await Get<SmartHomeQueries>().HistoryAsync(entityId, null, null);
    }

    [DbFact]
    public async Task Connecting_stores_the_token_only_in_the_secret_store_and_the_link_works_once()
    {
        var state = await ConnectAsync();

        Assert.Equal(FakeHomeAssistant.Token, Assert.Single(_secrets.Values).Value);
        var reused = await Get<SmartHomeConnections>()
            .CompleteAsync(state, FakeHomeAssistant.Token);
        Assert.False(reused.Connected);
        Assert.Contains("expired or was already used", reused.Message);
        // Every column of every smart home row, and the access log, without the token.
        await using var db = Db();
        var rows = await db
            .Database.SqlQueryRaw<string>(
                """
                SELECT to_jsonb(t)::text AS "Value" FROM smarthome.connection t
                UNION ALL SELECT to_jsonb(t)::text FROM smarthome.sync_run t
                UNION ALL SELECT to_jsonb(t)::text FROM core.access_log t WHERE domain = 'smarthome'
                """
            )
            .ToListAsync();
        Assert.NotEmpty(rows);
        Assert.DoesNotContain(rows, r => r.Contains(FakeHomeAssistant.Token));
    }

    /// <summary>Sync and browsing send the hub nothing for a saved http connection, and say to connect again.</summary>
    [DbFact]
    public async Task A_connection_saved_over_http_sends_nothing_and_says_to_connect_again()
    {
        await ConnectAsync();
        await using (var db = Db())
            await db
                .Connections.Where(c => c.Status != SmartHomeConnection.Disconnected)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Origin, "http://homeassistant.local:8123"));
        _hub.Requests.Clear();

        var sync = await SyncAsync();
        using var _ = DbFixture.As(_owner.Login);
        var browse = await Assert.ThrowsAsync<ArgumentException>(() =>
            Get<SmartHomeConnections>().CandidatesAsync(null)
        );

        Assert.Equal("failed", sync.Outcome);
        foreach (var message in new[] { sync.Message, browse.Message })
            Assert.Contains("connect again with start_home_assistant_connection", message);
        Assert.Empty(_hub.Requests);
    }

    [DbFact]
    public async Task A_rejected_token_is_reported_without_echoing_it_and_nothing_is_saved()
    {
        using var _ = DbFixture.As(_owner.Login);
        var (url, _, _) = await Get<SmartHomeConnections>().StartAsync(null);
        const string wrong = "synthetic-wrong-token-0123456789";

        var result = await Get<SmartHomeConnections>().CompleteAsync(url.Split("state=")[1], wrong);

        Assert.False(result.Connected);
        Assert.Contains("rejected the access token", result.Message);
        Assert.DoesNotContain(wrong, result.Message);
        Assert.Empty(_secrets.Values);
    }

    [DbFact]
    public async Task Only_the_owner_can_connect_or_choose_entities()
    {
        await ConnectAsync();
        var other = fx.NewPerson("Other");
        var connections = Get<SmartHomeConnections>();
        using var _ = DbFixture.As(other.Login);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => connections.StartAsync(null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            connections.CandidatesAsync(null)
        );
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            connections.AllowAsync(Id("a"), "household")
        );
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            connections.RemoveAsync(Id("a"))
        );
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => connections.DisconnectAsync());
        var tool = await Assert.ThrowsAsync<McpException>(() => Get<SmartHomeTools>().Sync());
        Assert.Contains("Sailfold:SmartHome:Owner", tool.Message);
    }

    [DbFact]
    public async Task Nothing_is_read_or_stored_until_an_entity_is_allowlisted()
    {
        _hub.Set(Id("temperature"), "20", Ago(60));
        _hub.Set($"person.someone_{_tag}", "home", Ago(60));
        _hub.Set(
            Id("geocoded"),
            "synthetic place",
            "2026-01-01T00:00:00+00:00",
            new() { ["latitude"] = 1.0 }
        );
        await ConnectAsync();
        _hub.Requests.Clear();

        var result = await SyncAsync();

        Assert.Equal("ok", result.Outcome);
        Assert.Equal("/api/config", Assert.Single(_hub.Requests).PathAndQuery);
        Assert.Empty(await CurrentAsync(_owner.Login));
        using var _ = DbFixture.As(_owner.Login);
        var candidates = await Get<SmartHomeConnections>().CandidatesAsync(null);
        Assert.Contains(candidates, c => c.EntityId == Id("temperature") && !c.Allowlisted);
        Assert.DoesNotContain(candidates, c =>
            c.Domain == "person" || c.EntityId == Id("geocoded")
        );
        foreach (
            var refused in new[]
            {
                $"person.someone_{_tag}",
                $"camera.porch_{_tag}",
                Id("geocoded"),
            }
        )
            await Assert.ThrowsAsync<ArgumentException>(() =>
                Get<SmartHomeConnections>().AllowAsync(refused, "household")
            );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Get<SmartHomeConnections>().AllowAsync(Id("temperature"), "")
        );
    }

    [DbFact]
    public async Task Changes_are_stored_once_with_the_hubs_times_and_provenance()
    {
        var entity = Id("temperature");
        _hub.Set(entity, "18", Ago(90));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        var first = Ago(30).ToOffset(TimeSpan.FromHours(-5));
        _hub.Set(entity, "19", first);
        _hub.Set(entity, "21", Ago(10).ToOffset(TimeSpan.FromHours(13)));

        var run = await SyncAsync();
        var again = await SyncAsync();

        Assert.Equal(("ok", 2), (run.Outcome, run.Added));
        Assert.Equal(("ok", 0), (again.Outcome, again.Added));
        await AllowAsync(entity, "household");
        var history = await HistoryAsync(_owner.Login, entity);
        // The state from before the entity was chosen is not history.
        Assert.Equal(["19", "21"], history.Points.Select(p => p.State));
        Assert.All(history.Points, p =>
            Assert.Equal(("home_assistant", TimeSpan.Zero), (p.Source, p.UpdatedAt.Offset))
        );
        Assert.Equal(
            first.UtcDateTime,
            history.Points[0].UpdatedAt.UtcDateTime,
            TimeSpan.FromMilliseconds(1)
        );
        Assert.Equal(
            (2, 19, 21, 20),
            (history.Trend!.Count, history.Trend.Min, history.Trend.Max, history.Trend.Mean)
        );
        Assert.False(history.TrendTruncated);
        Get<SmartHomeQueries>().MaxTrendRows = 1;
        var capped = await HistoryAsync(_owner.Login, entity);
        Assert.Equal((true, 1, 2), (capped.TrendTruncated, capped.Trend!.Count, capped.Total));
        var reading = Assert.Single(await CurrentAsync(_owner.Login));
        Assert.Equal(("21", "ok", false), (reading.State, reading.Condition, reading.Stale));
        Assert.Contains(_hub.Requests, r =>
            r.PathAndQuery.Contains("filter_entity_id=" + entity)
            && r.PathAndQuery.Contains("significant_changes_only=0")
            && r.PathAndQuery.Contains("skip_initial_state")
        );
        Assert.All(_hub.Requests, r => Assert.Equal("GET", r.Method));
    }

    [DbFact]
    public async Task Unavailable_and_removed_entities_are_reported_as_such()
    {
        var sensor = Id("leak", "binary_sensor");
        var gone = Id("gone");
        _hub.Set(sensor, "off", Ago(60));
        _hub.Set(gone, "5", Ago(60));
        await ConnectAsync();
        await AllowAsync(sensor, "household");
        await AllowAsync(gone, "household");
        _hub.Set(sensor, "unavailable", Ago(5));
        _hub.Delete(gone);

        var run = await SyncAsync();

        Assert.Equal("ok", run.Outcome);
        var readings = (await CurrentAsync(_owner.Login)).ToDictionary(r => r.EntityId);
        Assert.Equal("unavailable", readings[sensor].Condition);
        Assert.Equal(("missing", "5"), (readings[gone].Condition, readings[gone].State));
        Assert.Equal(
            "unavailable",
            Assert.Single((await HistoryAsync(_owner.Login, sensor)).Points).State
        );
        Assert.Empty((await HistoryAsync(_owner.Login, gone)).Points);
    }

    [DbFact]
    public async Task An_outage_keeps_the_data_and_the_next_sync_fills_the_gap()
    {
        var entity = Id("humidity");
        _hub.Set(entity, "40", Ago(120));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        _hub.Set(entity, "41", Ago(100));
        await SyncAsync();
        _hub.Status = 503;

        var down = await SyncAsync();

        Assert.Equal("failed", down.Outcome);
        Assert.Contains("503", down.Message);
        Assert.Equal("41", Assert.Single(await CurrentAsync(_owner.Login)).State);
        using (DbFixture.As(_owner.Login))
        {
            var status = await Get<SmartHomeQueries>().StatusAsync();
            Assert.Equal("connected", status.Status);
            Assert.Contains("503", status.LastError);
        }

        _hub.Status = null;
        _hub.Set(entity, "42", Ago(40));
        _hub.Set(entity, "43", Ago(20));
        var back = await SyncAsync();

        Assert.Equal(("ok", 2), (back.Outcome, back.Added));
        Assert.Equal(
            ["41", "42", "43"],
            (await HistoryAsync(_owner.Login, entity)).Points.Select(p => p.State)
        );
    }

    [DbFact]
    public async Task A_history_failure_does_not_move_past_the_changes_it_did_not_read()
    {
        var entity = Id("pressure");
        _hub.Set(entity, "40", Ago(120));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        _hub.Set(entity, "41", Ago(100));
        await SyncAsync();
        _hub.Set(entity, "42", Ago(60));
        _hub.Set(entity, "43", Ago(20));
        _hub.HistoryStatus = _ => 500;

        var down = await SyncAsync();

        _hub.HistoryStatus = null;
        var back = await SyncAsync();

        Assert.Equal(("ok", 1), (back.Outcome, back.Added));
        Assert.Equal(
            ["41", "42", "43"],
            (await HistoryAsync(_owner.Login, entity)).Points.Select(p => p.State)
        );
        Assert.Equal("partial", down.Outcome);
        Assert.Contains(entity, down.Message);
        Assert.Contains("500", down.Message);
    }

    [DbFact]
    public async Task An_empty_history_reply_still_moves_the_place_forward()
    {
        var entity = Id("quiet");
        _hub.Set(entity, "1", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, "household");

        Assert.Equal("ok", (await SyncAsync()).Outcome);

        await using var db = Db();
        var row = await db.Entities.SingleAsync(e => e.ExternalId == entity);
        Assert.Equal(row.BaselineUpdatedAt, row.HistorySyncedThrough);
    }

    [DbTheory]
    [InlineData(500)]
    [InlineData(0)]
    public async Task One_entitys_failing_history_does_not_block_the_entities_after_it(int status)
    {
        var bad = Id("a_noisy");
        var good = Id("b_fine");
        _hub.Set(bad, "1", Ago(60));
        _hub.Set(good, "1", Ago(60));
        await ConnectAsync();
        await AllowAsync(bad, "household");
        await AllowAsync(good, "household");
        _hub.Set(good, "2", Ago(30));
        _hub.Set(good, "3", Ago(10));
        // 0 stands for a reply that is over the size limit however short the window is.
        if (status == 0)
            _hub.HistoryOversized = (id, _) => id == bad;
        else
            _hub.HistoryStatus = id => id == bad ? status : null;

        var run = await SyncAsync();

        Assert.Equal("partial", run.Outcome);
        Assert.Contains(bad, run.Message);
        Assert.Contains(status == 0 ? "larger than 10 MB" : "500", run.Message);
        Assert.Equal(
            ["2", "3"],
            (await HistoryAsync(_owner.Login, good)).Points.Select(p => p.State)
        );
    }

    [DbFact]
    public async Task A_history_window_over_the_size_limit_is_read_in_smaller_pieces()
    {
        var entity = Id("chatty");
        _hub.Set(entity, "1", Ago(1400));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        _hub.Set(entity, "2", Ago(1200));
        _hub.Set(entity, "3", Ago(700));
        _hub.Set(entity, "4", Ago(10));
        _hub.HistoryOversized = (_, length) => length > TimeSpan.FromHours(6);

        var run = await SyncAsync();

        Assert.Equal(("ok", 3), (run.Outcome, run.Added));
        Assert.Equal(
            ["2", "3", "4"],
            (await HistoryAsync(_owner.Login, entity)).Points.Select(p => p.State)
        );
    }

    [DbFact]
    public async Task A_hub_clock_that_moves_back_does_not_stop_history()
    {
        var entity = Id("clock");
        _hub.Set(entity, "1", DateTimeOffset.UtcNow.AddHours(3));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        _hub.Set(entity, "2", Ago(5));
        await SyncAsync();
        _hub.Set(entity, "3", Ago(1));

        await SyncAsync();

        Assert.Equal("3", (await HistoryAsync(_owner.Login, entity)).Points[^1].State);
        Assert.Equal("3", Assert.Single(await CurrentAsync(_owner.Login)).State);
    }

    [DbFact]
    public async Task A_revoked_token_stops_reading_until_a_new_one_is_entered()
    {
        var entity = Id("energy");
        _hub.Set(entity, "1", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        const string rotated = "synthetic-rotated-token-0123456789abcdef";
        _hub.AcceptedToken = rotated;

        var rejected = await SyncAsync();
        _hub.Requests.Clear();
        var skipped = await SyncAsync();

        Assert.Equal("failed", rejected.Outcome);
        Assert.Equal("skipped", skipped.Outcome);
        Assert.Empty(_hub.Requests);
        var oldSecret = Assert.Single(_secrets.Values).Key;
        using (DbFixture.As(_owner.Login))
        {
            var (url, _, _) = await Get<SmartHomeConnections>().StartAsync(null);
            Assert.True(
                (
                    await Get<SmartHomeConnections>().CompleteAsync(url.Split("state=")[1], rotated)
                ).Connected
            );
        }
        Assert.Equal(rotated, Assert.Single(_secrets.Values).Value);
        Assert.False(_secrets.Values.ContainsKey(oldSecret));
        // The same hub keeps its allowlist.
        Assert.Equal("ok", (await SyncAsync()).Outcome);
        Assert.Equal(entity, Assert.Single(await CurrentAsync(_owner.Login)).EntityId);
    }

    [DbFact]
    public async Task A_persons_entity_is_seen_only_by_them_and_their_guardian_now_and_in_history()
    {
        var parent = fx.NewPerson("Parent");
        var child = fx.NewPerson("Child");
        var adult = fx.NewPerson("Adult");
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    GuardianId = parent.Id,
                    ChildId = child.Id,
                    StartsOn = new DateOnly(2020, 1, 1),
                }
            );
            await core.SaveChangesAsync();
        }
        var entity = Id("bedroom_presence", "binary_sensor");
        _hub.Set(entity, "off", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, child.Name);
        _hub.Set(entity, "on", Ago(30));
        await SyncAsync();

        Assert.Single((await HistoryAsync(child.Login, entity)).Points);
        Assert.Single((await HistoryAsync(parent.Login, entity)).Points);
        Assert.Equal(child.Name, Assert.Single(await CurrentAsync(parent.Login)).Audience);
        foreach (var outsider in new[] { adult.Login, _owner.Login })
        {
            Assert.Empty(await CurrentAsync(outsider));
            var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                HistoryAsync(outsider, entity)
            );
            Assert.Equal(
                (
                    await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                        HistoryAsync(outsider, Id("never_chosen"))
                    )
                ).Message,
                ex.Message
            );
        }
        await using (var core = fx.Core())
        {
            var log = await core
                .AccessLog.Where(l => l.Domain == "smarthome" && l.SubjectId == child.Id)
                .ToListAsync();
            Assert.Contains(log, l => l.CallerPersonId == parent.Id && l.Outcome == "allowed");
            Assert.Contains(log, l => l.CallerPersonId == adult.Id && l.Outcome == "denied");
        }

        // Sharing with the household later does not share what happened while it was the child's.
        await AllowAsync(entity, "household");
        _hub.Set(entity, "off", Ago(5));
        await SyncAsync();
        Assert.Equal(
            ["off"],
            (await HistoryAsync(adult.Login, entity)).Points.Select(p => p.State)
        );
        Assert.Equal(
            ["on", "off"],
            (await HistoryAsync(child.Login, entity)).Points.Select(p => p.State)
        );
    }

    [DbFact]
    public async Task A_login_that_is_not_a_household_person_sees_nothing()
    {
        await ConnectAsync();

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CurrentAsync("https://test.example/|unlinked|" + _tag)
        );

        Assert.Contains("add-household-member.ps1", ex.Message);
    }

    [DbFact]
    public async Task Disconnecting_deletes_the_token_stops_reading_and_keeps_authorized_history()
    {
        var entity = Id("door", "binary_sensor");
        _hub.Set(entity, "off", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        _hub.Set(entity, "on", Ago(30));
        await SyncAsync();
        _secrets.FailDelete = true;
        string first;
        using (DbFixture.As(_owner.Login))
            first = await Get<SmartHomeConnections>().DisconnectAsync();
        _hub.Requests.Clear();

        var after = await SyncAsync();

        Assert.Contains("could not be deleted", first);
        Assert.Equal("skipped", after.Outcome);
        Assert.Empty(_hub.Requests);
        Assert.Empty(await CurrentAsync(_owner.Login));
        Assert.Single((await HistoryAsync(_owner.Login, entity)).Points);
        _secrets.FailDelete = false;
        using (DbFixture.As(_owner.Login))
        {
            var retry = await Get<SmartHomeConnections>().DisconnectAsync();
            Assert.Contains("deleted its copy of the token", retry);
            Assert.Contains("in Home Assistant", retry);
        }
        Assert.Empty(_secrets.Values);
    }

    [DbFact]
    public async Task Removing_an_entity_stops_reading_it_and_tool_results_never_hold_the_token()
    {
        var entity = Id("light", "light");
        _hub.Set(entity, "on", Ago(60));
        await ConnectAsync();
        using var _ = DbFixture.As(_owner.Login);
        var tools = Get<SmartHomeTools>();
        var output = new List<string>
        {
            await tools.StartConnection(),
            await tools.ListEntities(),
            await tools.Allow(entity, "household"),
            await tools.Sync(),
            await tools.Status(),
            await tools.States(),
            await tools.History(entity),
            await tools.Remove(entity),
        };
        _hub.Requests.Clear();
        await tools.Sync();
        output.Add(await tools.Disconnect());

        Assert.DoesNotContain(_hub.Requests, r => r.PathAndQuery.Contains(entity));
        Assert.DoesNotContain(output, o => o.Contains(FakeHomeAssistant.Token));
        Assert.Contains("\"readings\"", output[5]);
        var bad = await Assert.ThrowsAsync<McpException>(() =>
            tools.History(entity, "2026-01-01 10:00")
        );
        Assert.Contains("UTC offset", bad.Message);
    }

    [DbFact]
    public async Task The_gateway_page_takes_the_token_by_form_post_and_never_sends_it_back()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(Get<SmartHomeConnections>());
        await using var app = builder.Build();
        SmartHomeConnectPage.Map(app);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        string state;
        using (DbFixture.As(_owner.Login))
            state = (await Get<SmartHomeConnections>().StartAsync(null)).Url.Split("state=")[1];

        var form = await http.GetAsync("/smarthome/connect?state=" + state);
        var posted = await http.PostAsync(
            "/smarthome/connect",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["state"] = state,
                    ["token"] = FakeHomeAssistant.Token,
                }
            )
        );
        var reused = await http.GetAsync("/smarthome/connect?state=" + state);

        Assert.Equal(HttpStatusCode.OK, form.StatusCode);
        Assert.True(form.Headers.CacheControl!.NoStore);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var reply = await posted.Content.ReadAsStringAsync();
        Assert.Contains("Home Assistant is connected", reply);
        Assert.DoesNotContain(FakeHomeAssistant.Token, reply);
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        Assert.Equal(FakeHomeAssistant.Token, Assert.Single(_secrets.Values).Value);
    }

    [DbFact]
    public async Task A_sync_that_cannot_read_the_token_reports_the_next_step()
    {
        await ConnectAsync();
        var store = new BwsSecretStore(
            "synthetic-project",
            "Home Assistant access token",
            (_, _) => Task.FromResult((1, "", @"could not open C:\synthetic\host\path\bws.state"))
        );
        _secrets.FailRead = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            store.ReadAsync("synthetic-id", CancellationToken.None)
        );

        var run = await SyncAsync();

        Assert.Equal("failed", run.Outcome);
        Assert.Contains("Next step", run.Message);
        Assert.DoesNotContain(@"synthetic\host", run.Message);
        await using var db = Db();
        var saved = await db.Connections.SingleAsync(c => c.Status != SmartHomeConnection.Disconnected);
        Assert.DoesNotContain(@"synthetic\host", saved.LastError);
    }

    [DbFact]
    public async Task A_secrets_timeout_fails_the_sync_and_the_next_one_recovers()
    {
        await ConnectAsync();
        _secrets.FailRead = new TaskCanceledException("synthetic bws timeout");

        var failed = await SyncAsync();
        _secrets.FailRead = null;
        var recovered = await SyncAsync();

        Assert.Equal("failed", failed.Outcome);
        Assert.Contains("TaskCanceledException", failed.Message);
        Assert.Equal("ok", recovered.Outcome);
    }

    [DbFact]
    public async Task A_sync_cancelled_by_shutdown_still_cancels()
    {
        await ConnectAsync();
        using var stopping = new CancellationTokenSource();
        _secrets.BeforeRead = stopping.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Get<SmartHomeSync>().RunAsync(stopping.Token)
        );
    }
}
