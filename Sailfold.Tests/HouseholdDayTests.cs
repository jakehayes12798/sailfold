using System.Globalization;
using System.Text.Json;
using Sailfold.Core;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Pets.Models;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.Vehicles.Tools;
using Sailfold.Lens.Wellness.Tools;
using Hl7.Fhir.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using Task = System.Threading.Tasks.Task;

namespace Sailfold.Tests;

/// <summary>A clock stopped at one instant in a zone a fixed number of hours from UTC.</summary>
/// <param name="utc">The instant.</param>
/// <param name="offsetHours">The household zone's offset from UTC.</param>
internal sealed class HouseholdTestClock(string utc, int offsetHours) : TimeProvider
{
    private readonly DateTimeOffset _now = DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => _now;

    /// <inheritdoc />
    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone(
            "test",
            TimeSpan.FromHours(offsetHours),
            "test",
            "test"
        );
}

/// <summary>The household's day, the public address and date formatting, without a database.</summary>
public sealed class HouseholdDayRuleTests
{
    // Already 2 March in UTC, still the evening of 1 March five hours west.
    private static readonly HouseholdTestClock Evening = new("2030-03-02T02:00:00Z", -5);

    /// <summary>Today and the date of an instant follow the clock's zone, not UTC.</summary>
    [Fact]
    public void Today_is_the_date_in_the_clocks_own_zone()
    {
        Assert.Equal(new DateOnly(2030, 3, 1), Evening.Today());
        Assert.Equal(
            new DateOnly(2030, 3, 2),
            new HouseholdTestClock("2030-03-01T22:00:00Z", 5).Today()
        );
        Assert.Equal(
            new DateOnly(2030, 3, 1),
            Evening.DateOf(new DateTimeOffset(2030, 3, 2, 4, 59, 0, TimeSpan.Zero))
        );
    }

    /// <summary>A recording's expiry date must be after the household's day.</summary>
    [Fact]
    public async Task A_recording_cannot_expire_on_the_households_current_day()
    {
        var service = new CallRecordingService(
            null!,
            "",
            new DocumentFiles(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            clock: new HouseholdTestClock("2030-03-01T22:00:00Z", 5)
        );

        var error = await Assert.ThrowsAsync<ToolException>(() =>
            service.ImportAsync(
                new RecordingImport(
                    null,
                    "call.wav",
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    new DateOnly(2030, 3, 2)
                )
            )
        );

        Assert.Contains("is not in the future", error.Message);
    }

    /// <summary>A credit report's age is counted in household days and the reminder is due at 90.</summary>
    [Fact]
    public void A_credit_report_is_due_for_refresh_on_its_90th_household_day()
    {
        // 90 days before the household's 1 March, which is 91 before the UTC date.
        var report = new DateOnly(2029, 12, 1);

        Assert.Equal(90, CreditReportFreshness.AgeDays(report, Evening));
        Assert.True(Due(report));
        Assert.False(Due(report.AddDays(1)));

        static bool Due(DateOnly date) =>
            JsonSerializer
                .SerializeToElement(CreditReportFreshness.ReminderFor(date, Evening))
                .GetProperty("due")
                .GetBoolean();
    }

    /// <summary>Development, or an unnamed environment, falls back to the loopback address.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Development")]
    public void A_missing_public_address_is_loopback_only_for_development(string? environment) =>
        Assert.Equal(GatewayAddress.Local, GatewayAddress.PublicUrl(Config(environment)));

    /// <summary>Elsewhere a missing address fails with an error naming the setting and environment.</summary>
    [Fact]
    public void A_missing_public_address_outside_development_names_the_setting()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            GatewayAddress.PublicUrl(Config("Production"))
        );

        Assert.Contains("Gateway:PublicUrl is not set", error.Message);
        Assert.Contains("Production", error.Message);
    }

    /// <summary>Exported FHIR dates use the Gregorian calendar whatever the host's culture.</summary>
    [Fact]
    public void Exported_pet_dates_ignore_the_hosts_calendar()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            // The Thai culture counts years from the Buddhist era.
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");
            var subject = new DataSubject { Kind = DataSubjectKind.Pet, DisplayName = "Pet" };
            var bundle = Assert.IsType<Bundle>(
                FhirR4.Parse(
                    PetFhirExporter.Export(
                        new Pet
                        {
                            SubjectId = subject.Id,
                            Subject = subject,
                            Species = "Dog",
                            BirthDate = new DateOnly(2020, 1, 1),
                        },
                        [],
                        [],
                        [],
                        [],
                        []
                    )
                )
            );

            var patient = Assert.Single(bundle.Entry.Select(e => e.Resource).OfType<Patient>());
            Assert.Equal("2020-01-01", patient.BirthDate);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static IConfiguration Config(string? environment) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?> { ["environment"] = environment }
            )
            .Build();
}

/// <summary>Date rules at the day boundary, against a real database with synthetic records.</summary>
public sealed class HouseholdDayTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly HouseholdTestClock Evening = new("2030-03-02T02:00:00Z", -5);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    /// <summary>A one-day guardianship is in effect, and a new one starts, on the household's day.</summary>
    [DbFact]
    public async Task A_guardianship_starts_and_ends_on_the_households_day()
    {
        var guardian = fx.NewPerson("Guardian");
        var child = fx.NewPerson("Child");
        var ward = fx.NewPerson("Kid");
        await using var core = fx.Core();
        core.Guardianships.Add(
            new Guardianship
            {
                GuardianId = guardian.Id,
                ChildId = child.Id,
                StartsOn = new DateOnly(2030, 3, 1),
                EndsOn = new DateOnly(2030, 3, 1),
            }
        );
        await core.SaveChangesAsync();
        await new HouseholdPeople(core, Evening).AddGuardianAsync(guardian.Name, ward.Name);

        Assert.True(
            await HouseholdAccess
                .ActiveGuardianships(core, Evening)
                .AnyAsync(g => g.ChildId == child.Id)
        );
        Assert.Equal(
            Sailfold.Lens.Finance.Services.Reach.All,
            await Sailfold.Lens.Finance.Services.AccessService.ReachAsync(
                core,
                guardian.Id,
                child.Id,
                Evening
            )
        );
        var added = await core.Guardianships.SingleAsync(g => g.ChildId == ward.Id);
        Assert.Equal(new DateOnly(2030, 3, 1), added.StartsOn);
    }

    /// <summary>The odometer's one-day allowance for future dates counts from the household's day.</summary>
    [DbFact]
    public async Task A_reading_more_than_a_day_after_the_households_day_is_refused()
    {
        var owner = fx.NewPerson("Drv");
        using var _ = DbFixture.As(owner.Login);
        var write = ActivatorUtilities.CreateInstance<VehicleWriteTools>(
            fx.Services!,
            new DocumentFiles(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            Evening
        );
        var vehicle = Parse(await write.AddAsync("Synthetic wagon"))
            .GetProperty("vehicleId")
            .GetString()!;

        // A reading may be dated one day ahead; 3 March is two days after the household's day,
        // though only one after the UTC date.
        await write.RecordOdometerAsync(vehicle, 1000, "2030-03-02");
        var error = await Assert.ThrowsAsync<McpException>(() =>
            write.RecordOdometerAsync(vehicle, 1100, "2030-03-03")
        );
        Assert.Contains("in the future", error.Message);
    }

    /// <summary>The Finance tools age a credit report by the injected clock's household day.</summary>
    [DbFact]
    public async Task Finance_tools_age_a_credit_report_by_the_households_day()
    {
        var owner = fx.NewPerson("Credit");
        using var _ = DbFixture.As(owner.Login);
        await using (var finance = fx.Finance())
        {
            finance.CreditReports.Add(
                new CreditReport
                {
                    SubjectId = owner.Id,
                    Bureau = "Equifax",
                    ReportDate = new DateOnly(2029, 12, 1),
                    PageCount = 1,
                    ContentHash = Guid.NewGuid().ToString("N").PadRight(64, '0'),
                    ExtractedPages = JsonSerializer.Serialize(new[] { "Synthetic report text" }),
                }
            );
            await finance.SaveChangesAsync();
        }
        var reports = ActivatorUtilities.CreateInstance<FinanceTools>(fx.Services!, Evening);
        var liabilities = ActivatorUtilities.CreateInstance<LiabilityTools>(fx.Services!, Evening);

        foreach (
            var json in new[]
            {
                await reports.ListCreditReports("me"),
                await liabilities.ListAsync("me"),
            }
        )
            Assert.Equal(90, Parse(json).GetProperty("reminder").GetProperty("ageDays").GetInt32());
    }

    /// <summary>A screen time query with no end date ends on the household's day.</summary>
    [DbFact]
    public async Task Screen_time_defaults_to_the_households_day()
    {
        var owner = fx.NewPerson("Usage");
        using var _ = DbFixture.As(owner.Login);
        var tools = ActivatorUtilities.CreateInstance<WellnessTools>(fx.Services!, Evening);

        var result = Parse(await tools.GetScreenTime());

        Assert.Equal("2030-03-01", result.GetProperty("to").GetString());
    }

    /// <summary>A pet vaccine becomes overdue the household day after it is due.</summary>
    [DbFact]
    public async Task A_vaccine_due_on_the_households_day_is_not_yet_overdue()
    {
        var subject = new DataSubject
        {
            Kind = DataSubjectKind.Pet,
            DisplayName = $"Synthetic household pet {Guid.NewGuid().ToString("N")[..8]}",
        };
        await using (var core = fx.Core())
        {
            core.DataSubjects.Add(subject);
            await core.SaveChangesAsync();
        }
        await using (var pets = fx.Pets())
        {
            pets.Pets.Add(new Pet { SubjectId = subject.Id, Species = "Cat" });
            pets.Vaccinations.Add(
                new Vaccination
                {
                    PetId = subject.Id,
                    Vaccine = "Test vaccine",
                    AdministeredOn = new DateOnly(2029, 3, 1),
                    NextDueOn = new DateOnly(2030, 3, 1),
                }
            );
            await pets.SaveChangesAsync();
        }

        async Task<string?> StatusAsync(TimeProvider clock)
        {
            var tools = ActivatorUtilities.CreateInstance<PetsTools>(fx.Services!, clock);
            var rows = JsonDocument.Parse(await tools.GetUpcomingDue()).RootElement;
            return rows[0].GetProperty("status").GetString();
        }

        var today = await StatusAsync(Evening);
        var tomorrow = await StatusAsync(new HouseholdTestClock("2030-03-02T12:00:00Z", -5));

        Assert.NotEqual("overdue", today);
        Assert.Equal("overdue", tomorrow);
    }

    /// <summary>Health reminders and lab orders are late only once the household's day passes the due date.</summary>
    [DbFact]
    public async Task Health_reminders_and_lab_orders_are_late_only_after_the_households_day()
    {
        var owner = fx.NewPerson("SyntheticOrder");
        using var _ = DbFixture.As(owner.Login);
        var onTheDay = ActivatorUtilities.CreateInstance<HealthTools>(fx.Services!, Evening);
        var dayAfter = ActivatorUtilities.CreateInstance<HealthTools>(
            fx.Services!,
            new HouseholdTestClock("2030-03-02T12:00:00Z", -5)
        );
        await onTheDay.AddSelfReportedHealthFact(
            """{"resourceType":"ServiceRequest","status":"active","occurrenceDateTime":"2030-03-01","code":{"text":"Synthetic due panel"}}"""
        );

        async Task<(string?, bool)> StateAsync(HealthTools tools)
        {
            var reminder = Assert.Single(
                Parse(await tools.GetHealthReminders("me")).EnumerateArray()
            );
            var order = Assert.Single(
                Parse(await tools.GetLabOrders()).GetProperty("orders").EnumerateArray()
            );
            return (
                reminder.GetProperty("status").GetString(),
                order.GetProperty("needsFollowUp").GetBoolean()
            );
        }

        Assert.Equal(("upcoming", false), await StateAsync(onTheDay));
        Assert.Equal(("overdue", true), await StateAsync(dayAfter));
    }
}
