using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Sailfold.Tests;

/// <summary>A synthetic Home Assistant REST and WebSocket API over https on loopback. No test ever contacts a real hub.</summary>
internal sealed class FakeHomeAssistant : IAsyncDisposable
{
    /// <summary>The only token the fake accepts.</summary>
    public const string Token = "synthetic-long-lived-token-0123456789abcdef";

    private static readonly X509Certificate2 Certificate = CreateCertificate();

    /// <summary>Accepts the fake's self-signed certificate and no other.</summary>
    public static readonly RemoteCertificateValidationCallback Trust = (_, certificate, _, _) =>
        certificate?.GetCertHashString() == Certificate.GetCertHashString();

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Windows cannot serve TLS from the in-memory key, so the certificate is loaded again from its export.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    /// <summary>A read client that trusts the fake's certificate.</summary>
    /// <returns>The client.</returns>
    public static HomeAssistantClient Client() => new(null, Trust);

    /// <summary>A control client that trusts the fake's certificate.</summary>
    /// <returns>The client.</returns>
    public static HomeAssistantControlClient ControlClient() => new(null, Trust);

    /// <summary>A live subscription client that trusts the fake's certificate.</summary>
    /// <returns>The client.</returns>
    public static HomeAssistantLiveClient LiveClient() => new(null, Trust);

    private WebApplication _app = null!;

    public string Origin { get; private set; } = "";
    public string AcceptedToken { get; set; } = Token;

    /// <summary>When set, every request gets this status.</summary>
    public int? Status { get; set; }
    public string? RedirectTo { get; set; }

    /// <summary>When it answers a status for an entity, its history requests get that status; state reads still work.</summary>
    public Func<string, int?>? HistoryStatus { get; set; }

    /// <summary>When true for an entity and window length, the history reply is larger than the client accepts.</summary>
    public Func<string, TimeSpan, bool>? HistoryOversized { get; set; }
    public ConcurrentQueue<(string Method, string PathAndQuery)> Requests { get; } = new();

    /// <summary>Every service call received: the path and the body as sent.</summary>
    public ConcurrentQueue<(string Path, string Body)> ServiceCalls { get; } = new();

    /// <summary>When set, service calls get this status; reads still work.</summary>
    public int? ServiceStatus { get; set; }
    private readonly ConcurrentDictionary<string, List<Record>> _records = new();

    /// <summary>The type of every message a client sent over a WebSocket.</summary>
    public ConcurrentQueue<string> Messages { get; } = new();

    // Each subscribed socket with the lock that keeps its sends one at a time.
    private readonly ConcurrentDictionary<WebSocket, SemaphoreSlim> _subscribers = new();

    /// <summary>
    /// Sent as written in place of the reply at a handshake step (<c>hello</c>, <c>auth</c> or <c>subscribe</c>), so a test can
    /// answer with something the client must refuse.
    /// </summary>
    public Func<string, string?>? Handshake { get; set; }

    private int _sockets;

    /// <summary>How many WebSocket connections are open now, subscribed or not.</summary>
    public int Sockets => Volatile.Read(ref _sockets);

    /// <summary>Sends a text as written to every subscriber.</summary>
    public async Task SendRawAsync(string text)
    {
        foreach (var (socket, sending) in _subscribers)
        {
            await sending.WaitAsync();
            try
            {
                await SendTextAsync(socket, text);
            }
            // The client is expected to hang up on what it refuses, possibly before all of it is sent.
            catch (Exception ex) when (HungUp(ex)) { }
            finally
            {
                sending.Release();
            }
        }
    }

    /// <summary>How many live subscriptions are open now.</summary>
    public int Subscribers => _subscribers.Count;

    /// <summary>Adds a socket to those that messages are sent to.</summary>
    public void Subscribe(WebSocket socket) => _subscribers[socket] = new SemaphoreSlim(1, 1);

    // What a send throws once the client has gone. It is OperationCanceledException when the connection is aborted
    // while the send is still writing.
    private static bool HungUp(Exception ex) =>
        ex
            is WebSocketException
                or ObjectDisposedException
                or IOException
                or OperationCanceledException;

    private sealed record Record(
        string State,
        string Updated,
        Dictionary<string, object> Attributes
    );

    public static async Task<FakeHomeAssistant> StartAsync()
    {
        var hub = new FakeHomeAssistant();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(Certificate)));
        hub._app = builder.Build();
        hub._app.UseWebSockets();
        hub._app.Run(hub.HandleAsync);
        await hub._app.StartAsync();
        hub.Origin = hub._app.Urls.First().TrimEnd('/');
        return hub;
    }

    /// <summary>Records a state. <paramref name="updated">updated</paramref> is sent as written, so tests can use any UTC offset.</summary>
    public void Set(
        string entityId,
        string state,
        string updated,
        Dictionary<string, object>? attributes = null
    )
    {
        var list = _records.GetOrAdd(entityId, _ => []);
        var record = new Record(
            state,
            updated,
            attributes ?? new() { ["friendly_name"] = "Synthetic " + entityId }
        );
        lock (list)
            list.Add(record);
        Push(entityId, Json(entityId, record));
    }

    public void Set(string entityId, string state, DateTimeOffset updated) =>
        Set(
            entityId,
            state,
            updated.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture)
        );

    public void Delete(string entityId)
    {
        _records.TryRemove(entityId, out _);
        Push(entityId, null);
    }

    /// <summary>Pushes the newest recorded state again, as a hub that repeats itself would.</summary>
    public void Repeat(string entityId) => Push(entityId, Json(entityId, _records[entityId][^1]));

    /// <summary>Cuts every live subscription without a closing handshake, as a lost network does.</summary>
    public void DropSubscriptions()
    {
        foreach (var socket in _subscribers.Keys)
        {
            _subscribers.TryRemove(socket, out _);
            socket.Abort();
        }
    }

    // Like the real hub, a state change goes to every subscriber, whichever entity it is about.
    private void Push(string entityId, object? state)
    {
        var message = new
        {
            id = 1,
            type = "event",
            @event = new
            {
                event_type = "state_changed",
                data = new { entity_id = entityId, new_state = state },
            },
        };
        foreach (var (socket, sending) in _subscribers)
        {
            sending.Wait();
            try
            {
                SendAsync(socket, message).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (HungUp(ex))
            {
                _subscribers.TryRemove(socket, out _);
            }
            finally
            {
                sending.Release();
            }
        }
    }

    private static Task SendAsync(WebSocket socket, object message) =>
        socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message),
            WebSocketMessageType.Text,
            true,
            CancellationToken.None
        );

    private static Task SendTextAsync(WebSocket socket, string text) =>
        socket.SendAsync(
            System.Text.Encoding.UTF8.GetBytes(text),
            WebSocketMessageType.Text,
            true,
            CancellationToken.None
        );

    // Sends the step's usual reply, or what the test put in its place.
    private async Task<bool> ReplyAsync(WebSocket socket, string step, object usual)
    {
        if (Handshake?.Invoke(step) is not { } text)
        {
            await SendAsync(socket, usual);
            return true;
        }
        await SendTextAsync(socket, text);
        return false;
    }

    // Reads until the client goes away.
    private async Task DrainAsync(WebSocket socket, CancellationToken ct)
    {
        while (await ReceiveAsync(socket, ct) is not null) { }
    }

    private async Task<JsonElement?> ReceiveAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        var received = await socket.ReceiveAsync(buffer, ct);
        if (received.MessageType == WebSocketMessageType.Close)
            return null;
        var message = JsonDocument.Parse(buffer.AsMemory(0, received.Count)).RootElement.Clone();
        Messages.Enqueue(message.GetProperty("type").GetString()!);
        return message;
    }

    private async Task WebSocketAsync(HttpContext c)
    {
        using var socket = await c.WebSockets.AcceptWebSocketAsync();
        Interlocked.Increment(ref _sockets);
        try
        {
            if (!await ReplyAsync(socket, "hello", new { type = "auth_required" }))
            {
                await DrainAsync(socket, c.RequestAborted);
                return;
            }
            if (await ReceiveAsync(socket, c.RequestAborted) is not { } auth)
                return;
            var accepted = auth.GetProperty("access_token").GetString() == AcceptedToken;
            object verdict = accepted
                ? new { type = "auth_ok" }
                : new { type = "auth_invalid", message = "synthetic" };
            if (!await ReplyAsync(socket, "auth", verdict) || !accepted)
            {
                await DrainAsync(socket, c.RequestAborted);
                return;
            }
            if (await ReceiveAsync(socket, c.RequestAborted) is not { } subscribe)
                return;
            var result = new
            {
                id = subscribe.GetProperty("id").GetInt32(),
                type = "result",
                success = true,
            };
            if (await ReplyAsync(socket, "subscribe", result))
                Subscribe(socket);
            await DrainAsync(socket, c.RequestAborted);
        }
        catch (Exception ex)
            when (ex is WebSocketException or OperationCanceledException or IOException) { }
        finally
        {
            _subscribers.TryRemove(socket, out _);
            Interlocked.Decrement(ref _sockets);
        }
    }

    private static object Json(string entityId, Record r) =>
        new
        {
            entity_id = entityId,
            state = r.State,
            attributes = r.Attributes,
            last_changed = r.Updated,
            last_updated = r.Updated,
            last_reported = r.Updated,
        };

    private async Task HandleAsync(HttpContext c)
    {
        var path = c.Request.Path.Value ?? "";
        Requests.Enqueue((c.Request.Method, path + c.Request.QueryString));
        if (RedirectTo is not null)
        {
            c.Response.Redirect(RedirectTo + path);
            return;
        }
        if (Status is { } status)
        {
            c.Response.StatusCode = status;
            await c.Response.WriteAsync("synthetic private hub error body");
            return;
        }
        // A WebSocket signs in with its first message, not a header.
        if (path == "/api/websocket" && c.WebSockets.IsWebSocketRequest)
        {
            await WebSocketAsync(c);
            return;
        }
        if (c.Request.Headers.Authorization != "Bearer " + AcceptedToken)
        {
            c.Response.StatusCode = 401;
            return;
        }
        if (c.Request.Method == "POST" && path.StartsWith("/api/services/", StringComparison.Ordinal))
        {
            using var reader = new StreamReader(c.Request.Body);
            ServiceCalls.Enqueue((path, await reader.ReadToEndAsync()));
            if (ServiceStatus is { } refused)
                c.Response.StatusCode = refused;
            else
                await c.Response.WriteAsJsonAsync(Array.Empty<object>());
            return;
        }
        if (path == "/api/config")
            await c.Response.WriteAsJsonAsync(
                new { version = "2026.12.0", time_zone = "America/New_York" }
            );
        else if (path == "/api/states")
            await c.Response.WriteAsJsonAsync(
                _records.Select(p => Json(p.Key, p.Value[^1])).ToList()
            );
        else if (path.StartsWith("/api/states/", StringComparison.Ordinal))
        {
            var id = path["/api/states/".Length..];
            if (_records.TryGetValue(id, out var list))
                await c.Response.WriteAsJsonAsync(Json(id, list[^1]));
            else
                c.Response.StatusCode = 404;
        }
        else if (path.StartsWith("/api/history/period/", StringComparison.Ordinal))
        {
            var start = DateTimeOffset.Parse(
                path["/api/history/period/".Length..],
                CultureInfo.InvariantCulture
            );
            var end = DateTimeOffset.Parse(
                c.Request.Query["end_time"]!,
                CultureInfo.InvariantCulture
            );
            var id = c.Request.Query["filter_entity_id"].ToString();
            if (HistoryStatus?.Invoke(id) is { } failure)
            {
                c.Response.StatusCode = failure;
                return;
            }
            if (HistoryOversized?.Invoke(id, end - start) == true)
            {
                await c.Response.WriteAsync(
                    new string(
                        ' ',
                        Sailfold.Lens.SmartHome.Services.HomeAssistantClient.MaxResponseBytes + 1
                    )
                );
                return;
            }
            var items = _records.TryGetValue(id, out var list)
                ? list.Where(r =>
                    {
                        var at = DateTimeOffset.Parse(r.Updated, CultureInfo.InvariantCulture);
                        return at > start && at <= end;
                    })
                    .Select(r => Json(id, r))
                    .ToList()
                : [];
            await c.Response.WriteAsJsonAsync(
                items.Count == 0 ? Array.Empty<object>() : new object[] { items }
            );
        }
        else
            c.Response.StatusCode = 404;
    }

    public async ValueTask DisposeAsync()
    {
        DropSubscriptions();
        await _app.DisposeAsync();
    }
}
