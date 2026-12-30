using Sailfold.Core;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Coordination;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Weather;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>
/// One call through each of the tool classes that otherwise only their services cover, so that an argument passed to the wrong
/// place fails a test. Real database, synthetic people and places.
/// </summary>
public sealed class ToolRoundTripTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private IDbContextFactory<CoreDbContext> Core => fx.Get<IDbContextFactory<CoreDbContext>>();

    [DbFact]
    public async Task A_goal_keeps_every_argument_it_was_created_with()
    {
        var owner = fx.NewPerson("Owner");
        var tools = new GoalTools(new GoalService(Core, TimeProvider.System));
        using var _ = DbFixture.As(owner.Login);
        var title = "Synthetic walk " + Guid.NewGuid().ToString("N")[..8];

        // CreateGoal refuses a start more than a year ahead, so the dates follow the clock.
        var today = TimeProvider.System.Today();
        var startsOn = today.AddDays(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var endsOn = today.AddDays(60).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        await tools.CreateGoal(title, 30, "minutes", "daily", "America/New_York", "mon,wed", startsOn, endsOn);

        var listed = await tools.ListGoals();
        foreach (var expected in new[] { title, "30", "minutes", "daily", "America/New_York", "mon", "wed", startsOn, endsOn })
            Assert.Contains(expected, listed);
    }

    [DbFact]
    public async Task A_commitment_is_retitled_redated_and_closed_through_its_tools()
    {
        var owner = fx.NewPerson("Owner");
        var tools = new CommitmentTools(new CommitmentService(Core, TimeProvider.System));
        using var _ = DbFixture.As(owner.Login);
        var service = new CommitmentService(Core, TimeProvider.System);
        var id = (await service.AddAsync("Synthetic errand", null, null, null, [])).Commitment.Id;

        await tools.UpdateCommitment(id, "Synthetic errand, renamed", new DateOnly(2030, 3, 4));
        await tools.SetCommitmentStatus(id, "done");

        var stored = Assert.Single(await service.ListAsync(includeClosed: true), c => c.Id == id);
        Assert.Equal(("Synthetic errand, renamed", new DateOnly(2030, 3, 4)), (stored.Title, stored.DueOn));
        Assert.Equal("done", stored.Status, ignoreCase: true);
    }

    [DbFact]
    public async Task A_weather_location_is_added_read_and_removed_through_its_tools()
    {
        var owner = fx.NewPerson("Owner");
        var nws = new FakeNws();
        var tools = new WeatherTools(new WeatherService(Core, nws.Client(), new TestClock(FakeNws.Now)));
        using var _ = DbFixture.As(owner.Login);
        var name = "l-" + Guid.NewGuid().ToString("N")[..12];

        await tools.AddWeatherLocation(name, 40.5, -80.25);
        Assert.Contains(name, await tools.ListWeatherLocations());
        await tools.GetWeatherAlerts(name);
        Assert.Single(nws.Requests, r => r.RequestUri!.PathAndQuery.StartsWith("/alerts/", StringComparison.Ordinal) && r.RequestUri.Query.Contains("point=40.5,-80.25"));
        await tools.RemoveWeatherLocation(name);
        Assert.DoesNotContain(name, await tools.ListWeatherLocations());
    }
}
