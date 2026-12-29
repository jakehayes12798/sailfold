using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Text.Json;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>One change the hub pushed for a wanted entity.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="State">The new state, or null when the hub removed the entity.</param>
public sealed record HomeAssistantChange(string EntityId, HomeAssistantState? State);

/// <summary>
/// Opens the live subscription to Home Assistant's WebSocket API (ADR-0023). Sailfold connects out to the hub, under the same
/// address rules as polling. The only messages it can send are signing in and subscribing to state changes, so the connection
/// cannot change a device.
/// </summary>
/// <param name="resolve">Overrides name resolution, for tests.</param>
public sealed class HomeAssistantLiveClient(
    Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null
)
{
    private readonly RemoteCertificateValidationCallback? _certificateCheck;

    /// <summary>Creates a client that validates certificates its own way, for tests.</summary>
    /// <param name="resolve">Overrides name resolution.</param>
    /// <param name="certificateCheck">Overrides certificate validation; null keeps the system's.</param>
    internal HomeAssistantLiveClient(
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve,
        RemoteCertificateValidationCallback? certificateCheck
    )
        : this(resolve) => _certificateCheck = certificateCheck;

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Connects, signs in and subscribes to state changes.</summary>
    /// <param name="origin">The approved origin.</param>
    /// <param name="token">The access token.</param>
    /// <param name="wanted">The entity ids to report; changes to any other entity are dropped unread.</param>
    /// <param name="ct">Cancels the attempt.</param>
    /// <returns>The open subscription.</returns>
    /// <exception cref="HomeAssistantException">The hub could not be reached, refused the token or did not answer as expected.</exception>
    public async Task<HomeAssistantSubscription> OpenAsync(
        string origin,
        string token,
        IReadOnlySet<string> wanted,
        CancellationToken ct
    )
    {
        // https becomes wss. Anything else is refused by the connect callback.
        var address = new Uri("ws" + origin["http".Length..] + "/api/websocket");
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        // Finds a connection that died without closing, such as after the hub lost power.
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(30);
        var invoker = new HttpMessageInvoker(HomeAssistantAddress.CreateHandler(resolve, _certificateCheck));
        var subscription = new HomeAssistantSubscription(socket, invoker, wanted);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(HandshakeTimeout);
            try
            {
                await socket.ConnectAsync(address, invoker, limit.Token);
                await subscription.HandshakeAsync(token, limit.Token);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new HomeAssistantException(
                    HomeAssistantFailure.Unreachable,
                    "Home Assistant did not reply to the live subscription in time. Check that the hub is running; it is tried again shortly.",
                    ex
                );
            }
            catch (WebSocketException ex)
            {
                // The connect callback's own refusal arrives wrapped; keep its message.
                for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
                    if (inner is HomeAssistantException refusal)
                        throw refusal;
                var status = (int)socket.HttpStatusCode;
                throw new HomeAssistantException(
                    HomeAssistantFailure.Unreachable,
                    $"The live subscription to Home Assistant could not be opened ({(status is 0 ? ex.WebSocketErrorCode.ToString() : "HTTP " + status)}). Check that the hub is running and that its websocket_api integration is enabled; it is tried again shortly, and polling continues.",
                    ex
                );
            }
            return subscription;
        }
        catch
        {
            subscription.Dispose();
            throw;
        }
    }
}

/// <summary>An open subscription. Disposing it closes the connection.</summary>
public sealed class HomeAssistantSubscription : IDisposable
{
    private const int SubscriptionId = 1;

    private readonly ClientWebSocket _socket;
    private readonly HttpMessageInvoker _invoker;
    private readonly IReadOnlySet<string> _wanted;
    private readonly byte[] _buffer = new byte[16 * 1024];

    internal HomeAssistantSubscription(
        ClientWebSocket socket,
        HttpMessageInvoker invoker,
        IReadOnlySet<string> wanted
    )
    {
        _socket = socket;
        _invoker = invoker;
        _wanted = wanted;
    }

    /// <summary>Waits for the next change to a wanted entity.</summary>
    /// <param name="ct">Cancels the wait and closes the connection.</param>
    /// <returns>The change.</returns>
    /// <exception cref="HomeAssistantException">The connection ended, or the hub sent something unusable.</exception>
    public async Task<HomeAssistantChange> ReadAsync(CancellationToken ct)
    {
        while (true)
        {
            using var message = await ReceiveAsync(ct);
            var root = message.RootElement;
            if (
                Type(root) != "event"
                || !root.TryGetProperty("event", out var e)
                || e.ValueKind != JsonValueKind.Object
                || !e.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("entity_id", out var id)
                || id.ValueKind != JsonValueKind.String
                || id.GetString() is not { } entityId
                // Everything about any other entity is dropped here, never kept or logged.
                || !_wanted.Contains(entityId)
                || !data.TryGetProperty("new_state", out var next)
            )
                continue;
            if (next.ValueKind == JsonValueKind.Null)
                return new(entityId, null);
            // An unusable record is left to the next poll, which reports what is wrong with it.
            if (
                HomeAssistantClient.Parse(next, fallbackEntityId: null) is { } state
                && state.EntityId == entityId
            )
                return new(entityId, state);
        }
    }

    internal async Task HandshakeAsync(string token, CancellationToken ct)
    {
        using (var hello = await ReceiveAsync(ct))
            if (Type(hello.RootElement) != "auth_required")
                throw Unexpected("did not ask for a token");
        await SendAsync(new() { ["type"] = "auth", ["access_token"] = token }, ct);
        using (var answer = await ReceiveAsync(ct))
        {
            if (Type(answer.RootElement) == "auth_invalid")
                throw new HomeAssistantException(
                    HomeAssistantFailure.Unauthorized,
                    "Home Assistant rejected the access token on the live subscription. It may have been deleted in Home Assistant. Create a new long-lived token and connect again with start_home_assistant_connection."
                );
            if (Type(answer.RootElement) != "auth_ok")
                throw Unexpected("did not confirm the sign-in");
        }
        await SendAsync(
            new()
            {
                ["id"] = SubscriptionId,
                ["type"] = "subscribe_events",
                ["event_type"] = "state_changed",
            },
            ct
        );
        using var result = await ReceiveAsync(ct);
        if (
            Type(result.RootElement) != "result"
            || !result.RootElement.TryGetProperty("success", out var success)
            || success.ValueKind != JsonValueKind.True
        )
            throw Unexpected("refused the subscription to state changes");
    }

    /// <summary>Sends one message. Any type other than signing in or subscribing is refused, whatever code built it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task that completes when sent.</returns>
    internal async Task SendAsync(Dictionary<string, object> message, CancellationToken ct)
    {
        if (message.GetValueOrDefault("type") is not ("auth" or "subscribe_events"))
            throw new HomeAssistantException(
                HomeAssistantFailure.Refused,
                "The live update connection only signs in and subscribes to state changes, so this message was not sent. To switch a device, use request_smart_home_action."
            );
        await _socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message),
            WebSocketMessageType.Text,
            endOfMessage: true,
            ct
        );
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _socket.Dispose();
        _invoker.Dispose();
    }

    private async Task<JsonDocument> ReceiveAsync(CancellationToken ct)
    {
        using var message = new MemoryStream();
        try
        {
            while (true)
            {
                var part = await _socket.ReceiveAsync(_buffer.AsMemory(), ct);
                if (part.MessageType == WebSocketMessageType.Close)
                    throw new HomeAssistantException(
                        HomeAssistantFailure.Unreachable,
                        "Home Assistant closed the live subscription, as it does when it restarts. It is reopened shortly and missed changes are filled in from the hub's history."
                    );
                if (message.Length + part.Count > HomeAssistantClient.MaxResponseBytes)
                    throw new HomeAssistantException(
                        HomeAssistantFailure.TooLarge,
                        $"Home Assistant pushed a message larger than {HomeAssistantClient.MaxResponseBytes / (1024 * 1024)} MB, so the live subscription was closed. It is reopened shortly, and polling continues."
                    );
                message.Write(_buffer, 0, part.Count);
                if (part.EndOfMessage)
                    break;
            }
            return JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
        }
        catch (WebSocketException ex)
        {
            throw new HomeAssistantException(
                HomeAssistantFailure.Unreachable,
                $"The live subscription to Home Assistant was lost ({ex.WebSocketErrorCode}). Check that the hub is running; it is reopened shortly and missed changes are filled in from the hub's history.",
                ex
            );
        }
        catch (JsonException ex)
        {
            // The parser's message can quote the reply, so it is not passed on.
            throw new HomeAssistantException(
                HomeAssistantFailure.BadResponse,
                $"The live subscription received something that was not JSON (at byte {ex.BytePositionInLine}). Check that the approved address is the Home Assistant API itself."
            );
        }
    }

    private static string? Type(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty("type", out var t)
        && t.ValueKind == JsonValueKind.String
            ? t.GetString()
            : null;

    private static HomeAssistantException Unexpected(string what) =>
        new(
            HomeAssistantFailure.BadResponse,
            $"Home Assistant {what} on the live subscription, so it was closed. Check the hub version; polling continues."
        );
}
