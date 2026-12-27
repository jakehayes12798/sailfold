using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Sailfold.Lens.Finance.Services;

/// <summary>One stored charge or credit as the detector sees it. Positive amounts are money out.</summary>
/// <param name="AccountId">The account it posted to.</param>
/// <param name="Merchant">The merchant name, or the bank's description when there is none.</param>
/// <param name="Currency">ISO currency code.</param>
/// <param name="Date">Transaction date.</param>
/// <param name="Amount">Positive for a charge, negative for a credit.</param>
public sealed record RecurringCharge(
    Guid AccountId,
    string Merchant,
    string Currency,
    DateOnly Date,
    decimal Amount
);

/// <summary>The charges of one merchant on one account in one currency, with refunds and same-day repeats separated out.</summary>
/// <param name="SeriesId">Stable id for this account, merchant and currency.</param>
/// <param name="MerchantKey">The normalized merchant used for grouping.</param>
/// <param name="Merchant">The most recent merchant spelling.</param>
/// <param name="Currency">ISO currency code.</param>
/// <param name="Charges">One charge per date, oldest first, without refunded ones.</param>
/// <param name="Refunded">How many charges a matching credit reversed.</param>
/// <param name="SameDayRepeats">Extra charges of the same amount on the same date, a possible double billing.</param>
public sealed record ChargeSeries(
    string SeriesId,
    string MerchantKey,
    string Merchant,
    string Currency,
    IReadOnlyList<RecurringCharge> Charges,
    int Refunded,
    int SameDayRepeats
);

/// <summary>A change in the amount of a steady charge.</summary>
/// <param name="Date">The first charge at the new amount.</param>
/// <param name="From">The amount before.</param>
/// <param name="To">The amount from that date.</param>
public sealed record PriceChange(DateOnly Date, decimal From, decimal To);

/// <summary>What the stored charges of one series say about how often and how much it charges.</summary>
/// <param name="Cadence">One of <see cref="RecurringDetector.Cadences">Cadences</see>.</param>
/// <param name="PreviousCadence">The cadence before a recent change, or null.</param>
/// <param name="Confidence"><c>high</c>, <c>medium</c> or <c>low</c>.</param>
/// <param name="Evidence">Plain sentences saying why this was suggested.</param>
/// <param name="AmountVaries">True when the amount differs from charge to charge, such as a usage bill.</param>
/// <param name="PriceChanges">Changes of a steady amount; empty for a variable one.</param>
public sealed record RecurringPattern(
    string Cadence,
    string? PreviousCadence,
    string Confidence,
    IReadOnlyList<string> Evidence,
    bool AmountVaries,
    IReadOnlyList<PriceChange> PriceChanges
);

/// <summary>Finds recurring charges in stored transactions. Pure: it reads nothing and writes nothing.</summary>
public static partial class RecurringDetector
{
    private sealed record Period(
        string Name,
        int Days,
        int Tolerance,
        int Months,
        int MinimumCharges
    );

    private static readonly Period[] Periods =
    [
        new("weekly", 7, 1, 0, 3),
        new("biweekly", 14, 2, 0, 3),
        new("monthly", 30, 5, 1, 3),
        new("quarterly", 91, 8, 3, 3),
        new("annual", 365, 14, 12, 2),
    ];

    /// <summary>The cadence names a person may set.</summary>
    public static readonly IReadOnlyList<string> Cadences = [.. Periods.Select(p => p.Name)];

    /// <summary>Groups charges by account, merchant and currency, removing refunded charges and same-day repeats.</summary>
    /// <param name="activity">Charges and credits in any order.</param>
    /// <param name="mergedInto">Series ids that belong to another series, keyed by the merged one.</param>
    /// <returns>Every series that has at least one charge left.</returns>
    public static IReadOnlyList<ChargeSeries> Group(
        IEnumerable<RecurringCharge> activity,
        IReadOnlyDictionary<string, string>? mergedInto = null
    )
    {
        var series = new List<ChargeSeries>();
        var groups = activity.GroupBy(c =>
        {
            var id = IdOf(c);
            return mergedInto is not null && mergedInto.TryGetValue(id, out var target)
                ? target
                : id;
        });
        foreach (var group in groups)
        {
            var charges = group.Where(c => c.Amount > 0).OrderBy(c => c.Date).ToList();
            var refunded = 0;
            foreach (var credit in group.Where(c => c.Amount < 0).OrderBy(c => c.Date))
            {
                var index = charges.FindLastIndex(c =>
                    c.Amount == -credit.Amount
                    && c.Date <= credit.Date
                    && credit.Date.DayNumber - c.Date.DayNumber <= 60
                );
                if (index < 0)
                    continue;
                charges.RemoveAt(index);
                refunded++;
            }
            if (charges.Count == 0)
                continue;
            var days = charges.GroupBy(c => c.Date).ToList();
            var repeats = days.Sum(d => d.Count() - d.Select(c => c.Amount).Distinct().Count());
            var daily = days.Select(d => d.MaxBy(c => c.Amount)!).ToList();
            var latest = daily[^1];
            // A merged series keeps the merchant of the series it was merged into.
            var own = daily.LastOrDefault(c => IdOf(c) == group.Key) ?? latest;
            series.Add(
                new ChargeSeries(
                    group.Key,
                    MerchantKey(own.Merchant),
                    own.Merchant.Trim(),
                    latest.Currency,
                    daily,
                    refunded,
                    repeats
                )
            );
        }
        return series;
    }

    /// <summary>Decides whether a series recurs. One charge never does.</summary>
    /// <param name="series">A series from <see cref="Group">Group</see>.</param>
    /// <returns>The pattern, or null when the charges do not show one.</returns>
    public static RecurringPattern? Analyze(ChargeSeries series)
    {
        var charges = series.Charges;
        if (charges.Count < 2)
            return null;
        var intervals = charges
            .Skip(1)
            .Select((c, i) => c.Date.DayNumber - charges[i].Date.DayNumber)
            .ToList();

        var (period, from, previous) = FindPeriod(intervals);
        if (period is null || charges.Count - from < period.MinimumCharges)
            return null;
        var used = intervals.Skip(from).ToList();
        var single = used.Count(d => Cycles(d, period) == 1);
        var onSchedule = used.Count(d => Cycles(d, period) > 0);
        if (onSchedule < used.Count * 0.75 || single * 2 < used.Count)
            return null;

        var amounts = charges.Skip(from).Select(c => c.Amount).ToList();
        var changes = new List<PriceChange>();
        for (var i = 1; i < charges.Count; i++)
            if (Differs(charges[i - 1].Amount, charges[i].Amount))
                changes.Add(
                    new PriceChange(charges[i].Date, charges[i - 1].Amount, charges[i].Amount)
                );
        var varies = changes.Count > Math.Max(1, (charges.Count - 1) / 4);
        var spread = Spread(amounts);
        // A frequent purchase with a different total each time is shopping, not a subscription. Two annual charges must be close.
        if (varies && (period.Days < 30 || spread > 0.5m))
            return null;
        if (amounts.Count == 2 && spread > 0.25m)
            return null;

        var confidence =
            amounts.Count >= 4 && single == used.Count && !varies ? "high"
            : amounts.Count < 3 || (varies && amounts.Count < 4) || onSchedule < used.Count ? "low"
            : "medium";
        var evidence = new List<string>
        {
            FormattableString.Invariant(
                $"{amounts.Count} charges from {charges[from].Date:yyyy-MM-dd} to {charges[^1].Date:yyyy-MM-dd}; {single} of {used.Count} gaps are one {period.Name} cycle."
            ),
            varies
                ? FormattableString.Invariant(
                    $"The amount varies, between {amounts.Min():0.00} and {amounts.Max():0.00} {series.Currency}."
                )
                : FormattableString.Invariant(
                    $"The amount is steady, last {amounts[^1]:0.00} {series.Currency}."
                ),
        };
        if (onSchedule > single)
            evidence.Add($"{onSchedule - single} gap(s) skip one or two cycles.");
        if (series.Refunded > 0)
            evidence.Add($"{series.Refunded} refunded charge(s) were left out.");
        return new RecurringPattern(
            period.Name,
            previous,
            confidence,
            evidence,
            varies,
            varies ? [] : changes
        );
    }

    /// <summary>The date one cycle after another.</summary>
    /// <param name="date">The starting date.</param>
    /// <param name="cadence">One of <see cref="Cadences">Cadences</see>.</param>
    /// <returns>The next date.</returns>
    /// <exception cref="ArgumentException">The cadence is not one of <see cref="Cadences">Cadences</see>.</exception>
    public static DateOnly Next(DateOnly date, string cadence)
    {
        var period = Find(cadence);
        return period.Months > 0 ? date.AddMonths(period.Months) : date.AddDays(period.Days);
    }

    /// <summary>How late a charge may be before it counts as missed.</summary>
    /// <param name="cadence">One of <see cref="Cadences">Cadences</see>.</param>
    /// <returns>The allowance in days.</returns>
    /// <exception cref="ArgumentException">The cadence is not one of <see cref="Cadences">Cadences</see>.</exception>
    public static int GraceDays(string cadence) => Find(cadence).Tolerance;

    private static Period Find(string cadence) =>
        Periods.FirstOrDefault(p => p.Name == cadence)
        ?? throw new ArgumentException(
            $"'{cadence}' is not a cadence. Use one of: {string.Join(", ", Cadences)}.",
            nameof(cadence)
        );

    // The last three gaps agreeing on a new period, after earlier gaps agreed on another, is a cadence change.
    private static (Period? Period, int From, string? Previous) FindPeriod(List<int> intervals)
    {
        if (intervals.Count >= 5)
        {
            var from = intervals.Count - 3;
            var recent = Matching(intervals.Skip(from).ToList());
            var earlier = Matching(intervals.Take(from).ToList());
            if (
                recent is not null
                && earlier is not null
                && recent != earlier
                && intervals.Skip(from).All(d => Cycles(d, recent) == 1)
            )
                return (recent, from, earlier.Name);
        }
        return (Matching(intervals), 0, null);
    }

    private static Period? Matching(List<int> intervals)
    {
        var median = intervals.Order().ElementAt((intervals.Count - 1) / 2);
        return Periods.FirstOrDefault(p => Math.Abs(median - p.Days) <= p.Tolerance);
    }

    /// <summary>How many cycles (1 to 3) a gap spans, or 0 when it fits none.</summary>
    private static int Cycles(int days, Period period)
    {
        var cycles = (int)Math.Round((double)days / period.Days);
        return cycles is >= 1 and <= 3 && Math.Abs(days - cycles * period.Days) <= period.Tolerance
            ? cycles
            : 0;
    }

    private static bool Differs(decimal before, decimal after) =>
        Math.Abs(after - before) > Math.Max(0.01m, before * 0.01m);

    private static decimal Spread(List<decimal> amounts)
    {
        var median = amounts.Order().ElementAt((amounts.Count - 1) / 2);
        return amounts.Max(a => Math.Abs(a - median)) / median;
    }

    /// <summary>The merchant name without case, punctuation or reference numbers.</summary>
    /// <param name="merchant">A merchant name or description.</param>
    /// <returns>The grouping key.</returns>
    public static string MerchantKey(string merchant)
    {
        var words = NotLetterOrDigit()
            .Split(merchant.ToUpperInvariant())
            .Where(w => w.Length > 0)
            .ToList();
        var named = words.Where(w => w.Count(char.IsDigit) < 3).ToList();
        return string.Join(' ', named.Count > 0 ? named : words);
    }

    /// <summary>The stable id of an account's charges from one merchant in one currency.</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="merchantKey">A key from <see cref="MerchantKey">MerchantKey</see>.</param>
    /// <param name="currency">ISO currency code.</param>
    /// <returns>32 hexadecimal characters.</returns>
    public static string SeriesId(Guid accountId, string merchantKey, string currency) =>
        Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{accountId:N}|{merchantKey}|{currency}"))
        )[..32];

    private static string IdOf(RecurringCharge charge) =>
        SeriesId(charge.AccountId, MerchantKey(charge.Merchant), charge.Currency);

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")]
    private static partial Regex NotLetterOrDigit();
}
