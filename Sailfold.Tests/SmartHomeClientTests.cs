using System.Net;
using Sailfold.Core.Configuration;
using Sailfold.Gateway;
using Sailfold.Lens.SmartHome.Services;
using Sailfold.Lens.SmartHome.Tools;
using Microsoft.Extensions.Configuration;

namespace Sailfold.Tests;

/// <summary>The hub address boundary, the read-only client and the settings. No database.</summary>
public sealed class SmartHomeClientTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData("homeassistant.local:8123")]
    [InlineData("file:///c:/secrets")]
    [InlineData("https://user:pass@homeassistant.local:8123")]
    [InlineData("https://homeassistant.local:8123/api")]
    [InlineData("https://homeassistant.local:8123/?next=x")]
    [InlineData("https://homeassistant.local:8123/#x")]
    public void Addresses_that_are_not_a_plain_origin_are_refused(string value)
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            HomeAssistantAddress.NormalizeOrigin(value)
        );

        Assert.Contains("https://homeassistant.example.ts.net", ex.Message);
    }

    [Fact]
    public void Only_an_operator_approved_origin_can_be_chosen()
    {
        string[] approved = ["https://homeassistant.local:8123"];

        Assert.Equal(approved[0], HomeAssistantAddress.Approve(null, approved));
        Assert.Equal(
            approved[0],
            HomeAssistantAddress.Approve("HTTPS://HomeAssistant.local:8123/", approved)
        );
        foreach (
            var other in new[]
            {
                "https://homeassistant.local",
                "https://homeassistant.local:8124",
                "https://192.168.1.1",
                "https://localhost:5432",
            }
        )
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                HomeAssistantAddress.Approve(other, approved)
            );
            Assert.Contains("not an approved", ex.Message);
            Assert.Contains("Sailfold:SmartHome:AllowedOrigins", ex.Message);
        }
        Assert.Throws<ArgumentException>(() =>
            HomeAssistantAddress.Approve(null, ["https://a.test", "https://b.test"])
        );
    }

    /// <summary>A configured or requested http address is refused, at startup too, with how to serve https.</summary>
    /// <param name="value">The http address.</param>
    [Theory]
    [InlineData("http://homeassistant.local:8123")]
    [InlineData("HTTP://192.168.56.10:8123/")]
    [InlineData("http://127.0.0.1:8123")]
    public void Plain_http_is_refused_and_the_message_says_how_to_serve_https(string value)
    {
        foreach (
            var refused in new Action[]
            {
                () => HomeAssistantAddress.NormalizeOrigin(value),
                () => HomeAssistantAddress.Approve(value, [value.ToLowerInvariant().TrimEnd('/')]),
            }
        )
        {
            var ex = Assert.Throws<ArgumentException>(refused);
            Assert.Contains("only over https", ex.Message);
            Assert.Contains("tailscale serve", ex.Message);
            Assert.Contains("Sailfold:SmartHome:AllowedOrigins", ex.Message);
        }
        var startup = Assert.Throws<InvalidOperationException>(() =>
            SmartHomeOptions.From(
                new ConfigurationBuilder()
                    .AddInMemoryCollection(
                        new Dictionary<string, string?> { ["Sailfold:SmartHome:AllowedOrigins:0"] = value }
                    )
                    .Build()
            )
        );
        Assert.Contains("tailscale serve", startup.Message);
    }

    /// <summary>Only an address a hub can have may be contacted.</summary>
    /// <param name="address">The resolved address.</param>
    /// <param name="allowed">Whether a connection may be opened.</param>
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.56.10", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("100.100.1.1", true)]
    [InlineData("203.0.113.7", true)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd12:3456::1", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("169.254.169.254", false)]
    [InlineData("::ffff:169.254.169.254", false)]
    [InlineData("fd00:ec2::254", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("ff02::1", false)]
    public void Resolved_addresses_are_checked(string address, bool allowed) =>
        Assert.Equal(allowed, HomeAssistantAddress.IsAllowed(IPAddress.Parse(address)));

    /// <summary>The connection itself refuses http, so the token never leaves the machine.</summary>
    [Fact]
    public async Task A_plain_http_request_is_stopped_before_the_token_is_sent()
    {
        using var client = new HomeAssistantClient(
            (_, _) => Task.FromResult(new[] { IPAddress.Loopback })
        );

        var ex = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.GetInfoAsync("http://homeassistant.local:8123", FakeHomeAssistant.Token, None)
        );

        Assert.Equal(HomeAssistantFailure.Refused, ex.Failure);
        Assert.Contains("only over https", ex.Message);
        Assert.DoesNotContain(FakeHomeAssistant.Token, ex.ToString());
    }

    /// <summary>A saved http connection is told to connect again, and a withdrawn https one that it is not approved.</summary>
    [Fact]
    public void A_saved_http_connection_is_told_to_connect_again_not_to_change_the_setting()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            HomeAssistantAddress.RequireSavedOrigin("http://homeassistant.local:8123", ["https://hub.example.test"])
        );
        Assert.Contains("start_home_assistant_connection", ex.Message);
        Assert.Contains("new long-lived access token", ex.Message);
        Assert.Contains("choose the entities again", ex.Message);
        Assert.Contains("https://hub.example.test", ex.Message);
        Assert.DoesNotContain("restart the gateway", ex.Message);
        HomeAssistantAddress.RequireSavedOrigin("https://hub.example.test", ["https://hub.example.test"]);
        var withdrawn = Assert.Throws<ArgumentException>(() =>
            HomeAssistantAddress.RequireSavedOrigin("https://old.example.test", ["https://hub.example.test"])
        );
        Assert.Contains("not an approved", withdrawn.Message);
    }

    [Theory]
    [InlineData("224.0.0.1")]
    [InlineData("169.254.169.254")]
    public async Task A_name_that_resolves_somewhere_forbidden_gets_no_request(string resolved)
    {
        using var client = new HomeAssistantClient(
            (_, _) => Task.FromResult(new[] { IPAddress.Parse(resolved) })
        );

        var ex = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.GetInfoAsync("https://homeassistant.local:8123", FakeHomeAssistant.Token, None)
        );

        Assert.Equal(HomeAssistantFailure.Refused, ex.Failure);
        Assert.Contains("homeassistant.local", ex.Message);
        Assert.DoesNotContain(FakeHomeAssistant.Token, ex.ToString());
    }

    [Fact]
    public async Task Redirects_are_not_followed_so_the_token_goes_nowhere_else()
    {
        await using var other = await FakeHomeAssistant.StartAsync();
        await using var hub = await FakeHomeAssistant.StartAsync();
        hub.RedirectTo = other.Origin;
        using var client = FakeHomeAssistant.Client();

        var ex = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.GetInfoAsync(hub.Origin, FakeHomeAssistant.Token, None)
        );

        Assert.Equal(HomeAssistantFailure.Refused, ex.Failure);
        Assert.Contains("redirect", ex.Message);
        Assert.Empty(other.Requests);
    }

    [Theory]
    [InlineData(401, HomeAssistantFailure.Unauthorized)]
    [InlineData(500, HomeAssistantFailure.Unreachable)]
    public async Task Hub_errors_name_the_status_without_the_token_or_body(
        int status,
        HomeAssistantFailure failure
    )
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        hub.Status = status;
        using var client = FakeHomeAssistant.Client();

        var ex = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.GetStatesAsync(hub.Origin, FakeHomeAssistant.Token, None)
        );

        Assert.Equal(failure, ex.Failure);
        Assert.Contains(status.ToString(), ex.Message);
        Assert.DoesNotContain(FakeHomeAssistant.Token, ex.ToString());
        Assert.DoesNotContain("private hub error body", ex.ToString());
    }

    [Fact]
    public async Task Times_become_utc_and_only_listed_attributes_are_kept()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        hub.Set(
            "sensor.synthetic_temperature",
            "21.5",
            "2026-01-10T08:00:00.123456-05:00",
            new()
            {
                ["unit_of_measurement"] = "°C",
                ["latitude"] = 1.5,
                ["access_code"] = "synthetic",
            }
        );
        using var client = FakeHomeAssistant.Client();

        var state = await client.GetStateAsync(
            hub.Origin,
            FakeHomeAssistant.Token,
            "sensor.synthetic_temperature",
            None
        );

        Assert.Equal(
            new DateTimeOffset(2026, 1, 10, 13, 0, 0, TimeSpan.Zero).AddTicks(1_234_560),
            state!.UpdatedAt
        );
        Assert.Equal(TimeSpan.Zero, state.UpdatedAt.Offset);
        Assert.True(state.HasLocation);
        Assert.Contains("unit_of_measurement", state.Attributes);
        Assert.DoesNotContain("latitude", state.Attributes);
        Assert.DoesNotContain("access_code", state.Attributes);
    }

    [Fact]
    public async Task A_timestamp_without_an_offset_is_rejected_not_guessed()
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        hub.Set("sensor.synthetic_naive", "1", "2026-01-10T08:00:00");
        using var client = FakeHomeAssistant.Client();

        var ex = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            client.GetStateAsync(
                hub.Origin,
                FakeHomeAssistant.Token,
                "sensor.synthetic_naive",
                None
            )
        );

        Assert.Contains("UTC offset", ex.Message);
    }

    [Theory]
    [InlineData("sensor.a/../../services/lock/unlock")]
    [InlineData("sensor.a?x=1")]
    [InlineData("Sensor.A")]
    [InlineData("sensor")]
    public async Task A_malformed_entity_id_never_reaches_the_hub(string entityId)
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var client = FakeHomeAssistant.Client();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.GetStateAsync(hub.Origin, FakeHomeAssistant.Token, entityId, None)
        );

        Assert.Empty(hub.Requests);
    }

    [Theory]
    [InlineData("POST", "/api/services/lock/unlock")]
    [InlineData("POST", "/api/states/switch.synthetic")]
    [InlineData("DELETE", "/api/states/switch.synthetic")]
    [InlineData("GET", "/api/services")]
    [InlineData("GET", "/api/camera_proxy/camera.synthetic")]
    public async Task The_client_pipeline_refuses_anything_but_the_known_reads(
        string method,
        string path
    )
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var invoker = new HttpMessageInvoker(
            new HomeAssistantClient.ReadOnlyHandler { InnerHandler = new HttpClientHandler() }
        );
        using var request = new HttpRequestMessage(new HttpMethod(method), hub.Origin + path);

        var ex = await Assert.ThrowsAsync<HomeAssistantException>(() =>
            invoker.SendAsync(request, None)
        );

        Assert.Equal(HomeAssistantFailure.Refused, ex.Failure);
        Assert.Empty(hub.Requests);
    }

    [Fact]
    public void The_lens_is_off_without_an_approved_address_and_incomplete_settings_name_the_fix()
    {
        static IConfiguration Config(params (string, string)[] values) =>
            new ConfigurationBuilder()
                .AddInMemoryCollection(values.ToDictionary(v => v.Item1, v => (string?)v.Item2))
                .Build();

        Assert.False(SmartHomeOptions.From(Config()).Enabled);
        var origin = ("Sailfold:SmartHome:AllowedOrigins:0", "https://homeassistant.local:8123");
        var owner = Assert.Throws<InvalidOperationException>(() =>
            SmartHomeOptions.From(Config(origin))
        );
        Assert.Contains("Sailfold:SmartHome:Owner", owner.Message);
        var project = Assert.Throws<InvalidOperationException>(() =>
            SmartHomeOptions.From(
                Config(origin, ("Sailfold:SmartHome:Owner", "synthetic-login"))
            )
        );
        Assert.Contains("TokenProjectId", project.Message);
        var bad = Assert.Throws<InvalidOperationException>(() =>
            SmartHomeOptions.From(Config(("Sailfold:SmartHome:AllowedOrigins:0", "ftp://hub")))
        );
        Assert.Contains("AllowedOrigins", bad.Message);
    }

    [Fact]
    public void Smart_home_tools_are_registered_only_when_enabled_and_reads_alone_are_open_to_read_accounts()
    {
        Assert.DoesNotContain(
            typeof(SmartHomeTools),
            GatewayToolSurface.ToolTypes()
        );
        Assert.Contains(
            typeof(SmartHomeTools),
            GatewayToolSurface.ToolTypes(smartHomeEnabled: true)
        );
        Assert.True(GatewayPolicy.Allows("read", "get_smart_home_states"));
        foreach (
            var write in new[]
            {
                "allow_smart_home_entity",
                "start_home_assistant_connection",
                "disconnect_home_assistant",
                "sync_smart_home",
            }
        )
            Assert.False(GatewayPolicy.Allows("read", write));
    }

    [Fact]
    public void No_smart_home_tool_takes_a_token()
    {
        var parameters = typeof(SmartHomeTools)
            .GetMethods()
            .SelectMany(m => m.GetParameters())
            .Select(p => p.Name!);

        Assert.DoesNotContain(parameters, p =>
            p.Contains("token", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void The_connect_page_encodes_values_and_uses_a_password_field()
    {
        var html = SmartHomeConnectPage.Form("\"><script>", "https://hub.test");

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("type=\"password\"", html);
    }

    [Fact]
    public async Task A_secrets_manager_failure_never_repeats_the_token()
    {
        var store = new BwsSecretStore(
            "synthetic-project",
            "Home Assistant access token",
            (args, _) => Task.FromResult((1, "", "rejected value " + args[3]))
        );

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.CreateAsync("synthetic-name", FakeHomeAssistant.Token, None)
        );

        Assert.DoesNotContain(FakeHomeAssistant.Token, ex.Message);
        Assert.Contains("[redacted]", ex.Message);
        Assert.Contains("BWS_ACCESS_TOKEN", ex.Message);
    }

    [Fact]
    public async Task A_secrets_manager_timeout_is_an_error_but_caller_cancellation_stays_cancellation()
    {
        var store = new BwsSecretStore(
            "synthetic-project",
            "Home Assistant access token",
            async (_, ct) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return (0, "", "");
            },
            TimeSpan.FromMilliseconds(50)
        );

        var timedOut = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.ReadAsync("synthetic-id", None)
        );
        using var caller = new CancellationTokenSource();
        caller.Cancel();

        Assert.IsType<TimeoutException>(timedOut.InnerException);
        Assert.Contains("did not finish", timedOut.Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.ReadAsync("synthetic-id", caller.Token)
        );
        // A timed-out delete must not be mistaken for "already gone".
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.DeleteAsync("synthetic-id", None)
        );
    }
}
