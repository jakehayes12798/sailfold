using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Data;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Vehicles.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>The protected-field codec that stores VINs.</summary>
public sealed class ProtectedFieldTests
{
    private const string Vin = "1HGCM82633A004352";

    /// <summary>A sealed value opens only with the same key and record, and holds no plaintext.</summary>
    [Fact]
    public void A_sealed_field_opens_only_for_its_record_and_key()
    {
        var files = new DocumentFiles(RandomNumberGenerator.GetBytes(32));
        var id = Guid.NewGuid();

        var stored = files.SealField(Vin, id);

        Assert.DoesNotContain(Vin, Encoding.Latin1.GetString(stored));
        Assert.Equal(Vin, files.OpenField(stored, id));
        Assert.Throws<DocumentFileException>(() => files.OpenField(stored, Guid.NewGuid()));
        Assert.Throws<DocumentFileException>(() =>
            new DocumentFiles(RandomNumberGenerator.GetBytes(32)).OpenField(stored, id)
        );
    }

    /// <summary>Without a key nothing is sealed, and the message does not repeat the value.</summary>
    [Fact]
    public void Without_a_key_nothing_is_sealed()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new DocumentFiles().SealField(Vin, Guid.NewGuid())
        );
        Assert.Contains("EncryptionKeySecretId", error.Message);
        Assert.DoesNotContain(Vin, error.Message);
    }
}

/// <summary>Vehicle tools against a scratch database: history, corrections, due dates and access.</summary>
public sealed class VehicleTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Vin = "1HGCM82633A004352";

    private static readonly DocumentFiles Files = new(RandomNumberGenerator.GetBytes(32));

    private VehicleWriteTools Write(DocumentFiles? files = null) =>
        ActivatorUtilities.CreateInstance<VehicleWriteTools>(fx.Services!, files ?? Files);

    private VehicleReadTools Read() =>
        ActivatorUtilities.CreateInstance<VehicleReadTools>(fx.Services!, Files);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static string Day(int offset) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(offset).ToString("yyyy-MM-dd");

    private async Task<string> NewVehicle(string name = "Synthetic wagon") =>
        Parse(await Write().AddAsync(name)).GetProperty("vehicleId").GetString()!;

    private VehiclesDbContext Db() =>
        fx.Get<IDbContextFactory<VehiclesDbContext>>().CreateDbContext();

    /// <summary>Adding the same vehicle name again, differently cased, adds nothing; two vehicles are kept apart.</summary>
    [DbFact]
    public async Task Vehicles_are_listed_per_owner_and_not_duplicated()
    {
        var owner = fx.NewPerson("Own");
        using var _ = DbFixture.As(owner.Login);

        var first = await NewVehicle("Blue Truck");
        var again = Parse(await Write().AddAsync("blue  truck"));
        await NewVehicle("Red Van");

        Assert.False(again.GetProperty("added").GetBoolean());
        Assert.Equal(first, again.GetProperty("vehicleId").GetString());
        var listed = Parse(await Read().ListAsync()).GetProperty("vehicles");
        Assert.Equal(2, listed.GetArrayLength());
    }

    /// <summary>A correction keeps the original, and the corrected value becomes current.</summary>
    [DbFact]
    public async Task Odometer_corrections_keep_history_and_reject_contradictions()
    {
        var owner = fx.NewPerson("Odo");
        using var _ = DbFixture.As(owner.Login);
        var vehicle = await NewVehicle();
        await Write().RecordOdometerAsync(vehicle, 1000, Day(-20));
        var wrong = Parse(await Write().RecordOdometerAsync(vehicle, 90000, Day(-10)))
            .GetProperty("readingId")
            .GetGuid();

        var repeat = Parse(await Write().RecordOdometerAsync(vehicle, 1000, Day(-20)));
        Assert.False(repeat.GetProperty("added").GetBoolean());
        var lower = await Assert.ThrowsAsync<McpException>(() =>
            Write().RecordOdometerAsync(vehicle, 1500, Day(-1))
        );
        Assert.Contains("correct_vehicle_odometer", lower.Message);

        await Write().CorrectOdometerAsync(vehicle, wrong, 1200, "Typed an extra digit");
        await Assert.ThrowsAsync<McpException>(() =>
            Write().CorrectOdometerAsync(vehicle, wrong, 1300, "Again")
        );
        await Write().RecordOdometerAsync(vehicle, 1500, Day(-1));

        var history = Parse(await Read().HistoryAsync(vehicle)).GetProperty("odometer");
        Assert.Equal(4, history.GetArrayLength());
        Assert.Single(history.EnumerateArray(), r =>
            r.GetProperty("corrected").GetBoolean() && r.GetProperty("value").GetInt32() == 90000
        );
    }

    /// <summary>A repeated import adds nothing, fills blanks and reports, without applying, different values.</summary>
    [DbFact]
    public async Task Repeated_service_imports_do_not_duplicate_or_overwrite()
    {
        var owner = fx.NewPerson("Svc");
        using var _ = DbFixture.As(owner.Login);
        var vehicle = await NewVehicle();
        var day = Day(-30);
        await Write().RecordServiceAsync(vehicle, "oil_change", "Oil change", day, cost: 40m);

        var again = Parse(
            await Write()
                .RecordServiceAsync(
                    vehicle,
                    "oil_change",
                    "OIL CHANGE.",
                    day,
                    odometer: 5000,
                    cost: 45m,
                    source: "document"
                )
        );

        Assert.False(again.GetProperty("added").GetBoolean());
        Assert.Equal("odometer", again.GetProperty("filled")[0].GetString());
        Assert.Equal("cost", again.GetProperty("differs")[0].GetString());
        var history = Parse(await Read().HistoryAsync(vehicle));
        Assert.Equal(1, history.GetProperty("services").GetArrayLength());
        Assert.Equal(40m, history.GetProperty("costs")[0].GetProperty("total").GetDecimal());
    }

    /// <summary>Renewals and schedules are overdue or due soon by date or distance, with their basis; closing clears them.</summary>
    [DbFact]
    public async Task Due_items_cover_dates_distance_basis_and_supersession()
    {
        var owner = fx.NewPerson("Due");
        using var _ = DbFixture.As(owner.Login);
        var vehicle = await NewVehicle();
        var lapsed = Parse(await Write().AddRenewalAsync(vehicle, "registration", Day(-1)))
            .GetProperty("renewalId")
            .GetGuid();
        await Write().AddRenewalAsync(vehicle, "insurance", Day(10));
        await Write().AddRenewalAsync(vehicle, "warranty", Day(400));
        await Write()
            .RecordServiceAsync(
                vehicle,
                "oil_change",
                "Oil change",
                Day(-90),
                odometer: 10000,
                nextDueOdometer: 15000,
                nextDueBasis: "manufacturer"
            );
        await Write().RecordOdometerAsync(vehicle, 14800, Day(-2));

        var items = await Items();
        Assert.Equal(
            [
                "insurance:due_soon:manual",
                "oil_change:due_soon:manufacturer",
                "registration:overdue:manual",
            ],
            items.Order(StringComparer.Ordinal).ToArray()
        );

        await Write().CloseRenewalAsync(vehicle, lapsed, "completed");
        await Write()
            .RecordServiceAsync(
                vehicle,
                "oil_change",
                "Full synthetic oil",
                Day(-1),
                odometer: 14900
            );
        Assert.Equal(["insurance:due_soon:manual"], await Items());

        async Task<string[]> Items() =>
            Parse(await Read().DueAsync(vehicle))
                .GetProperty("vehicles")[0]
                .GetProperty("items")
                .EnumerateArray()
                .Select(i =>
                    $"{i.GetProperty("name").GetString()}:{i.GetProperty("status").GetString()}:{i.GetProperty("basis").GetString()}"
                )
                .ToArray();
    }

    /// <summary>Unrelated jobs that share a category keep their own schedules; the same job again replaces its own.</summary>
    [DbFact]
    public async Task A_different_job_in_the_same_category_keeps_the_earlier_reminder()
    {
        var owner = fx.NewPerson("Cat");
        using var _ = DbFixture.As(owner.Login);

        foreach (var category in new[] { "filter", "fluid", "brakes" })
        {
            var vehicle = await NewVehicle($"Synthetic {category} car");
            await Write()
                .RecordServiceAsync(
                    vehicle,
                    category,
                    "First job",
                    Day(-90),
                    odometer: 10000,
                    nextDueOdometer: 15000
                );
            await Write()
                .RecordServiceAsync(vehicle, category, "Second job", Day(-10), odometer: 16000);
            Assert.Equal((category, 1), (category, await Overdue(vehicle)));

            await Write()
                .RecordServiceAsync(vehicle, category, "FIRST JOB.", Day(-1), odometer: 16100);
            Assert.Equal((category, 0), (category, await Overdue(vehicle)));
        }

        async Task<int> Overdue(string vehicle) =>
            Parse(await Read().DueAsync(vehicle))
                .GetProperty("vehicles")[0]
                .GetProperty("items")
                .GetArrayLength();
    }

    /// <summary>Correcting a reading keeps its confidence unless a new one is given.</summary>
    [DbFact]
    public async Task A_correction_does_not_turn_an_estimate_into_an_exact_reading()
    {
        var owner = fx.NewPerson("Est");
        using var _ = DbFixture.As(owner.Login);
        var vehicle = await NewVehicle();
        var estimate = Parse(
                await Write().RecordOdometerAsync(vehicle, 1000, Day(-5), confidence: "estimated")
            )
            .GetProperty("readingId")
            .GetGuid();

        var corrected = Parse(
                await Write().CorrectOdometerAsync(vehicle, estimate, 1100, "Better guess")
            )
            .GetProperty("readingId")
            .GetGuid();
        Assert.Equal("estimated", await Confidence(corrected));

        var read = Parse(
                await Write()
                    .CorrectOdometerAsync(
                        vehicle,
                        corrected,
                        1150,
                        "Read the dash",
                        confidence: "exact"
                    )
            )
            .GetProperty("readingId")
            .GetGuid();
        Assert.Equal("exact", await Confidence(read));

        async Task<string> Confidence(Guid id)
        {
            await using var db = Db();
            return (await db.OdometerReadings.SingleAsync(r => r.Id == id)).Confidence;
        }
    }

    /// <summary>A stranger sees nothing and is logged; a driver reads and records but cannot manage or see the VIN.</summary>
    [DbFact]
    public async Task Access_follows_owner_drivers_and_logs_refusals()
    {
        var owner = fx.NewPerson("Acc");
        var driver = fx.NewPerson("Drv");
        var stranger = fx.NewPerson("Str");
        string vehicle;
        Guid ownersService;
        using (DbFixture.As(owner.Login))
        {
            vehicle = await NewVehicle("Family car");
            await Write().SetVinAsync(vehicle, Vin);
            ownersService = Parse(
                    await Write().RecordServiceAsync(vehicle, "brakes", "Pads", Day(-5))
                )
                .GetProperty("serviceId")
                .GetGuid();
        }
        using (DbFixture.As(stranger.Login))
        {
            Assert.Equal(
                0,
                Parse(await Read().ListAsync()).GetProperty("vehicles").GetArrayLength()
            );
            var denied = await Assert.ThrowsAsync<McpException>(() => Read().HistoryAsync(vehicle));
            Assert.DoesNotContain("Family car", denied.Message);
            await Assert.ThrowsAsync<McpException>(() => Read().HistoryAsync("Family car"));
        }
        using (DbFixture.As(owner.Login))
            await Write().AddDriverAsync(vehicle, driver.Name);
        using (DbFixture.As(driver.Login))
        {
            await Read().HistoryAsync(vehicle);
            await Write().RecordOdometerAsync(vehicle, 100, Day(0));
            var repeat = Parse(
                await Write()
                    .RecordServiceAsync(vehicle, "brakes", "pads", Day(-5), vendor: "Someone")
            );
            Assert.False(repeat.GetProperty("added").GetBoolean());
            Assert.False(repeat.TryGetProperty("filled", out _));
            await Assert.ThrowsAsync<McpException>(() => Read().VinAsync(vehicle));
            await Assert.ThrowsAsync<McpException>(() =>
                Write().AddDriverAsync(vehicle, stranger.Name)
            );
            await Assert.ThrowsAsync<McpException>(() =>
                Write().VoidServiceAsync(vehicle, ownersService, "no")
            );
            await Assert.ThrowsAsync<McpException>(() =>
                Write().AddRenewalAsync(vehicle, "inspection", Day(5))
            );
        }
        using (DbFixture.As(owner.Login))
            await Write().RemoveDriverAsync(vehicle, driver.Name);
        using (DbFixture.As(driver.Login))
            await Assert.ThrowsAsync<McpException>(() => Read().HistoryAsync(vehicle));

        await using var core = fx.Core();
        var log = await core
            .AccessLog.Where(a => a.Domain == "vehicles" && a.SubjectId == owner.Id)
            .ToListAsync();
        Assert.Contains(log, a => a.CallerPersonId == stranger.Id && a.Outcome == "denied");
        Assert.Contains(log, a => a.CallerPersonId == driver.Id && a.Outcome == "allowed");
    }

    /// <summary>A guardian manages a child's vehicle; another adult cannot add one for someone else.</summary>
    [DbFact]
    public async Task Only_a_guardian_may_add_and_manage_for_another_person()
    {
        var parent = fx.NewPerson("Par");
        var child = fx.NewPerson("Kid");
        var other = fx.NewPerson("Oth");
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    HouseholdId = fx.HouseholdId,
                    GuardianId = parent.Id,
                    ChildId = child.Id,
                    StartsOn = new DateOnly(2000, 1, 1),
                }
            );
            await core.SaveChangesAsync();
        }
        using (DbFixture.As(other.Login))
            await Assert.ThrowsAsync<McpException>(() => Write().AddAsync("Scooter", child.Name));
        using (DbFixture.As(parent.Login))
        {
            var id = Parse(await Write().AddAsync("Scooter", child.Name))
                .GetProperty("vehicleId")
                .GetString()!;
            await Write().AddRenewalAsync(id, "registration", Day(3));
        }
    }

    /// <summary>The VIN is stored only encrypted, shown only on request, and never echoed by a rejection.</summary>
    [DbFact]
    public async Task The_vin_is_protected_in_storage_and_messages()
    {
        var owner = fx.NewPerson("Vin");
        using var _ = DbFixture.As(owner.Login);
        var vehicle = await NewVehicle();

        var noKey = await Assert.ThrowsAsync<McpException>(() =>
            Write(new DocumentFiles()).SetVinAsync(vehicle, Vin)
        );
        var invalid = await Assert.ThrowsAsync<McpException>(() =>
            Write().SetVinAsync(vehicle, Vin[..16] + "-X")
        );
        var inText = await Assert.ThrowsAsync<McpException>(() =>
            Write().RecordServiceAsync(vehicle, "repair", "Work on " + Vin, Day(-1))
        );
        Assert.All([noKey, invalid, inText], e => Assert.DoesNotContain(Vin[..11], e.Message));

        Assert.DoesNotContain(Vin, await Write().SetVinAsync(vehicle, Vin.ToLowerInvariant()));
        Assert.DoesNotContain(Vin, await Read().ListAsync());
        Assert.DoesNotContain(Vin, await Read().HistoryAsync(vehicle));
        await using (var db = Db())
        {
            var stored = (
                await db.Vehicles.SingleAsync(v => v.Id == Guid.Parse(vehicle))
            ).ProtectedVin!;
            Assert.DoesNotContain(Vin, Encoding.Latin1.GetString(stored));
        }
        Assert.Equal(Vin, Parse(await Read().VinAsync(vehicle)).GetProperty("vin").GetString());
    }
}
