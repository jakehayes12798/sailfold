using System.Globalization;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Bills.Models;
using Sailfold.Lens.Bills.Services;
using Sailfold.Lens.Bills.Tools;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// Runs tool calls for questions that span Lenses against synthetic data, as a member
/// with Finance data and as a member without Finance access. These call the tool methods directly: which tools an
/// assistant chooses, and how it joins their results, is not exercised here.
/// </summary>
public class CrossDomainQuestionTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const decimal VetCharge = 4187.43m;
    private const decimal DoctorCharge = 3912.77m;
    private const decimal Balance = 8765.19m;
    private const decimal Available = 8654.18m;
    private const decimal VisitCost = 175.25m;
    private const decimal BillAmount = 64.31m;

    /// <summary>Every figure that only Finance holds: both charges, their total and both balances.</summary>
    private static readonly string[] FinanceFigures =
    [
        "4187.43",
        "3912.77",
        "8100.2",
        "8765.19",
        "8654.18",
    ];

    private FinanceTools Finance => fx.Get<FinanceTools>();
    private PetsTools Pets => fx.Get<PetsTools>();
    private HealthTools Health => fx.Get<HealthTools>();

    private static string Iso(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>The synthetic household slice that every question in the catalogue reads.</summary>
    private sealed record Scenario(
        (Guid Id, string Login, string Name) Owner,
        (Guid Id, string Login, string Name) Other,
        string Pet,
        string Clinic,
        string Doctor,
        string Bank,
        DateOnly Charged
    );

    /// <summary>
    /// The owner has a bank account, a pet with a vet visit and medication, and health records. The other member has no
    /// Finance access, but does have an ordinary Health share from the owner, so a Health grant is shown not to open
    /// Finance.
    /// </summary>
    private async Task<Scenario> Arrange()
    {
        var owner = fx.NewPerson("Owner");
        var other = fx.NewPerson("Other");
        var tag = Guid.NewGuid().ToString("N")[..10];
        var scenario = new Scenario(
            owner,
            other,
            "Cat-" + tag,
            "Synthetic Vet " + tag,
            "Synthetic Clinic " + tag,
            "Synthetic Bank " + tag,
            Today.AddDays(-10)
        );
        await ArrangeFinance(scenario, tag);
        await ArrangeHealth(scenario, tag);
        using (DbFixture.As(owner.Login))
        {
            await Pets.AddPet(scenario.Pet, "Cat");
            await Pets.AddPetClinic(scenario.Clinic, $"https://portal.example/{tag}");
            await Pets.RecordVisit(
                scenario.Pet,
                Iso(scenario.Charged),
                clinic: scenario.Clinic,
                reason: "Synthetic check-up",
                cost: VisitCost
            );
            await Pets.RecordMedication(
                scenario.Pet,
                "Synthetic pet medicine " + tag,
                startedOn: Iso(scenario.Charged),
                nextDueOn: Iso(Today.AddDays(14))
            );
            await Health.ShareHealthData(other.Name);
        }
        return scenario;
    }

    private async Task ArrangeFinance(Scenario s, string tag)
    {
        var secretId = await fx.Get<FakeTokenStore>().CreateAsync("t", "access-token", default);
        var item = new PlaidItem
        {
            HouseholdId = fx.HouseholdId,
            SubjectId = s.Owner.Id,
            ItemId = "item-" + tag,
            AccessTokenSecretId = secretId,
            InstitutionName = s.Bank,
        };
        await using (var db = fx.Finance())
        {
            db.PlaidItems.Add(item);
            await db.SaveChangesAsync();
        }

        var account = "acc-" + tag;
        SourceTransaction Charge(string id, decimal amount, string merchant, string detail) =>
            new(
                id + tag,
                account,
                amount,
                "USD",
                s.Charged,
                null,
                merchant,
                merchant,
                "MEDICAL",
                detail,
                false
            );
        await fx.Get<FinanceIngestor>()
            .RunAsync(
                item.HouseholdId,
                item.SubjectId,
                item.Id,
                new SyncPage(
                    [
                        Charge("vet-", VetCharge, s.Clinic, "MEDICAL_VETERINARY_SERVICES"),
                        Charge("doctor-", DoctorCharge, s.Doctor, "MEDICAL_PRIMARY_CARE"),
                    ],
                    [],
                    [],
                    "cursor-1",
                    false
                ),
                [
                    new SourceAccount(
                        account,
                        "Synthetic checking",
                        null,
                        "0000",
                        "depository",
                        "checking",
                        Balance,
                        Available,
                        "USD"
                    ),
                ],
                "test",
                default
            );
    }

    private async Task ArrangeHealth(Scenario s, string tag)
    {
        var provider = fx.NewHealthProvider(s.Doctor);
        await using (var db = fx.Health())
        {
            db.Providers.Add(provider);
            await db.SaveChangesAsync();
        }

        object Entry(object resource) => new { resource };
        var bundle = JsonSerializer.Serialize(
            new
            {
                resourceType = "Bundle",
                type = "collection",
                entry = new[]
                {
                    Entry(
                        new
                        {
                            resourceType = "Appointment",
                            id = "appt-" + tag,
                            status = "booked",
                            serviceType = new[] { new { text = "Synthetic follow-up" } },
                            start = Iso(Today.AddDays(20)) + "T15:00:00Z",
                        }
                    ),
                    Entry(
                        new
                        {
                            resourceType = "Encounter",
                            id = "enc-" + tag,
                            status = "finished",
                            type = new[] { new { text = "Synthetic office visit" } },
                            period = new { start = Iso(s.Charged) },
                        }
                    ),
                    Entry(
                        new
                        {
                            resourceType = "MedicationRequest",
                            id = "med-" + tag,
                            status = "active",
                            intent = "order",
                            medicationCodeableConcept = new { text = "Synthetic tablet " + tag },
                            authoredOn = Iso(s.Charged),
                        }
                    ),
                },
            }
        );
        var file = "cross-domain-" + tag + ".json";
        File.WriteAllText(Path.Combine(fx.DocumentRoot, "Pending", file), bundle);
        await fx.Get<HealthImporter>()
            .ImportAsync(fx.HouseholdId, s.Owner.Id, provider, "standard", file, null);
    }

    /// <summary>Runs a tool and returns what the caller would read: the result, or the refusal message.</summary>
    private static async Task<string> Read(Func<Task<string>> tool)
    {
        try
        {
            return await tool();
        }
        catch (McpException e)
        {
            return e.Message;
        }
    }

    /// <summary>Every Finance read that a catalogue question uses, asked about the owner and about the caller.</summary>
    private async Task<List<string>> EveryFinanceAnswer(Scenario s)
    {
        var liabilities = ActivatorUtilities.CreateInstance<LiabilityTools>(fx.Services!);
        var month = s.Charged.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var answers = new List<string> { await Read(() => Finance.ListFinanceShares()) };
        foreach (var person in new[] { s.Owner.Name, s.Owner.Id.ToString(), "me" })
        {
            answers.Add(await Read(() => Finance.ListFinanceAccounts(person)));
            answers.Add(await Read(() => Finance.GetAccountBalances(person)));
            answers.Add(await Read(() => Finance.GetTransactions(person, text: s.Clinic)));
            answers.Add(await Read(() => Finance.GetTransactions(person, text: s.Doctor)));
            answers.Add(await Read(() => Finance.GetTransactions(person)));
            answers.Add(await Read(() => Finance.GetSpendingSummary(month, person: person)));
            answers.Add(await Read(() => liabilities.ListAsync(person)));
        }
        return answers;
    }

    private static void AssertNoFinance(Scenario s, IEnumerable<string> answers)
    {
        foreach (var answer in answers)
        {
            Assert.All(FinanceFigures, figure => Assert.DoesNotContain(figure, answer));
            Assert.DoesNotContain(s.Bank, answer);
        }
    }

    /// <summary>Question 1 and 2: what a pet's vet care cost, and whether charges and visits line up.</summary>
    [DbFact]
    public async Task Vet_spending_against_pet_visits()
    {
        var s = await Arrange();

        using (DbFixture.As(s.Owner.Login))
        {
            Assert.Contains("175.25", await Pets.GetPetRecord(s.Pet));
            Assert.Contains(s.Clinic, await Pets.ListPetClinics());
            var charges = await Finance.GetTransactions(text: s.Clinic);
            Assert.Contains("4187.43", charges);
            Assert.Contains("MEDICAL_VETERINARY_SERVICES", charges);
            Assert.DoesNotContain("3912.77", charges);
            // The summary groups by primary category only, so it cannot separate veterinary care from other medical spending.
            var summary = await Finance.GetSpendingSummary(
                s.Charged.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            );
            Assert.Contains("8100.2", summary);
            Assert.DoesNotContain("VETERINARY", summary);
        }

        using (DbFixture.As(s.Other.Login))
        {
            // Pets records belong to the household, so the recorded visit cost is visible; bank figures are not.
            var record = await Pets.GetPetRecord(s.Pet);
            Assert.Contains("175.25", record);
            AssertNoFinance(s, [record, await Pets.ListPetClinics()]);
            AssertNoFinance(s, await EveryFinanceAnswer(s));
        }
    }

    /// <summary>Questions 3 and 4: medication and vaccine dates against the money available.</summary>
    [DbFact]
    public async Task Refills_against_money_available()
    {
        var s = await Arrange();
        var due = Iso(Today.AddDays(14));

        using (DbFixture.As(s.Owner.Login))
        {
            Assert.Contains("Synthetic pet medicine", await Pets.GetUpcomingDue(60));
            using var records = JsonDocument.Parse(
                await Health.SearchHealthRecords("me", "MedicationRequest")
            );
            var medication = records.RootElement.GetProperty("records")[0].GetProperty("id");
            await Health.SetHealthReminderDueDate(medication.GetString()!, due);
            Assert.Contains(due, await Health.GetHealthReminders("me", 60));
            var balances = await Finance.GetAccountBalances();
            Assert.Contains("8765.19", balances);
            Assert.Contains("8654.18", balances);
        }

        using (DbFixture.As(s.Other.Login))
        {
            var pets = await Pets.GetUpcomingDue(60);
            var health = await Health.GetHealthReminders(s.Owner.Name, 60);
            Assert.Contains("Synthetic pet medicine", pets);
            Assert.Contains(due, health);
            AssertNoFinance(s, [pets, health]);
            AssertNoFinance(s, await EveryFinanceAnswer(s));
        }
    }

    /// <summary>Questions 5 and 6: health appointments and visits against bills and card charges.</summary>
    [DbFact]
    public async Task Health_appointments_and_visits_against_bills_and_charges()
    {
        var s = await Arrange();
        await using var dataSource = NpgsqlDataSource.Create(fx.ConnectionString!);
        var history = new BillHistory(dataSource);
        await history.MigrateAsync();
        var utility = "Synthetic utility " + Guid.NewGuid().ToString("N")[..10];
        await history.ApplyAsync(
            utility,
            new BillReport
            {
                Name = utility,
                AmountDue = BillAmount,
                DueDate = Today.AddDays(12).ToDateTime(TimeOnly.MinValue),
                Success = true,
                FetchedAt = DateTime.UtcNow,
            }
        );
        var bills = new BillHistoryTools(history, new HostBillHistoryAccess());

        using (DbFixture.As(s.Owner.Login))
        {
            Assert.Contains(
                "Synthetic follow-up",
                await Health.SearchHealthRecords("me", "Appointment", from: Iso(Today))
            );
            Assert.Contains(
                "Synthetic office visit",
                await Health.SearchHealthRecords("me", "Encounter")
            );
            Assert.Contains("3912.77", await Finance.GetTransactions(text: s.Doctor));
            Assert.Contains(utility, await bills.ListBillHistoryAsync(250));
        }

        using (DbFixture.As(s.Other.Login))
        {
            var appointments = await Health.SearchHealthRecords(
                s.Owner.Name,
                "Appointment",
                from: Iso(Today)
            );
            var visits = await Health.SearchHealthRecords(s.Owner.Name, "Encounter");
            Assert.Contains("Synthetic follow-up", appointments);
            Assert.Contains("Synthetic office visit", visits);
            // Bills are household-wide and have no per-person rule; they hold no Finance Lens figure.
            var stored = await bills.ListBillHistoryAsync(250);
            Assert.Contains(utility, stored);
            AssertNoFinance(s, [appointments, visits, stored]);
            AssertNoFinance(s, await EveryFinanceAnswer(s));
        }
    }

    /// <summary>
    /// A combined answer may use whatever the caller can already see: the same calls show the figures once the owner
    /// shares Finance, and stop showing them when the share is revoked.
    /// </summary>
    [DbFact]
    public async Task A_finance_share_is_what_opens_the_figures_and_revoking_it_closes_them()
    {
        var s = await Arrange();
        var grant = new AccessGrant
        {
            HouseholdId = fx.HouseholdId,
            SubjectId = s.Owner.Id,
            GranteeId = s.Other.Id,
            Domain = "finance",
            CreatedBy = s.Owner.Id,
        };
        await using var core = fx.Core();
        core.AccessGrants.Add(grant);
        await core.SaveChangesAsync();

        using (DbFixture.As(s.Other.Login))
        {
            Assert.Contains("4187.43", await Finance.GetTransactions(s.Owner.Name, text: s.Clinic));
            Assert.Contains("8765.19", await Finance.GetAccountBalances(s.Owner.Name));
        }

        grant.RevokedAt = DateTimeOffset.UtcNow;
        await core.SaveChangesAsync();

        using (DbFixture.As(s.Other.Login))
            AssertNoFinance(s, await EveryFinanceAnswer(s));
    }
}
