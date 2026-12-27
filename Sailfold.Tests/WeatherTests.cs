using System.Net;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Weather;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Stands in for api.weather.gov with synthetic answers; no test makes a live call.</summary>
internal sealed class FakeNws : HttpMessageHandler
{
    public static readonly DateTimeOffset Now = new(2030, 1, 10, 18, 0, 0, TimeSpan.Zero);

    public List<HttpRequestMessage> Requests { get; } = [];
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public DateTimeOffset Updated { get; set; } = Now.AddHours(-1);
    public string TimeZone { get; set; } = "America/Chicago";
    public string ForecastUrl { get; set; } = "https://api.weather.gov/gridpoints/AAA/1,2/forecast";
    public string? Body { get; set; }
    public bool Unreachable { get; set; }
    public bool Alerting { get; set; } = true;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Requests.Add(request);
        if (Unreachable)
            throw new HttpRequestException(HttpRequestError.ConnectionError, "synthetic");
        var path = request.RequestUri!.AbsolutePath;
        object answer =
            path.StartsWith("/points/", StringComparison.Ordinal)
                ? new { properties = new { forecast = ForecastUrl, timeZone = TimeZone } }
            : path.StartsWith("/alerts/", StringComparison.Ordinal)
                ? new
                {
                    updated = Updated,
                    features = Alerting
                        ? new object[]
                        {
                            new
                            {
                                properties = new
                                {
                                    @event = "Freeze Warning",
                                    severity = "Moderate",
                                    senderName = "NWS Example",
                                    sent = Now.AddHours(-2),
                                    ends = Now.AddHours(3),
                                    instruction = "Protect plants.",
                                },
                            },
                        }
                        : [],
                }
            : new
            {
                properties = new
                {
                    updateTime = Updated,
                    periods = new[] { Period("Today", 0, 6), Period("Tonight", 6, 18) },
                },
            };
        return Task.FromResult(
            new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body ?? JsonSerializer.Serialize(answer)),
            }
        );
    }

    private static object Period(string name, int from, int to) =>
        new
        {
            name,
            startTime = Now.AddHours(from),
            endTime = Now.AddHours(to),
            temperature = 30,
            temperatureUnit = "F",
            probabilityOfPrecipitation = new { value = 40 },
            shortForecast = "Cloudy",
        };

    public NwsClient Client(string? userAgent = null) => new(new HttpClient(this), userAgent);
}

/// <summary>A clock a test can move.</summary>
internal sealed class WeatherClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = FakeNws.Now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>What is sent to the provider and how its answers and failures are read.</summary>
public class NwsClientTests
{
    [Fact]
    public async Task A_request_carries_only_the_rounded_point_and_a_generic_client_name()
    {
        var nws = new FakeNws();

        await nws.Client().AlertsAsync(40.5, -80.25, default);

        var request = Assert.Single(nws.Requests);
        Assert.Equal(
            "https://api.weather.gov/alerts/active?status=actual&point=40.5,-80.25",
            request.RequestUri!.ToString()
        );
        Assert.Equal("household-weather-client", request.Headers.UserAgent.ToString());
        Assert.Null(request.Content);
        Assert.Null(request.Headers.Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "HTTP 503")]
    [InlineData(HttpStatusCode.TooManyRequests, "HTTP 429")]
    public async Task A_failed_request_says_what_failed_and_what_to_do(
        HttpStatusCode status,
        string cause
    )
    {
        var error = await Assert.ThrowsAsync<WeatherUnavailableException>(() =>
            new FakeNws { Status = status }
                .Client()
                .AlertsAsync(40.5, -80.25, default)
        );

        Assert.Contains(cause, error.Message);
        Assert.Contains("Next step", error.Message);
        Assert.DoesNotContain("40.5", error.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task An_answer_without_an_alert_list_never_reads_as_no_alerts(string body) =>
        await Assert.ThrowsAsync<WeatherUnavailableException>(() =>
            new FakeNws { Body = body }
                .Client()
                .AlertsAsync(40.5, -80.25, default)
        );

    [Fact]
    public async Task A_forecast_without_periods_and_an_unreachable_service_are_failures()
    {
        var empty = new FakeNws { Body = """{"properties":{"periods":[]}}""" };
        var error = await Assert.ThrowsAsync<WeatherUnavailableException>(() =>
            empty.Client().ForecastAsync(new Uri("https://api.weather.gov/x"), default)
        );
        Assert.Contains("no periods", error.Message);

        error = await Assert.ThrowsAsync<WeatherUnavailableException>(() =>
            new FakeNws { Unreachable = true }
                .Client()
                .PointAsync(40.5, -80.25, default)
        );
        Assert.Contains("could not be reached", error.Message);
    }

    [Fact]
    public async Task A_forecast_address_on_another_host_is_not_followed()
    {
        var nws = new FakeNws { ForecastUrl = "https://elsewhere.example/forecast" };

        await Assert.ThrowsAsync<WeatherUnavailableException>(() =>
            nws.Client().PointAsync(40.5, -80.25, default)
        );
    }

    [Fact]
    public async Task A_point_outside_coverage_says_so()
    {
        var error = await Assert.ThrowsAsync<ToolException>(() =>
            new FakeNws { Status = HttpStatusCode.NotFound }
                .Client()
                .PointAsync(0, 0, default)
        );

        Assert.Contains("does not cover", error.Message);
    }

    [Fact]
    public void The_installer_lets_the_service_remove_a_location()
    {
        var installer = File.ReadAllText(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                "..",
                "..",
                "scripts",
                "sql",
                "gateway-role.sql"
            )
        );

        Assert.Contains("GRANT DELETE ON core.named_location TO __ROLE__;", installer);
    }
}

/// <summary>Who may use which location, and stale or missing provider answers, against a real database.</summary>
public class WeatherServiceTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private (WeatherService Service, FakeNws Nws, WeatherClock Clock) New()
    {
        var nws = new FakeNws();
        var clock = new WeatherClock();
        var service = new WeatherService(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            nws.Client(),
            clock
        );
        return (service, nws, clock);
    }

    // Names are unique per test so that shared locations left by other runs do not collide.
    private static string Name() => "l-" + Guid.NewGuid().ToString("N")[..12];

    private Guid NewChild(Guid guardian, out string login)
    {
        var child = fx.NewPerson("Child");
        login = child.Login;
        using var core = fx.Core();
        core.Guardianships.Add(
            new Guardianship
            {
                HouseholdId = fx.HouseholdId,
                GuardianId = guardian,
                ChildId = child.Id,
                StartsOn = new DateOnly(2020, 1, 1),
            }
        );
        core.SaveChanges();
        return child.Id;
    }

    [DbFact]
    public async Task A_personal_location_is_its_owners_alone()
    {
        var (service, nws, _) = New();
        var owner = fx.NewPerson();
        var other = fx.NewPerson();
        var name = Name();
        using (DbFixture.As(owner.Login))
            await service.AddAsync(name, 40.123456, -80.987654);

        using (DbFixture.As(other.Login))
        {
            Assert.DoesNotContain(await service.ListAsync(), l => l.Name == name);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.ForecastAsync(name)
            );
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AlertsAsync(name));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RemoveAsync(name));
        }

        Assert.Empty(nws.Requests);
        await using var core = fx.Core();
        Assert.Equal(
            3,
            await core.AccessLog.CountAsync(e =>
                e.CallerPersonId == other.Id && e.Domain == "weather" && e.Outcome == "denied"
            )
        );
        using (DbFixture.As(owner.Login))
        {
            var mine = Assert.Single(await service.ListAsync(), l => l.Name == name);
            Assert.Equal((40.123, -80.988, true), (mine.Latitude, mine.Longitude, mine.Yours));
        }
    }

    [DbFact]
    public async Task A_shared_location_is_readable_by_all_but_changed_only_by_adults()
    {
        var (service, _, _) = New();
        var adult = fx.NewPerson();
        var other = fx.NewPerson();
        NewChild(adult.Id, out var child);
        var name = Name();
        using (DbFixture.As(adult.Login))
            await service.AddAsync(name, 40.5, -80.25, shared: true);

        using (DbFixture.As(child))
        {
            Assert.Contains(await service.ListAsync(), l => l.Name == name && !l.Yours);
            await service.AlertsAsync(name);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RemoveAsync(name));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.AddAsync(Name(), 40.5, -80.25, shared: true)
            );
        }
        using (DbFixture.As(other.Login))
            Assert.Equal(name, await service.RemoveAsync(name));
        using (DbFixture.As(adult.Login))
            Assert.DoesNotContain(await service.ListAsync(), l => l.Name == name);
    }

    [DbFact]
    public async Task Adding_twice_changes_nothing_and_bad_input_is_refused()
    {
        var (service, _, _) = New();
        var person = fx.NewPerson();
        var name = Name();
        using var scope = DbFixture.As(person.Login);

        await service.AddAsync(name, 40.5, -80.25);
        await service.AddAsync($"  {name.ToUpperInvariant()} ", 40.50001, -80.25);

        Assert.Single(await service.ListAsync(), l => l.Name == name);
        var moved = await Assert.ThrowsAsync<ToolException>(() =>
            service.AddAsync(name, 41, -80.25)
        );
        Assert.Contains("already exists", moved.Message);
        foreach (
            var (bad, lat, lon, expect) in new[]
            {
                ("", 40d, -80d, "name"),
                (Name(), 91d, -80d, "latitude"),
                (Name(), double.NaN, -80d, "latitude"),
                (Name(), 40d, 181d, "longitude"),
            }
        )
        {
            var error = await Assert.ThrowsAsync<ToolException>(() =>
                service.AddAsync(bad, lat, lon)
            );
            Assert.Contains(expect, error.Message);
        }
        await Assert.ThrowsAsync<ToolException>(() => service.ForecastAsync(" "));
    }

    [DbFact]
    public async Task Answers_name_the_source_and_times_in_the_locations_time_zone()
    {
        var (service, _, _) = New();
        using var scope = DbFixture.As(fx.NewPerson().Login);
        var name = Name();
        await service.AddAsync(name, 40.5, -80.25);

        var forecast = await service.ForecastAsync(name);
        var alerts = await service.AlertsAsync(name);

        Assert.Equal(WeatherService.Source, forecast.About.Source);
        Assert.Equal("America/Chicago", forecast.About.TimeZone);
        Assert.False(forecast.About.Stale);
        // 18:00 UTC in January is noon in Chicago.
        Assert.Equal(TimeSpan.FromHours(-6), forecast.Periods[0].Start.Offset);
        Assert.Equal(12, forecast.Periods[0].Start.Hour);
        Assert.Equal(11, forecast.About.LastUpdated!.Value.Hour);
        Assert.Equal("official alert", alerts.About.Kind);
        Assert.Equal(TimeSpan.FromHours(-6), Assert.Single(alerts.Alerts).Ends!.Value.Offset);
    }

    [DbFact]
    public async Task An_old_provider_update_or_outage_is_marked_stale()
    {
        var (service, nws, clock) = New();
        using var scope = DbFixture.As(fx.NewPerson().Login);
        var name = Name();
        await service.AddAsync(name, 40.5, -80.25);
        nws.Updated = FakeNws.Now.AddHours(-13);
        var old = await service.ForecastAsync(name);
        Assert.True(old.About.Stale);
        Assert.Contains("12 hours", old.About.StaleReason);

        await service.AlertsAsync(name);
        nws.Unreachable = true;
        clock.Now = FakeNws.Now.AddHours(1);
        var forecast = await service.ForecastAsync(name);
        var alerts = await service.AlertsAsync(name);

        Assert.True(forecast.About.Stale);
        Assert.Contains("could not be reached", forecast.About.StaleReason);
        Assert.True(alerts.About.Stale);
        Assert.Contains("Do NOT assume", alerts.Note);
        Assert.Single(alerts.Alerts);
        Assert.Equal("America/Chicago", alerts.About.TimeZone);

        // Expired alerts and ended periods are not shown from the saved copy.
        clock.Now = FakeNws.Now.AddHours(5);
        Assert.Empty((await service.AlertsAsync(name)).Alerts);
        clock.Now = FakeNws.Now.AddHours(7);
        Assert.Equal("Tonight", Assert.Single((await service.ForecastAsync(name)).Periods).Name);

        // Past the fallback age there is no answer at all.
        clock.Now = FakeNws.Now.AddHours(25);
        await Assert.ThrowsAsync<WeatherUnavailableException>(() => service.AlertsAsync(name));
        await Assert.ThrowsAsync<WeatherUnavailableException>(() => service.ForecastAsync(name));
    }

    [DbFact]
    public async Task With_nothing_saved_a_provider_failure_is_an_error()
    {
        var (service, nws, _) = New();
        using var scope = DbFixture.As(fx.NewPerson().Login);
        var name = Name();
        await service.AddAsync(name, 40.5, -80.25);
        nws.Status = HttpStatusCode.ServiceUnavailable;

        await Assert.ThrowsAsync<WeatherUnavailableException>(() => service.ForecastAsync(name));
        await Assert.ThrowsAsync<WeatherUnavailableException>(() => service.AlertsAsync(name));
    }

    [DbFact]
    public async Task No_alerts_is_reported_as_a_dated_answer_not_a_guarantee()
    {
        var (service, nws, _) = New();
        nws.Alerting = false;
        using var scope = DbFixture.As(fx.NewPerson().Login);
        var name = Name();
        await service.AddAsync(name, 40.5, -80.25);

        var report = await service.AlertsAsync(name);

        Assert.Empty(report.Alerts);
        Assert.Contains("not a guarantee", report.Note);
        Assert.Equal(FakeNws.Now, report.About.RetrievedAt);
    }
}
