using System.Net;
using System.Net.WebSockets;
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
        var subscription = await FakeHomeAssistant.LiveClient().OpenAsync(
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
        var client = FakeHomeAssistant.LiveClient();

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

    /// <summary>A text that stands for hub content no message or log may repeat.</summary>
    private const string Private = "synthetic-private-content";

    private static string Oversized() =>
        "{\"type\":\"" + new string('x', HomeAssistantClient.MaxResponseBytes) + "\"}";

    private static async Task ClosedAsync(FakeHomeAssistant hub)
    {
        var limit = Soon();
        while (hub.Sockets > 0)
            await Task.Delay(10, limit);
    }

    [Theory]
    [InlineData("hello", "{\"type\":\"synthetic-private-content\"}", "did not ask for a token")]
    [InlineData("hello", "[\"synthetic-private-content\"]", "did not ask for a token")]
    [InlineData("hello", "<html>synthetic-private-content</html>", "not JSON")]
    [InlineData("auth", "{\"type\":\"synthetic-private-content\"}", "did not confirm the sign-in")]
    [InlineData("auth", "{\"type\":\"synthetic-private-content", "not JSON")]
    [InlineData(
        "subscribe",
        "{\"type\":\"result\",\"success\":false,\"error\":{\"message\":\"synthetic-private-content\"}}",
        "refused the subscription"
    )]
    [InlineData("subscribe", "{\"type\":\"result\"}", "refused the subscription")]
    [InlineData("subscribe", "{\"type\":\"synthetic-private-content\"}", "refused the subscription")]
    public async Task An_unusable_handshake_reply_is_refused_without_quoting_it_and_the_socket_is_closed(
        string step,
        string reply,
        string expected
    )
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        hub.Handshake = at => at == step ? reply : null;

        var refused = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            FakeHomeAssistant.LiveClient().OpenAsync(
                hub.Origin,
                FakeHomeAssistant.Token,
                Set,
                Soon()
            )
        );

        Assert.Equal(HomeAssistantFailure.BadResponse, refused.Failure);
        Assert.Contains(expected, refused.Message);
        Assert.Contains("Check", refused.Message);
        Assert.DoesNotContain(Private, refused.ToString());
        await ClosedAsync(hub);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("auth")]
    [InlineData("subscribe")]
    public async Task An_oversized_handshake_reply_is_refused_and_the_socket_is_closed(string step)
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        var oversized = Oversized();
        hub.Handshake = at => at == step ? oversized : null;

        var refused = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            FakeHomeAssistant.LiveClient().OpenAsync(
                hub.Origin,
                FakeHomeAssistant.Token,
                Set,
                Soon()
            )
        );

        Assert.Equal(HomeAssistantFailure.TooLarge, refused.Failure);
        Assert.Contains("larger than 10 MB", refused.Message);
        await ClosedAsync(hub);
    }

    [Theory]
    [InlineData(false, HomeAssistantFailure.BadResponse, "not JSON")]
    [InlineData(true, HomeAssistantFailure.TooLarge, "larger than 10 MB")]
    public async Task An_unusable_pushed_message_ends_the_subscription_without_quoting_it(
        bool oversized,
        HomeAssistantFailure failure,
        string expected
    )
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using (var subscription = await OpenAsync(hub))
        {
            var reading = subscription.ReadAsync(Soon());
            var sending = hub.SendRawAsync(oversized ? Oversized() : "{" + Private);

            var refused = await Assert.ThrowsAsync<HomeAssistantException>(() => reading);

            Assert.Equal(failure, refused.Failure);
            Assert.Contains(expected, refused.Message);
            Assert.DoesNotContain(Private, refused.ToString());
            subscription.Dispose();
            await sending;
        }
        await ClosedAsync(hub);
    }

    /// <summary>A connection that ends while a message is being written to it, as a server's does when the client hangs up.</summary>
    private sealed class EndingStream : MemoryStream
    {
        public WebSocket? Socket { get; set; }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            Socket!.Abort();
            return ValueTask.CompletedTask;
        }

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            Task.FromException(new ObjectDisposedException("HttpResponseStream"));
    }

    /// <summary>
    /// A send that is aborted because the client has gone leaves the fake hub working, so a test that expects a
    /// refused message does not fail on the fake's side.
    /// </summary>
    [Fact]
    public async Task A_client_that_hangs_up_during_a_send_does_not_fail_the_fake_hub()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        var stream = new EndingStream();
        using var socket = WebSocket.CreateFromStream(
            stream,
            new WebSocketCreationOptions { IsServer = true }
        );
        stream.Socket = socket;
        hub.Subscribe(socket);

        await hub.SendRawAsync("{}");

        Assert.Equal(WebSocketState.Aborted, socket.State);
    }

    [Fact]
    public async Task Events_with_unusable_content_are_skipped_and_the_next_good_one_is_reported()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var subscription = await OpenAsync(hub);
        string[] unusable =
        [
            "[]",
            "{\"type\":\"event\"}",
            "{\"type\":\"event\",\"event\":1}",
            "{\"type\":\"event\",\"event\":{\"data\":1}}",
            "{\"type\":\"event\",\"event\":{\"data\":{\"entity_id\":1}}}",
            $"{{\"type\":\"event\",\"event\":{{\"data\":{{\"entity_id\":\"{Wanted}\"}}}}}}",
            // A wanted entity's event that carries another entity's state, or a state with no usable time.
            $"{{\"type\":\"event\",\"event\":{{\"data\":{{\"entity_id\":\"{Wanted}\",\"new_state\":{{\"entity_id\":\"sensor.synthetic_other\",\"state\":\"7\",\"last_updated\":\"2026-01-01T00:00:00Z\"}}}}}}}}",
            $"{{\"type\":\"event\",\"event\":{{\"data\":{{\"entity_id\":\"{Wanted}\",\"new_state\":{{\"entity_id\":\"{Wanted}\",\"state\":\"8\",\"last_updated\":\"yesterday\"}}}}}}}}",
        ];

        foreach (var message in unusable)
            await hub.SendRawAsync(message);
        hub.Set(Wanted, "9", DateTimeOffset.UtcNow);

        Assert.Equal("9", (await subscription.ReadAsync(Soon())).State!.State);
    }

    [Fact]
    public async Task The_address_rules_apply_to_the_subscription_too()
    {
        var client = new HomeAssistantLiveClient(
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("169.254.169.254") })
        );

        var refused = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.OpenAsync("https://hub.test:8123", FakeHomeAssistant.Token, Set, Soon())
        );

        Assert.Equal(HomeAssistantFailure.Refused, refused.Failure);
    }
}
