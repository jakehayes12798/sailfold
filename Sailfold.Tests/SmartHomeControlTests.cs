using System.Net;
using System.Security.Claims;
using Sailfold.Gateway;
using Sailfold.Lens.SmartHome.Models;
using Sailfold.Lens.SmartHome.Services;
using Sailfold.Lens.SmartHome.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Opt-in control of lights and plugs (ADR-0023) against the fake hub, with synthetic people and devices.</summary>
public sealed partial class SmartHomeTests
{
    private readonly OffsetClock _clock = new();

    private SmartHomeControl Control => Get<SmartHomeControl>();

    private static string StateOf(SmartHomeConfirmationLink link) => link.OpenThisLink.Split("state=")[1];

    private void SetDevice(string entityId, string state, string? deviceClass = null)
    {
        var attributes = new Dictionary<string, object> { ["friendly_name"] = "Synthetic " + entityId };
        if (deviceClass is not null)
            attributes["device_class"] = deviceClass;
        _hub.Set(entityId, state, Ago(10).ToString("O"), attributes);
    }

    private async Task<string> SharedLightAsync(string name = "lamp")
    {
        var entity = Id(name, "light");
        SetDevice(entity, "off");
        await ConnectAsync();
        await AllowAsync(entity, "household");
        return entity;
    }

    private async Task<T> AsAsync<T>(string login, Func<Task<T>> act)
    {
        using var _ = DbFixture.As(login);
        return await act();
    }

    private async Task EnableAsync(string entityId, params string[] people)
    {
        var link = await AsAsync(_owner.Login, () => Control.EnableAsync(entityId, people));
        var result = await Control.ConfirmAsync(StateOf(link), approve: true);
        Assert.True(result.Done, result.Message);
    }

    private Task<SmartHomeConfirmationLink> RequestAsync(string login, string entityId, string action = "on") =>
        AsAsync(login, () => Control.RequestAsync(entityId, action));

    private async Task<List<SmartHomeControlEvent>> EventsAsync(string entityId)
    {
        await using var db = Db();
        return await db.ControlEvents.AsNoTracking().Where(e => e.ExternalId == entityId).OrderBy(e => e.At).ToListAsync();
    }

    [DbFact]
    public async Task Control_is_off_by_default_and_refuses_even_the_owner()
    {
        var light = await SharedLightAsync();

        var refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));

        Assert.Contains("not turned on for you, so nothing was sent", refused.Message);
        Assert.Contains("enable_smart_home_control", refused.Message);
        Assert.Empty(_hub.ServiceCalls);
        Assert.Equal("refused", Assert.Single(await EventsAsync(light)).Outcome);
        using var _ = DbFixture.As(_owner.Login);
        var tool = await Assert.ThrowsAsync<McpException>(() => Get<SmartHomeControlTools>().Request(light, "on"));
        Assert.Contains("not turned on for you", tool.Message);
    }

    /// <summary>An access error the runtime throws is neither shown to the caller nor left out of the history.</summary>
    [DbFact]
    public async Task A_runtime_access_error_is_logged_not_quoted_by_control_and_sync()
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var link = await RequestAsync(_owner.Login, light);
        var failure = Record.Exception(() => File.ReadAllBytes(Path.TrimEndingDirectorySeparator(Path.GetTempPath())));
        Assert.IsType<UnauthorizedAccessException>(failure);
        _secrets.FailRead = failure;

        var confirmed = await Control.ConfirmAsync(StateOf(link), true);
        var synced = await SyncAsync();

        Assert.False(confirmed.Done);
        foreach (var text in new[] { confirmed.Message, synced.Message })
        {
            Assert.Contains("reference", text);
            Assert.DoesNotContain(failure.Message, text);
        }
        Assert.Contains(await EventsAsync(light), e => e.Outcome == "refused");
    }

    /// <summary>A runtime access error while saving a connection is named by a log reference, not its own message.</summary>
    [DbFact]
    public async Task A_runtime_access_error_is_not_quoted_by_connect()
    {
        var failure = Record.Exception(() => File.ReadAllBytes(Path.TrimEndingDirectorySeparator(Path.GetTempPath())));
        _secrets.FailCreate = failure;
        using var _ = DbFixture.As(_owner.Login);
        var (url, _, _) = await Get<SmartHomeConnections>().StartAsync(null);

        var result = await Get<SmartHomeConnections>().CompleteAsync(url.Split("state=")[1], FakeHomeAssistant.Token);

        Assert.False(result.Connected);
        Assert.Contains("reference", result.Message);
        Assert.DoesNotContain(failure!.Message, result.Message);
    }

    /// <summary>A runtime error that stops a control request is recorded in the history without its message.</summary>
    [DbFact]
    public async Task A_runtime_error_refusing_a_request_is_not_recorded_verbatim()
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var failure = Record.Exception(() => new string('a', -1));
        _secrets.FailRead = failure;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RequestAsync(_owner.Login, light));

        var refused = Assert.Single(await EventsAsync(light), e => e.Outcome == "refused");
        Assert.Contains("unexpected server error", refused.Detail);
        Assert.Contains("reference", refused.Detail);
        Assert.DoesNotContain(failure!.Message, refused.Detail);
    }

    [DbFact]
    public async Task Nothing_changes_until_a_person_confirms_and_each_link_works_once()
    {
        var light = await SharedLightAsync();
        var enable = await AsAsync(_owner.Login, () => Control.EnableAsync(light, ["me"]));

        // Asking to enable is not enabling, and looking at the page changes nothing.
        Assert.NotNull(await Control.PendingAsync(StateOf(enable)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
        Assert.True((await Control.ConfirmAsync(StateOf(enable), true)).Done);

        var link = await RequestAsync(_owner.Login, light);
        Assert.StartsWith("https://gateway.test.example/smarthome/confirm?state=", link.OpenThisLink);
        Assert.Empty(_hub.ServiceCalls);

        var result = await Control.ConfirmAsync(StateOf(link), true);

        Assert.True(result.Done, result.Message);
        var call = Assert.Single(_hub.ServiceCalls);
        Assert.Equal("/api/services/light/turn_on", call.Path);
        Assert.Equal($$"""{"entity_id":"{{light}}"}""", call.Body);
        Assert.False((await Control.ConfirmAsync(StateOf(link), true)).Done);
        Assert.Single(_hub.ServiceCalls);
        var events = await EventsAsync(light);
        Assert.Equal(
            ["requested", "sending", "done"],
            events.Where(e => e.Action == SmartHomeControlEvent.TurnOn && e.Outcome != "refused").Select(e => e.Outcome)
        );
        await using var db = Db();
        var rows = await db
            .Database.SqlQueryRaw<string>("SELECT to_jsonb(t)::text AS \"Value\" FROM smarthome.control_event t")
            .ToListAsync();
        Assert.DoesNotContain(rows, r => r.Contains(FakeHomeAssistant.Token) || r.Contains(StateOf(link)));
    }

    [DbFact]
    public async Task Cancelling_or_waiting_too_long_sends_nothing()
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");

        var cancelled = await RequestAsync(_owner.Login, light);
        Assert.Contains("Nothing changed", (await Control.ConfirmAsync(StateOf(cancelled), false)).Message);
        Assert.False((await Control.ConfirmAsync(StateOf(cancelled), true)).Done);
        var late = await RequestAsync(_owner.Login, light, "off");
        _clock.Ahead = SmartHomeControl.LinkLifetime + TimeSpan.FromSeconds(1);

        var result = await Control.ConfirmAsync(StateOf(late), true);

        Assert.False(result.Done);
        Assert.Contains("expired", result.Message);
        Assert.Empty(_hub.ServiceCalls);
        Assert.Contains(await EventsAsync(light), e => e.Outcome == "cancelled");
    }

    [DbFact]
    public async Task Turning_control_off_applies_at_once_to_what_is_waiting()
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var waiting = await RequestAsync(_owner.Login, light);

        await AsAsync(_owner.Login, () => Control.DisableAsync(light));

        Assert.False((await Control.ConfirmAsync(StateOf(waiting), true)).Done);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
        // Turning it on again does not revive the old link.
        await EnableAsync(light, "me");
        Assert.False((await Control.ConfirmAsync(StateOf(waiting), true)).Done);
        // A waiting request to turn it on is cancelled too.
        await AsAsync(_owner.Login, () => Control.DisableAsync(light));
        var enabling = await AsAsync(_owner.Login, () => Control.EnableAsync(light, ["me"]));
        await AsAsync(_owner.Login, () => Control.DisableAsync(light));
        Assert.False((await Control.ConfirmAsync(StateOf(enabling), true)).Done);
        Assert.Empty(_hub.ServiceCalls);
    }

    [DbFact]
    public async Task A_confirmation_queued_behind_turning_control_off_does_nothing()
    {
        var light = await SharedLightAsync();
        var link = await AsAsync(_owner.Login, () => Control.EnableAsync(light, ["me"]));
        Task<string> disabling;
        Task<SmartHomeControlResult> confirming;
        using (await Get<SmartHomeGate>().EnterAsync())
        {
            disabling = AsAsync(_owner.Login, () => Control.DisableAsync(light));
            // The disable is queued before the confirmation is made, so it gets the gate first.
            await EventuallyAsync(() => Task.FromResult(Get<SmartHomeGate>().Waiting == 1), "the disable to queue for the gate");
            confirming = Control.ConfirmAsync(StateOf(link), true);
        }
        await disabling;

        Assert.False((await confirming).Done);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
    }

    [DbFact]
    public async Task Turning_control_off_cancels_a_request_that_is_still_being_made()
    {
        var light = await SharedLightAsync();
        Task? disabling = null;
        _secrets.BeforeRead = () =>
        {
            _secrets.BeforeRead = null;
            disabling = Control.DisableAsync(light);
            disabling.Wait(TimeSpan.FromSeconds(2));
        };

        var link = await AsAsync(_owner.Login, () => Control.EnableAsync(light, ["me"]));
        await disabling!;

        Assert.False((await Control.ConfirmAsync(StateOf(link), true)).Done);
    }

    [DbFact]
    public async Task Only_the_people_the_owner_names_can_act()
    {
        var other = fx.NewPerson("Other");
        var stranger = fx.NewPerson("Stranger");
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AsAsync(other.Login, () => Control.EnableAsync(light, ["me"]))
        );
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(other.Login, light));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AsAsync(other.Login, () => Control.DisableAsync(light))
        );
        Assert.Empty((await AsAsync(other.Login, Control.StatusAsync)).Devices);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync("https://idp.test/|nobody", light));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            AsAsync(_owner.Login, () => Control.EnableAsync(light, []))
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            AsAsync(_owner.Login, () => Control.EnableAsync(light, ["household"]))
        );
        Assert.Empty(_hub.ServiceCalls);

        await EnableAsync(light, other.Name);

        // The list is replaced, so the owner is no longer on it.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(stranger.Login, light));
        var link = await RequestAsync(other.Login, light);
        Assert.True((await Control.ConfirmAsync(StateOf(link), true)).Done);
        Assert.Single((await AsAsync(other.Login, Control.StatusAsync)).Devices);
        await AsAsync(other.Login, () => Control.DisableAsync(light));
        Assert.Empty((await AsAsync(_owner.Login, Control.StatusAsync)).Devices);
    }

    [DbFact]
    public async Task A_device_shared_with_one_person_cannot_be_given_to_someone_who_cannot_see_it()
    {
        var other = fx.NewPerson("Other");
        var light = Id("bedside", "light");
        SetDevice(light, "off");
        await ConnectAsync();
        await AllowAsync(light, other.Name);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            AsAsync(_owner.Login, () => Control.EnableAsync(light, ["me"]))
        );
        await EnableAsync(light, other.Name);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
        // The owner manages the switch without reading the other adult's entity.
        var device = Assert.Single((await AsAsync(_owner.Login, Control.StatusAsync)).Devices);
        Assert.Equal(light, device.Name);
    }

    [DbFact]
    public async Task Changing_who_sees_a_device_or_removing_it_turns_control_off()
    {
        var other = fx.NewPerson("Other");
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var waiting = await RequestAsync(_owner.Login, light);

        await AllowAsync(light, "me");

        Assert.False((await Control.ConfirmAsync(StateOf(waiting), true)).Done);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
        await EnableAsync(light, "me");
        using (DbFixture.As(_owner.Login))
            await Get<SmartHomeConnections>().RemoveAsync(light);
        await AllowAsync(light, "household");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAsync(_owner.Login, light));
        Assert.Empty(_hub.ServiceCalls);
    }

    [DbFact]
    public async Task Only_lights_and_plugs_can_be_controlled()
    {
        var refused = new (string Entity, string? DeviceClass)[]
        {
            (Id("front", "lock"), null),
            (Id("garage", "cover"), "garage"),
            (Id("panel", "alarm_control_panel"), null),
            (Id("relay", "switch"), null),
            (Id("generic", "switch"), "switch"),
            (Id("fan", "fan"), null),
        };
        var plug = Id("heater", "switch");
        var away = Id("away", "light");
        foreach (var (entity, deviceClass) in refused)
            SetDevice(entity, "off", deviceClass);
        SetDevice(plug, "off", "outlet");
        SetDevice(away, "unavailable");
        await ConnectAsync();
        foreach (var entity in refused.Select(r => r.Entity).Append(plug).Append(away))
            await AllowAsync(entity, "household");

        foreach (var (entity, _) in refused)
        {
            var error = await Assert.ThrowsAsync<ArgumentException>(() =>
                AsAsync(_owner.Login, () => Control.EnableAsync(entity, ["me"]))
            );
            Assert.Contains("Only lights and plugs", error.Message);
        }
        await Assert.ThrowsAsync<ArgumentException>(() =>
            AsAsync(_owner.Login, () => Control.EnableAsync(away, ["me"]))
        );
        await EnableAsync(plug, "me");
        await Assert.ThrowsAsync<ArgumentException>(() => RequestAsync(_owner.Login, plug, "toggle"));

        // Retyped on the hub after the request: checked again before anything is sent.
        var waiting = await RequestAsync(_owner.Login, plug);
        SetDevice(plug, "off", "switch");
        var result = await Control.ConfirmAsync(StateOf(waiting), true);

        Assert.False(result.Done);
        Assert.Contains("Nothing was changed", result.Message);
        Assert.Empty(_hub.ServiceCalls);
        Assert.Contains(await EventsAsync(plug), e => e.Outcome == "refused");
    }

    [DbTheory]
    [InlineData(500, "unknown", "may or may not have changed")]
    [InlineData(401, "failed", "was not changed")]
    public async Task A_hub_failure_is_logged_and_said_plainly(int status, string outcome, string said)
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var link = await RequestAsync(_owner.Login, light);
        _hub.ServiceStatus = status;

        var result = await Control.ConfirmAsync(StateOf(link), true);

        Assert.False(result.Done);
        Assert.Contains(said, result.Message);
        Assert.DoesNotContain(FakeHomeAssistant.Token, result.Message);
        Assert.Single(_hub.ServiceCalls);
        Assert.Contains(await EventsAsync(light), e => e.Outcome == outcome);
    }

    [DbFact]
    public async Task An_unreachable_hub_sends_nothing()
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var link = await RequestAsync(_owner.Login, light);
        _hub.Status = 503;

        var result = await Control.ConfirmAsync(StateOf(link), true);

        Assert.False(result.Done);
        Assert.Contains("Nothing was changed", result.Message);
        Assert.Empty(_hub.ServiceCalls);
        Assert.Contains(await EventsAsync(light), e => e.Outcome == "refused" && e.Action == SmartHomeControlEvent.TurnOn);
    }

    [DbFact]
    public async Task The_confirm_page_changes_nothing_until_its_confirm_button_is_posted()
    {
        var light = await SharedLightAsync();
        await EnableAsync(light, "me");
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(Control);
        await using var app = builder.Build();
        // A browser that is also signed in to the web app: its session must not block the plain form.
        app.Use((context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([], WebSignIn.SessionScheme));
            return next(context);
        });
        app.UseWebCsrfProtection(new GatewayOptions { PublicUrl = "https://gateway.test.example" });
        SmartHomeConfirmPage.Map(app);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        async Task<HttpResponseMessage> PostAsync(SmartHomeConfirmationLink link, string decision) =>
            await http.PostAsync(
                SmartHomeConfirmPage.Route,
                new FormUrlEncodedContent(
                    new Dictionary<string, string> { ["state"] = StateOf(link), ["decision"] = decision }
                )
            );

        var cancelled = await RequestAsync(_owner.Login, light);
        var page = await http.GetStringAsync($"{SmartHomeConfirmPage.Route}?state={StateOf(cancelled)}");
        Assert.Contains("Turn on Synthetic", page);
        Assert.Empty(_hub.ServiceCalls);
        // Anything but the confirm button cancels.
        await PostAsync(cancelled, "");
        Assert.Empty(_hub.ServiceCalls);

        var confirmed = await RequestAsync(_owner.Login, light);
        var response = await PostAsync(confirmed, "confirm");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(_hub.ServiceCalls);
    }

    [Fact]
    public void The_confirm_page_encodes_device_names()
    {
        var html = SmartHomeConfirmPage.Form("s", new SmartHomePendingControl("Turn on <script>x</script>", "Alex"));

        Assert.DoesNotContain("<script>", html);
    }

    [Theory]
    [InlineData("lock.front_door")]
    [InlineData("cover.garage")]
    [InlineData("alarm_control_panel.home")]
    [InlineData("homeassistant.restart")]
    [InlineData("../services/lock/unlock")]
    public async Task The_control_client_sends_nothing_but_light_and_switch_calls(string entityId)
    {
        await using var hub = await FakeHomeAssistant.StartAsync();
        using var client = FakeHomeAssistant.ControlClient();

        var error = await Assert.ThrowsAsync<HomeAssistantControlException>(() =>
            client.SwitchAsync(hub.Origin, FakeHomeAssistant.Token, entityId, true)
        );

        Assert.False(error.MayHaveChanged);
        Assert.Empty(hub.Requests);
    }
}
