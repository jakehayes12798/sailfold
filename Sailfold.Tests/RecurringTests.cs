using Sailfold.Core;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>The recurring-charge detector on synthetic charges.</summary>
public class RecurringDetectorTests
{
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly DateOnly Start = new(2025, 1, 15);

    private static RecurringCharge Charge(
        DateOnly date,
        decimal amount,
        string merchant = "Example Stream"
    ) => new(Account, merchant, "USD", date, amount);

    private static List<RecurringCharge> Monthly(params decimal[] amounts) =>
        [.. amounts.Select((amount, i) => Charge(Start.AddMonths(i), amount))];

    private static RecurringPattern? Analyze(IEnumerable<RecurringCharge> charges) =>
        RecurringDetector.Analyze(Assert.Single(RecurringDetector.Group(charges)));

    /// <summary>Steady monthly charges are found with high confidence and an explanation.</summary>
    [Fact]
    public void Steady_monthly_charges_are_found_with_evidence()
    {
        var pattern = Analyze(Monthly(9.99m, 9.99m, 9.99m, 9.99m));

        Assert.NotNull(pattern);
        Assert.Equal("monthly", pattern.Cadence);
        Assert.Equal("high", pattern.Confidence);
        Assert.Empty(pattern.PriceChanges);
        Assert.Contains("4 charges", pattern.Evidence[0]);
    }

    /// <summary>Two yearly charges show an annual renewal; two monthly ones are not enough, and one charge never is.</summary>
    [Fact]
    public void Annual_needs_two_charges_and_monthly_needs_three()
    {
        var annual = Analyze([Charge(Start, 99m), Charge(Start.AddYears(1), 99m)]);

        Assert.Equal("annual", annual?.Cadence);
        Assert.Equal("low", annual?.Confidence);
        Assert.Null(Analyze(Monthly(9.99m, 9.99m)));
        Assert.Null(Analyze(Monthly(9.99m)));
    }

    /// <summary>A usage bill varies but recurs; no price change is claimed for it.</summary>
    [Fact]
    public void A_variable_monthly_bill_is_found_without_price_changes()
    {
        var pattern = Analyze(Monthly(80m, 95m, 70m, 102m, 88m));

        Assert.Equal("monthly", pattern?.Cadence);
        Assert.True(pattern!.AmountVaries);
        Assert.Empty(pattern.PriceChanges);
    }

    /// <summary>A price increase is reported with both amounts and the charges are left as observed.</summary>
    [Fact]
    public void A_price_increase_is_reported()
    {
        var pattern = Analyze(Monthly(10m, 10m, 10m, 12m, 12m));

        var change = Assert.Single(pattern!.PriceChanges);
        Assert.Equal((Start.AddMonths(3), 10m, 12m), (change.Date, change.From, change.To));
    }

    /// <summary>Weekly shopping and irregular visits are not subscriptions.</summary>
    [Fact]
    public void Shopping_and_irregular_visits_are_not_suggested()
    {
        var weekly = new[] { 54m, 91m, 33m, 120m, 61m, 77m }.Select(
            (amount, i) => Charge(Start.AddDays(7 * i), amount)
        );
        var irregular = new[] { 0, 3, 40, 47, 95, 100 }.Select(day =>
            Charge(Start.AddDays(day), 20m)
        );

        Assert.Null(Analyze(weekly));
        Assert.Null(Analyze(irregular));
    }

    /// <summary>A purchase that was refunded does not count toward a pattern.</summary>
    [Fact]
    public void Refunded_charges_are_left_out()
    {
        var charges = Monthly(25m, 25m, 25m);
        charges.Add(Charge(Start.AddMonths(2).AddDays(2), -25m));

        var series = Assert.Single(RecurringDetector.Group(charges));

        Assert.Equal(1, series.Refunded);
        Assert.Equal(2, series.Charges.Count);
        Assert.Null(RecurringDetector.Analyze(series));
    }

    /// <summary>A double billing is counted and does not break the cadence; reference numbers do not split a merchant.</summary>
    [Fact]
    public void Same_day_repeats_and_reference_numbers_stay_in_one_series()
    {
        var charges = Monthly(15m, 15m, 15m);
        charges.Add(Charge(Start.AddMonths(1), 15m, "EXAMPLE STREAM #48213"));

        var series = Assert.Single(RecurringDetector.Group(charges));

        Assert.Equal(1, series.SameDayRepeats);
        Assert.Equal("monthly", RecurringDetector.Analyze(series)?.Cadence);
    }

    /// <summary>One missed month keeps the pattern, at less than high confidence.</summary>
    [Fact]
    public void A_skipped_cycle_keeps_the_pattern()
    {
        var charges = new[] { 0, 1, 2, 4, 5 }.Select(month => Charge(Start.AddMonths(month), 5m));

        var pattern = Analyze(charges);

        Assert.Equal("monthly", pattern?.Cadence);
        Assert.Equal("medium", pattern?.Confidence);
    }

    /// <summary>A move from monthly to weekly billing is reported with the old cadence.</summary>
    [Fact]
    public void A_cadence_change_is_reported()
    {
        var charges = Monthly(5m, 5m, 5m, 5m);
        var last = charges[^1].Date;
        charges.AddRange(Enumerable.Range(1, 3).Select(week => Charge(last.AddDays(7 * week), 5m)));

        var pattern = Analyze(charges);

        Assert.Equal(("weekly", "monthly"), (pattern?.Cadence, pattern?.PreviousCadence));
    }
}

/// <summary>Recurring-charge tools: decisions, access rules and freshness. Fixtures are synthetic.</summary>
public class RecurringToolsTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateOnly Today = TimeProvider.System.Today();

    private RecurringTools Tools => fx.Get<RecurringTools>();

    private static string Uid() => Guid.NewGuid().ToString("N")[..10];

    private async Task<((Guid Id, string Login, string Name) Person, PlaidItem Item)> LinkedPerson(
        DateTimeOffset? syncedAt = null
    )
    {
        var person = fx.NewPerson();
        await using var db = fx.Finance();
        var item = new PlaidItem
        {
            SubjectId = person.Id,
            ItemId = "item-" + Uid(),
            AccessTokenSecretId = "secret-" + Uid(),
            InstitutionName = "Example Bank",
            LastSyncedAt = syncedAt ?? DateTimeOffset.UtcNow,
        };
        db.PlaidItems.Add(item);
        await db.SaveChangesAsync();
        return (person, item);
    }

    /// <summary>Stores one charge a month on a new account, the newest <paramref name="daysAgo">daysAgo</paramref> days back.</summary>
    private async Task Charges(PlaidItem item, string merchant, int count, int daysAgo = 5)
    {
        var account = "acc-" + Uid();
        var newest = Today.AddDays(-daysAgo);
        var rows = Enumerable
            .Range(0, count)
            .Select(i => new SourceTransaction(
                "txn-" + Uid(),
                account,
                12m,
                "USD",
                newest.AddMonths(-i),
                null,
                merchant,
                merchant,
                "ENTERTAINMENT",
                "ENTERTAINMENT_TV_AND_MOVIES",
                false
            ))
            .ToList();
        await fx.Get<FinanceIngestor>()
            .RunAsync(
                item.SubjectId,
                item.Id,
                new SyncPage(rows, [], [], "cursor-" + Uid(), false),
                [
                    new(
                        account,
                        "Checking",
                        null,
                        "0000",
                        "depository",
                        "checking",
                        100m,
                        90m,
                        "USD"
                    ),
                ],
                "test",
                default
            );
    }

    private async Task<List<JsonElement>> List(
        string? person = null,
        bool includeDismissed = false,
        int? upcomingDays = null,
        bool changedOnly = false
    )
    {
        using var json = JsonDocument.Parse(
            await Tools.ListAsync(person, includeDismissed, upcomingDays, changedOnly)
        );
        return [.. json.RootElement.GetProperty("charges").EnumerateArray().Select(c => c.Clone())];
    }

    private static string[] MergedIds(JsonElement charge) =>
        [.. charge.GetProperty("mergedSeriesIds").EnumerateArray().Select(i => i.GetString()!)];

    private static string Text(JsonElement charge, string property) =>
        charge.GetProperty(property).GetString()!;

    /// <summary>A candidate can be confirmed, renamed, dismissed and reset; a repeated decision writes nothing.</summary>
    [DbFact]
    public async Task A_candidate_is_confirmed_edited_dismissed_and_reset()
    {
        var (person, item) = await LinkedPerson();
        await Charges(item, "Example Stream", 4);
        using var _ = DbFixture.As(person.Login);

        var candidate = Assert.Single(await List());
        var id = Text(candidate, "seriesId");
        Assert.Equal(
            ("candidate", "monthly", "expected"),
            (Text(candidate, "status"), Text(candidate, "cadence"), Text(candidate, "state"))
        );
        Assert.Equal("predicted", Text(candidate, "nextExpectedBasis"));
        Assert.NotEqual(JsonValueKind.Null, candidate.GetProperty("dataAsOf").ValueKind);
        Assert.Single(await List(upcomingDays: 40));
        Assert.Empty(await List(upcomingDays: 1));

        await Tools.UpdateAsync(id, "confirm", name: "Family TV");
        var repeat = await Tools.UpdateAsync(id, "confirm", name: "Family TV");
        Assert.Contains("\"changed\":false", repeat);
        var confirmed = Assert.Single(await List());
        Assert.Equal(
            ("confirmed", "Family TV"),
            (Text(confirmed, "status"), Text(confirmed, "name"))
        );

        await Tools.UpdateAsync(id, "edit", cadence: "weekly");
        var edited = Assert.Single(await List(changedOnly: true));
        Assert.True(edited.GetProperty("cadenceDiffersFromConfirmed").GetBoolean());

        await Tools.UpdateAsync(id, "dismiss");
        Assert.Empty(await List());
        Assert.Single(await List(includeDismissed: true));

        await Tools.UpdateAsync(id, "reset");
        Assert.Equal("candidate", Text(Assert.Single(await List()), "status"));

        using var history = JsonDocument.Parse(await Tools.HistoryAsync(id));
        Assert.Equal(4, history.RootElement.GetProperty("history").GetArrayLength());
        await using var db = fx.Finance();
        Assert.Equal(1, await db.RecurringDecisions.CountAsync(d => d.SubjectId == person.Id));
        Assert.Equal(
            4,
            await db.ChangeLog.CountAsync(l =>
                l.SubjectId == person.Id && l.Kind == "recurring_charge"
            )
        );
    }

    /// <summary>A cancellation without a date is dated on the household's day.</summary>
    [DbFact]
    public async Task A_cancellation_without_a_date_uses_the_households_day()
    {
        var (person, item) = await LinkedPerson();
        await Charges(item, "Example Club", 4);
        using var _ = DbFixture.As(person.Login);
        var id = Text(Assert.Single(await List()), "seriesId");
        // Already 2 March in UTC, still the evening of 1 March five hours west.
        var tools = ActivatorUtilities.CreateInstance<RecurringTools>(
            fx.Services!,
            new HouseholdTestClock("2030-03-02T02:00:00Z", -5)
        );

        var result = await tools.UpdateAsync(id, "cancel");

        Assert.Contains("\"cancelledOn\":\"2030-03-01\"", result);
    }

    /// <summary>A charge after the cancellation date is reported.</summary>
    [DbFact]
    public async Task A_charge_after_cancellation_is_reported()
    {
        var (person, item) = await LinkedPerson();
        await Charges(item, "Example Gym", 4);
        using var _ = DbFixture.As(person.Login);
        var id = Text(Assert.Single(await List()), "seriesId");

        await Tools.UpdateAsync(
            id,
            "cancel",
            cancelledOn: Today.AddDays(-20).ToString("yyyy-MM-dd")
        );

        var cancelled = Assert.Single(await List(changedOnly: true));
        Assert.Equal("cancelled", Text(cancelled, "status"));
        Assert.True(cancelled.GetProperty("chargedAfterCancellation").GetBoolean());
        Assert.Equal(JsonValueKind.Null, cancelled.GetProperty("nextExpected").ValueKind);
    }

    /// <summary>Lateness is judged against the last sync, so stale data is not called a missed or ended charge.</summary>
    [DbFact]
    public async Task State_reflects_how_fresh_the_bank_data_is()
    {
        var (current, currentItem) = await LinkedPerson();
        await Charges(currentItem, "Example News", 4, daysAgo: 120);
        var (stale, staleItem) = await LinkedPerson(DateTimeOffset.UtcNow.AddDays(-119));
        await Charges(staleItem, "Example News", 4, daysAgo: 120);

        using (DbFixture.As(current.Login))
            Assert.Equal("likely-ended", Text(Assert.Single(await List()), "state"));
        using (DbFixture.As(stale.Login))
            Assert.Equal("unknown", Text(Assert.Single(await List()), "state"));
    }

    /// <summary>A merge joins a replacement card's charges to the old series, and reset separates them.</summary>
    [DbFact]
    public async Task Merged_series_share_one_history_until_reset()
    {
        var (person, item) = await LinkedPerson();
        await Charges(item, "Example Cloud", 3, daysAgo: 100);
        await Charges(item, "Example Cloud", 3);
        using var _ = DbFixture.As(person.Login);
        var both = await List();
        Assert.Equal(2, both.Count);
        var older = Text(both.MinBy(c => Text(c, "lastObserved"))!, "seriesId");
        var newer = Text(both.MaxBy(c => Text(c, "lastObserved"))!, "seriesId");

        await Tools.UpdateAsync(older, "merge", mergeIntoSeriesId: newer);

        Assert.Equal(newer, Text(Assert.Single(await List()), "seriesId"));
        using (var history = JsonDocument.Parse(await Tools.HistoryAsync(newer)))
            Assert.Equal(6, history.RootElement.GetProperty("history").GetArrayLength());
        var self = await Assert.ThrowsAsync<McpException>(() =>
            Tools.UpdateAsync(newer, "merge", mergeIntoSeriesId: newer)
        );
        Assert.Contains("into itself", self.Message);

        Assert.Equal([older], MergedIds(Assert.Single(await List())));
        await Tools.UpdateAsync(older, "reset");
        Assert.Equal(2, (await List()).Count);

        await Tools.UpdateAsync(older, "merge", mergeIntoSeriesId: newer);
        var reset = await Tools.UpdateAsync(newer, "reset");

        Assert.Contains("\"changed\":true", reset);
        Assert.Contains($"\"separatedSeriesIds\":[\"{older}\"]", reset);
        var separated = await List();
        Assert.Equal(2, separated.Count);
        Assert.All(separated, c => Assert.Empty(MergedIds(c)));
        await using var db = fx.Finance();
        Assert.Equal(
            4,
            await db.ChangeLog.CountAsync(l =>
                l.SubjectId == person.Id && l.Kind == "recurring_charge"
            )
        );
    }

    /// <summary>A merge that leaves no readable pattern stays listed, so it can still be undone.</summary>
    [DbFact]
    public async Task A_merge_without_a_pattern_stays_listed_and_can_be_undone()
    {
        var (person, item) = await LinkedPerson();
        await Charges(item, "Example Box", 3, daysAgo: 15);
        await Charges(item, "Example Box", 3);
        using var _ = DbFixture.As(person.Login);
        var both = await List();
        var older = Text(both.MinBy(c => Text(c, "lastObserved"))!, "seriesId");
        var newer = Text(both.MaxBy(c => Text(c, "lastObserved"))!, "seriesId");

        await Tools.UpdateAsync(older, "merge", mergeIntoSeriesId: newer);

        var merged = Assert.Single(await List());
        Assert.Equal(JsonValueKind.Null, merged.GetProperty("cadence").ValueKind);
        Assert.Equal([older], MergedIds(merged));
        await Tools.UpdateAsync(newer, "reset");
        Assert.Equal(2, (await List()).Count);
    }

    /// <summary>A share can read but not decide, and a member with no share sees nothing.</summary>
    [DbFact]
    public async Task Only_the_person_or_guardian_decides_and_strangers_see_nothing()
    {
        var (owner, item) = await LinkedPerson();
        await Charges(item, "Example Private", 4);
        var reader = fx.NewPerson();
        var stranger = fx.NewPerson();
        await using (var core = fx.Core())
        {
            core.AccessGrants.Add(
                new AccessGrant
                {
                    SubjectId = owner.Id,
                    GranteeId = reader.Id,
                    Domain = "finance",
                    CreatedBy = owner.Id,
                }
            );
            await core.SaveChangesAsync();
        }
        string id;
        using (DbFixture.As(reader.Login))
        {
            id = Text(Assert.Single(await List(owner.Id.ToString())), "seriesId");
            var refused = await Assert.ThrowsAsync<McpException>(() =>
                Tools.UpdateAsync(id, "dismiss", owner.Id.ToString())
            );
            Assert.Contains("guardian", refused.Message);
            Assert.Contains("Ask them to review it with list_recurring_charges", refused.Message);
        }

        using (DbFixture.As(stranger.Login))
        {
            await Assert.ThrowsAsync<McpException>(() => Tools.ListAsync(owner.Id.ToString()));
            await Assert.ThrowsAsync<McpException>(() =>
                Tools.HistoryAsync(id, owner.Id.ToString())
            );
            Assert.Empty(await List());
            var foreign = await Assert.ThrowsAsync<McpException>(() =>
                Tools.UpdateAsync(id, "confirm")
            );
            Assert.Contains("list_recurring_charges", foreign.Message);
        }
    }

    /// <summary>Each bad argument is refused with its cause.</summary>
    [DbFact]
    public async Task Bad_arguments_are_refused_with_the_next_step()
    {
        var (person, _) = await LinkedPerson();
        using var scope = DbFixture.As(person.Login);

        foreach (
            var (call, expected) in new (Func<Task<string>>, string)[]
            {
                (() => Tools.UpdateAsync("x", "delete"), "is not an action"),
                (() => Tools.UpdateAsync("x", "edit"), "name or a cadence"),
                (() => Tools.UpdateAsync("x", "edit", cadence: "daily"), "is not a cadence"),
                (
                    () => Tools.UpdateAsync("x", "edit", name: new string('a', 101)),
                    "100 characters"
                ),
                (() => Tools.UpdateAsync("x", "cancel", cancelledOn: "yesterday"), "yyyy-MM-dd"),
                (() => Tools.UpdateAsync("x", "confirm"), "not available"),
                (() => Tools.ListAsync(upcomingDays: 0), "1 to 400"),
            }
        )
        {
            var error = await Assert.ThrowsAsync<McpException>(call);
            Assert.Contains(expected, error.Message);
        }
    }

    /// <summary>Reading is allowed to read accounts; deciding needs a write account.</summary>
    [Fact]
    public void Remote_access_levels_match_read_and_write()
    {
        Assert.True(GatewayPolicy.Allows("read", "list_recurring_charges"));
        Assert.True(GatewayPolicy.Allows("read", "get_recurring_charge_history"));
        Assert.False(GatewayPolicy.Allows("read", "update_recurring_charge"));
        Assert.True(GatewayPolicy.Allows("write", "update_recurring_charge"));
    }
}
