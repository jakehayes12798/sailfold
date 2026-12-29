using System.Diagnostics;
using Sailfold.Data;
using Sailfold.Lens.SmartHome.Models;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>The live subscription end to end against the fake hub and the scratch database.</summary>
public sealed partial class SmartHomeTests
{
    private async Task<SmartHomeLiveWorker> StartLiveAsync()
    {
        var worker = new SmartHomeLiveWorker(Get<SmartHomeLive>(), Get<SmartHomeGate>())
        {
            FirstPause = TimeSpan.FromMilliseconds(50),
        };
        await worker.StartAsync(CancellationToken.None);
        return worker;
    }

    private static async Task StopAsync(SmartHomeLiveWorker worker)
    {
        await worker.StopAsync(CancellationToken.None);
        worker.Dispose();
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "Timed out waiting for " + what);
            await Task.Delay(25);
        }
    }

    // The worker has reloaded since the count was taken and found nothing to subscribe to.
    private Task IdleAfterAsync(int count) =>
        EventuallyAsync(
            () => Task.FromResult(Get<SmartHomeLive>().IdleSessions > count),
            "the live worker to find nothing to read"
        );

    private Task SubscribedAsync() =>
        EventuallyAsync(() => Task.FromResult(_hub.Subscribers == 1), "one subscription");

    private async Task<List<string>> StoredAsync(string entityId)
    {
        await using var db = Db();
        return await db
            .States.Where(s => db.Entities.Any(e => e.Id == s.EntityId && e.ExternalId == entityId))
            .OrderBy(s => s.SourceUpdatedAt)
            .Select(s => s.State)
            .ToListAsync();
    }

    private Task StoredAsync(string entityId, params string[] expected) =>
        EventuallyAsync(
            async () => (await StoredAsync(entityId)).SequenceEqual(expected),
            $"{entityId} to hold {string.Join(", ", expected)}"
        );

    [DbFact]
    public async Task A_pushed_change_is_stored_at_once_and_only_once()
    {
        var entity = Id("leak", "binary_sensor");
        var other = Id("secret_room");
        _hub.Set(entity, "off", Ago(60));
        _hub.Set(other, "1", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        var worker = await StartLiveAsync();
        try
        {
            await SubscribedAsync();
            _hub.Set(other, "2", Ago(2));
            _hub.Set(entity, "on", Ago(1));
            await StoredAsync(entity, "on");
            _hub.Repeat(entity);
            _hub.Set(entity, "off", DateTimeOffset.UtcNow);
            await StoredAsync(entity, "on", "off");

            var reading = Assert.Single(await CurrentAsync(_owner.Login));
            Assert.Equal(("off", "ok", false), (reading.State, reading.Condition, reading.Stale));
            var again = await SyncAsync();
            Assert.Equal(("ok", 0), (again.Outcome, again.Added));
            // The other entity was pushed to Sailfold too, and left no trace.
            await using var db = Db();
            var rows = await db
                .Database.SqlQueryRaw<string>(
                    """
                    SELECT to_jsonb(t)::text AS "Value" FROM smarthome.entity t
                    UNION ALL SELECT to_jsonb(t)::text FROM smarthome.state_change t
                    UNION ALL SELECT to_jsonb(t)::text FROM smarthome.sync_run t
                    UNION ALL SELECT to_jsonb(t)::text FROM core.access_log t WHERE domain = 'smarthome'
                    """
                )
                .ToListAsync();
            Assert.DoesNotContain(rows, r => r.Contains(other));
            Assert.Equal(["auth", "subscribe_events"], _hub.Messages.Distinct());
            Assert.All(_hub.Requests, r => Assert.Equal("GET", r.Method));
        }
        finally
        {
            await StopAsync(worker);
        }
    }

    [DbFact]
    public async Task After_a_dropped_connection_or_restart_the_gap_is_filled_without_duplicates()
    {
        var entity = Id("humidity");
        _hub.Set(entity, "40", Ago(120));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        var worker = await StartLiveAsync();
        try
        {
            await SubscribedAsync();
            _hub.Set(entity, "41", Ago(50));
            await StoredAsync(entity, "41");

            _hub.Status = 503;
            _hub.DropSubscriptions();
            _hub.Set(entity, "42", Ago(40));
            _hub.Set(entity, "43", Ago(30));
            _hub.Status = null;
            await StoredAsync(entity, "41", "42", "43");
            await SubscribedAsync();
        }
        finally
        {
            await StopAsync(worker);
        }

        await EventuallyAsync(
            () => Task.FromResult(_hub.Subscribers == 0),
            "shutdown to close the subscription"
        );
        _hub.Set(entity, "44", Ago(20));
        var restarted = await StartLiveAsync();
        try
        {
            await StoredAsync(entity, "41", "42", "43", "44");
            await SubscribedAsync();
            _hub.Set(entity, "45", Ago(10));
            await StoredAsync(entity, "41", "42", "43", "44", "45");
        }
        finally
        {
            await StopAsync(restarted);
        }
    }

    [DbFact]
    public async Task The_subscription_follows_the_allowlist_and_disconnecting_closes_it()
    {
        var first = Id("first");
        var second = Id("second");
        _hub.Set(first, "1", Ago(60));
        _hub.Set(second, "1", Ago(60));
        await ConnectAsync();
        _hub.Requests.Clear();
        var idle = Get<SmartHomeLive>().IdleSessions;
        var worker = await StartLiveAsync();
        try
        {
            // Nothing is allowlisted, so the hub is not asked for anything.
            await IdleAfterAsync(idle);
            Assert.DoesNotContain(_hub.Requests, r => r.PathAndQuery == "/api/websocket");

            await AllowAsync(first, "household");
            await SubscribedAsync();
            await AllowAsync(second, "household");
            // The old subscription closes and a new one opens; push until the new allowlist is in effect.
            await EventuallyAsync(
                async () =>
                {
                    _hub.Set(second, "2", DateTimeOffset.UtcNow);
                    return (await StoredAsync(second)).Count > 0;
                },
                "the newly allowed entity to be stored"
            );
            _hub.Delete(second);
            await EventuallyAsync(
                async () =>
                    (await CurrentAsync(_owner.Login)).Any(r =>
                        r.EntityId == second && r.Condition == "missing"
                    ),
                "the removed entity to be reported missing"
            );

            idle = Get<SmartHomeLive>().IdleSessions;
            using (DbFixture.As(_owner.Login))
                await Get<SmartHomeConnections>().DisconnectAsync();
            await EventuallyAsync(
                () => Task.FromResult(_hub.Subscribers == 0),
                "disconnecting to close the subscription"
            );
            await IdleAfterAsync(idle);
            _hub.Requests.Clear();
            _hub.Set(first, "9", DateTimeOffset.UtcNow);
            Assert.Equal(0, _hub.Subscribers);
            Assert.Empty(_hub.Requests);
            Assert.DoesNotContain("9", await StoredAsync(first));
        }
        finally
        {
            await StopAsync(worker);
        }
    }

    [DbFact]
    public async Task After_unusable_input_the_subscription_is_closed_and_reopened()
    {
        var entity = Id("garbled");
        _hub.Set(entity, "1", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        var worker = await StartLiveAsync();
        try
        {
            await SubscribedAsync();
            await _hub.SendRawAsync("{synthetic-garbage");
            _hub.Set(entity, "2", DateTimeOffset.UtcNow);

            await StoredAsync(entity, "2");
            await EventuallyAsync(
                () => Task.FromResult(_hub.Subscribers == 1 && _hub.Sockets == 1),
                "the refused connection to close and one new subscription to open"
            );
        }
        finally
        {
            await StopAsync(worker);
        }
    }

    [DbFact]
    public async Task A_token_the_hub_rejects_marks_the_connection_for_a_new_one()
    {
        var entity = Id("rejected");
        _hub.Set(entity, "1", Ago(60));
        await ConnectAsync();
        await AllowAsync(entity, "household");
        _hub.AcceptedToken = "synthetic-replacement-token-0123456789";
        var worker = await StartLiveAsync();
        try
        {
            await EventuallyAsync(
                async () =>
                {
                    await using var db = Db();
                    return await db.Connections.AnyAsync(c =>
                        c.Status == SmartHomeConnection.NeedsReconnect
                    );
                },
                "the connection to need a new token"
            );
            Assert.Equal(0, _hub.Subscribers);
        }
        finally
        {
            await StopAsync(worker);
        }
    }
}
