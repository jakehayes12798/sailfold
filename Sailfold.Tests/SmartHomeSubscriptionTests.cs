using System.Net;
using Sailfold.Lens.SmartHome.Services;

namespace Sailfold.Tests;

/// <summary>The WebSocket client against the fake hub; no database.</summary>
public sealed class SmartHomeSubscriptionTests
{
    private const string Wanted = "sensor.synthetic_wanted";
    private static readonly IReadOnlySet<string> Set = new HashSet<string> { Wanted };

    private static CancellationToken Soon() =>
        new CancellationTokenSource(TimeSpan.FromSeconds(15)).Token;

    private static async Task<HomeAssistantSubscription> OpenAsync(FakeHomeAssistant hub)
    {
        var subscription = await new HomeAssistantLiveClient().OpenAsync(
            hub.Origin,
            FakeHomeAssistant.Token,
            Set,
            Soon()
        );
        while (hub.Subscribers == 0)
            await Task.Delay(10, Soon());
        return subscription;
    }

    [Fact]
    public async Task Only_wanted_entities_are_reported_and_only_reading_messages_are_sent()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var subscription = await OpenAsync(hub);

        hub.Set("sensor.synthetic_other", "1", DateTimeOffset.UtcNow);
        hub.Set(Wanted, "2", DateTimeOffset.UtcNow);
        var change = await subscription.ReadAsync(Soon());

        Assert.Equal((Wanted, "2"), (change.EntityId, change.State!.State));
        hub.Delete(Wanted);
        Assert.Null((await subscription.ReadAsync(Soon())).State);
        Assert.Equal(["auth", "subscribe_events"], hub.Messages);
    }

    [Theory]
    [InlineData("call_service")]
    [InlineData("fire_event")]
    [InlineData("execute_script")]
    public async Task A_message_that_could_change_something_is_refused_before_it_is_sent(string type)
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var subscription = await OpenAsync(hub);

        var refused = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            subscription.SendAsync(new() { ["id"] = 2, ["type"] = type }, Soon())
        );

        Assert.Equal(HomeAssistantFailure.Refused, refused.Failure);
        Assert.Equal(["auth", "subscribe_events"], hub.Messages);
    }

    [Fact]
    public async Task A_lost_connection_is_reported_with_the_next_step()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var subscription = await OpenAsync(hub);

        hub.DropSubscriptions();
        var lost = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            subscription.ReadAsync(Soon())
        );

        Assert.Equal(HomeAssistantFailure.Unreachable, lost.Failure);
        Assert.Contains("reopened", lost.Message);
    }

    [Fact]
    public async Task A_rejected_token_or_a_failing_hub_is_reported_without_echoing_the_token()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        const string wrong = "synthetic-wrong-token-0123456789";
        var client = new HomeAssistantLiveClient();

        var rejected = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.OpenAsync(hub.Origin, wrong, Set, Soon())
        );
        hub.Status = 503;
        var down = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.OpenAsync(hub.Origin, wrong, Set, Soon())
        );

        Assert.Equal(HomeAssistantFailure.Unauthorized, rejected.Failure);
        Assert.Equal(HomeAssistantFailure.Unreachable, down.Failure);
        Assert.Contains("503", down.Message);
        Assert.DoesNotContain(wrong, rejected.Message + down.Message);
    }

    [Fact]
    public async Task The_address_rules_apply_to_the_subscription_too()
    {
        var client = new HomeAssistantLiveClient(
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("203.0.113.9") })
        );

        var refused = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.OpenAsync("http://hub.test:8123", FakeHomeAssistant.Token, Set, Soon())
        );

        Assert.Equal(HomeAssistantFailure.Refused, refused.Failure);
    }
}
