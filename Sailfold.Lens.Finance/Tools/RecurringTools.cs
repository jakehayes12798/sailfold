using Sailfold.Core;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Finance.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Finance.Tools;

/// <summary>
/// Recurring charges found in stored transactions, and the person's decisions about them. Never contacts Plaid or a merchant and
/// never cancels or pays anything.
/// </summary>
/// <param name="dbFactory">The Finance Lens context factory.</param>
/// <param name="access">The Finance access policy.</param>
[McpServerToolType]
public sealed class RecurringTools(
    IDbContextFactory<FinanceDbContext> dbFactory,
    AccessService access,
    TimeProvider? clock = null
)
{
    private const string ListTool = "list_recurring_charges";
    private const string HistoryTool = "get_recurring_charge_history";
    private const string UpdateTool = "update_recurring_charge";
    private const string Note =
        "Found in stored bank transactions. nextExpected is a prediction from past charges, not a due date from the merchant or bank. 'candidate' means nobody has confirmed it. Lateness is judged against dataAsOf, the last bank sync.";
    private static readonly JsonSerializerOptions Json = ToolJson.Options;

    /// <summary>Lists a person's recurring charges.</summary>
    /// <param name="person">A person from list_finance_shares or me.</param>
    /// <param name="includeDismissed">Whether to include dismissed ones.</param>
    /// <param name="upcomingDays">Keep only charges expected within this many days.</param>
    /// <param name="changedOnly">Keep only charges whose price or cadence changed, or that charged after cancellation.</param>
    /// <returns>JSON with each series' cadence, amounts, prediction, confidence and evidence.</returns>
    [
        McpServerTool(Name = ListTool, ReadOnly = true),
        Description(
            "Use this for a person's subscriptions and other recurring charges, upcoming renewals (upcomingDays) and price or cadence changes (changedOnly). person is 'me' or a personId or name from list_finance_shares. Results are candidates until the person confirms them; nextExpected is a prediction, so never present it as a due date. Say how old dataAsOf is."
        )
    ]
    public Task<string> ListAsync(
        string? person = null,
        bool includeDismissed = false,
        int? upcomingDays = null,
        bool changedOnly = false
    ) => ToolErrors.RunAsync(ListTool, async () =>
        {
            if (upcomingDays is < 1 or > 400)
                throw new ToolException(
                    $"upcomingDays was {upcomingDays}. Use a number from 1 to 400, or leave it out."
                );
            var (subject, caller) = await access.ResolveAsync(person, ListTool);
            await using var db = await dbFactory.CreateDbContextAsync();
            var (series, decisions, accounts) = await LoadAsync(db, subject.Id);
            var today = clock.Today();
            var items = series
                .Select(s => Build(s, decisions, accounts, today, clock))
                .OfType<Item>()
                .ToList();
            var duplicated = items
                .Where(i =>
                    i.Status is null or RecurringDecision.Confirmed && i.State != "likely-ended"
                )
                .GroupBy(i => (i.Series.MerchantKey, i.Series.Currency))
                .Where(g => g.Count() > 1)
                .SelectMany(g => g.Select(i => i.Series.SeriesId))
                .ToHashSet();
            var shown = items
                .Where(i => includeDismissed || i.Status != RecurringDecision.Dismissed)
                .Where(i => !changedOnly || i.Changed)
                .Where(i =>
                    upcomingDays is not { } days
                    || (i.NextExpected is { } next && next >= today && next <= today.AddDays(days))
                )
                .OrderBy(i => i.NextExpected ?? DateOnly.MaxValue)
                .ThenBy(i => i.Name, StringComparer.Ordinal)
                .ToList();
            await access.LogReadAsync(caller, subject.Id, ListTool, shown.Count);
            return JsonSerializer.Serialize(
                new
                {
                    person = subject.Name,
                    note = Note,
                    charges = shown.Select(i => View(i, duplicated.Contains(i.Series.SeriesId))),
                },
                Json
            );
        });

    /// <summary>Shows the stored charges behind one series.</summary>
    /// <param name="seriesId">An id from <see cref="ListAsync">ListAsync</see>.</param>
    /// <param name="person">A person from list_finance_shares or me.</param>
    /// <returns>The series and its charges, newest first.</returns>
    [
        McpServerTool(Name = HistoryTool, ReadOnly = true),
        Description(
            "Show the stored charges behind one recurring charge (seriesId from list_recurring_charges), newest first, as evidence or subscription history."
        )
    ]
    public Task<string> HistoryAsync(string seriesId, string? person = null) =>
        ToolErrors.RunAsync(HistoryTool, async () =>
        {
            var (subject, caller) = await access.ResolveAsync(person, HistoryTool);
            await using var db = await dbFactory.CreateDbContextAsync();
            var (series, decisions, accounts) = await LoadAsync(db, subject.Id);
            var found = Require(series, seriesId);
            await access.LogReadAsync(caller, subject.Id, HistoryTool, found.Charges.Count);
            var item = Build(
                found,
                decisions,
                accounts,
                clock.Today(),
                clock
            );
            return JsonSerializer.Serialize(
                new
                {
                    person = subject.Name,
                    note = Note,
                    charge = item is null ? null : View(item, false),
                    history = found
                        .Charges.Reverse()
                        .Select(c => new
                        {
                            date = Format(c.Date),
                            amount = c.Amount,
                            currency = c.Currency,
                            merchant = c.Merchant,
                            accountId = c.AccountId,
                        }),
                },
                Json
            );
        });

    /// <summary>Records a person's decision about one series.</summary>
    /// <param name="seriesId">An id from <see cref="ListAsync">ListAsync</see>.</param>
    /// <param name="action">confirm, dismiss, cancel, edit, merge or reset.</param>
    /// <param name="person">A person from list_finance_shares or me.</param>
    /// <param name="name">For edit or confirm, the person's own name for the charge.</param>
    /// <param name="cadence">For edit or confirm, one of the detector's cadences.</param>
    /// <param name="mergeIntoSeriesId">For merge, the series that keeps the history.</param>
    /// <param name="cancelledOn">For cancel, the date (yyyy-MM-dd), today when left out.</param>
    /// <returns>The stored decision.</returns>
    [
        McpServerTool(Name = UpdateTool),
        Description(
            "Record the person's or their guardian's decision about a recurring charge (seriesId from list_recurring_charges). action: confirm, dismiss, cancel (they already cancelled it with the merchant; optional cancelledOn yyyy-MM-dd), edit (name and/or cadence), merge (this series is the same subscription as mergeIntoSeriesId, for example after a card was replaced) or reset (undo every decision, including merges: on a series with mergedSeriesIds it separates all of them, and on one of those ids only that one). This only records the decision: it never cancels a service, contacts a merchant or pays."
        )
    ]
    public Task<string> UpdateAsync(
        string seriesId,
        string action,
        string? person = null,
        string? name = null,
        string? cadence = null,
        string? mergeIntoSeriesId = null,
        string? cancelledOn = null
    ) => ToolErrors.RunAsync(UpdateTool, async () =>
        {
            var verb = action?.Trim().ToLowerInvariant();
            if (verb is not ("confirm" or "dismiss" or "cancel" or "edit" or "merge" or "reset"))
                throw new ToolException(
                    $"'{action}' is not an action. Use confirm, dismiss, cancel, edit, merge or reset."
                );
            var newName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            if (newName?.Length > 100)
                throw new ToolException(
                    "The name is longer than 100 characters. Use a shorter name."
                );
            var newCadence = string.IsNullOrWhiteSpace(cadence)
                ? null
                : cadence.Trim().ToLowerInvariant();
            if (newCadence is not null && !RecurringDetector.Cadences.Contains(newCadence))
                throw new ToolException(
                    $"'{cadence}' is not a cadence. Use one of: {string.Join(", ", RecurringDetector.Cadences)}."
                );
            if (verb == "edit" && newName is null && newCadence is null)
                throw new ToolException(
                    "edit needs a name or a cadence. Pass at least one of them."
                );
            var cancelled = clock.Today();
            if (
                !string.IsNullOrWhiteSpace(cancelledOn)
                && !DateOnly.TryParseExact(
                    cancelledOn.Trim(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out cancelled
                )
            )
                throw new ToolException($"'{cancelledOn}' is not a date. Use yyyy-MM-dd.");

            var (subject, caller) = await access.ResolveAsync(person, UpdateTool);
            if (
                caller.PersonId is not { } callerId
                || !await access.CanManageAsync(callerId, subject.Id)
            )
            {
                await access.LogAsync(caller, subject.Id, UpdateTool, "denied", 0);
                throw new UnauthorizedAccessException(
                    "Only the person or their active guardian can change a recurring charge. Ask them to review it with list_recurring_charges."
                );
            }

            await using var db = await dbFactory.CreateDbContextAsync();
            await using var transaction = await LiabilityLedger.BeginSubjectWriteAsync(
                db,
                subject.Id
            );
            var (series, decisions, _) = await LoadAsync(db, subject.Id);
            var id = seriesId?.Trim().ToLowerInvariant() ?? "";
            // A merged series no longer appears on its own, so reset is the one action that may name it.
            var found = verb == "reset" && decisions.ContainsKey(id) ? null : Require(series, id);

            if (!decisions.TryGetValue(id, out var decision))
            {
                decision = new RecurringDecision
                {
                    SubjectId = subject.Id,
                    SeriesId = id,
                };
                db.RecurringDecisions.Add(decision);
                decisions[id] = decision;
            }
            var before = Snapshot(decision);
            var released = new List<(RecurringDecision Row, string Before)>();

            switch (verb)
            {
                case "confirm":
                    decision.Cadence = newCadence
                        ?? decision.Cadence
                        ?? RecurringDetector.Analyze(found!)?.Cadence
                        ?? throw new ToolException(
                            "No cadence can be read from these charges yet. Pass cadence with the confirm action."
                        );
                    decision.DisplayName = newName ?? decision.DisplayName;
                    decision.Status = RecurringDecision.Confirmed;
                    decision.CancelledOn = null;
                    break;
                case "dismiss":
                    decision.Status = RecurringDecision.Dismissed;
                    decision.CancelledOn = null;
                    break;
                case "cancel":
                    decision.Cadence ??= RecurringDetector.Analyze(found!)?.Cadence;
                    decision.CancelledOn =
                        string.IsNullOrWhiteSpace(cancelledOn)
                        && decision.CancelledOn is { } earlier
                            ? earlier
                            : cancelled;
                    decision.Status = RecurringDecision.Cancelled;
                    break;
                case "edit":
                    decision.DisplayName = newName ?? decision.DisplayName;
                    decision.Cadence = newCadence ?? decision.Cadence;
                    break;
                case "merge":
                    var target = Require(series, mergeIntoSeriesId);
                    if (target.SeriesId == id)
                        throw new ToolException(
                            "A series cannot be merged into itself. Pass another series as mergeIntoSeriesId."
                        );
                    if (target.Currency != found!.Currency)
                        throw new ToolException(
                            $"The two series use different currencies ({found.Currency} and {target.Currency}), so they cannot be merged. Keep them separate."
                        );
                    decision.MergedIntoSeriesId = target.SeriesId;
                    decision.Status = null;
                    decision.CancelledOn = null;
                    // Whatever was merged into this series follows it, so merges never form chains.
                    foreach (var row in decisions.Values.Where(d => d.MergedIntoSeriesId == id))
                        row.MergedIntoSeriesId = target.SeriesId;
                    break;
                case "reset":
                    decision.Status = null;
                    decision.DisplayName = null;
                    decision.Cadence = null;
                    decision.CancelledOn = null;
                    decision.MergedIntoSeriesId = null;
                    foreach (var row in decisions.Values.Where(d => d.MergedIntoSeriesId == id))
                    {
                        released.Add((row, Snapshot(row)));
                        row.MergedIntoSeriesId = null;
                    }
                    break;
            }

            var after = Snapshot(decision);
            var changes = released.ToList();
            if (before != after)
                changes.Add((decision, before));
            if (changes.Count > 0)
            {
                foreach (var (row, previous) in changes)
                {
                    row.UpdatedAt = DateTimeOffset.UtcNow;
                    db.ChangeLog.Add(
                        new FinanceChangeLogEntry
                        {
                            Action = verb,
                            Kind = "recurring_charge",
                            RecordId = row.Id,
                            SubjectId = subject.Id,
                            Before = previous,
                            After = Snapshot(row),
                            Actor = caller.Login,
                            Origin = AuditContext.Current.Origin,
                            RequestId = AuditContext.Current.RequestId,
                        }
                    );
                }
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            await access.LogAsync(caller, subject.Id, UpdateTool, "allowed", 1);
            return JsonSerializer.Serialize(
                new
                {
                    person = subject.Name,
                    seriesId = id,
                    changed = changes.Count > 0,
                    status = decision.Status,
                    name = decision.DisplayName,
                    cadence = decision.Cadence,
                    cancelledOn = decision.CancelledOn is { } on ? Format(on) : null,
                    mergedIntoSeriesId = decision.MergedIntoSeriesId,
                    separatedSeriesIds = released.Select(r => r.Row.SeriesId),
                },
                Json
            );
        });

    private static string Snapshot(RecurringDecision d) =>
        JsonSerializer.Serialize(
            new
            {
                d.Status,
                d.DisplayName,
                d.Cadence,
                d.CancelledOn,
                d.MergedIntoSeriesId,
            },
            Json
        );

    private static ChargeSeries Require(IReadOnlyList<ChargeSeries> series, string? seriesId) =>
        series.FirstOrDefault(s => s.SeriesId == seriesId?.Trim().ToLowerInvariant())
        ?? throw new ToolException(
            "That seriesId is not available for this person. Use list_recurring_charges and pass one of its seriesId values."
        );

    private static async Task<(
        IReadOnlyList<ChargeSeries> Series,
        Dictionary<string, RecurringDecision> Decisions,
        Dictionary<Guid, AccountState> Accounts
    )> LoadAsync(FinanceDbContext db, Guid subjectId)
    {
        var decisions = await db
            .RecurringDecisions.Where(d => d.SubjectId == subjectId)
            .ToDictionaryAsync(d => d.SeriesId);
        var rows = await PostedActivity
            .For(db.Transactions.AsNoTracking(), subjectId)
            .Where(t => t.IsoCurrencyCode != null && t.IsoCurrencyCode != "")
            .Select(t => new RecurringCharge(
                t.FinanceAccountId,
                t.MerchantName ?? t.Name,
                t.IsoCurrencyCode!,
                t.Date,
                t.Amount
            ))
            .ToListAsync();
        var accounts = await (
            from a in db.Accounts.AsNoTracking()
            join i in db.PlaidItems.AsNoTracking() on a.PlaidItemId equals i.Id
            where a.SubjectId == subjectId
            select new AccountState(a.Id, a.Name, a.Mask, i.Status, i.LastSyncedAt)
        ).ToDictionaryAsync(a => a.Id);
        var merged = decisions
            .Values.Where(d => d.MergedIntoSeriesId != null)
            .ToDictionary(d => d.SeriesId, d => d.MergedIntoSeriesId!);
        return (RecurringDetector.Group(rows, merged), decisions, accounts);
    }

    // Null when nothing suggests the series recurs, nobody has said it does and nothing was merged into it.
    private static Item? Build(
        ChargeSeries series,
        IReadOnlyDictionary<string, RecurringDecision> decisions,
        Dictionary<Guid, AccountState> accounts,
        DateOnly today,
        TimeProvider? clock
    )
    {
        var decision = decisions.GetValueOrDefault(series.SeriesId);
        var merged = decisions
            .Values.Where(d => d.MergedIntoSeriesId == series.SeriesId)
            .Select(d => d.SeriesId)
            .Order(StringComparer.Ordinal)
            .ToList();
        var pattern = RecurringDetector.Analyze(series);
        var status = decision?.Status;
        var cadence = decision?.Cadence ?? pattern?.Cadence;
        // A merged series stays listed even without a pattern, or the merge could not be found and undone.
        if (pattern is null && status is null && merged.Count == 0)
            return null;

        var latest = series.Charges[^1];
        var account = accounts[latest.AccountId];
        // Without a sync there is nothing to say a charge is missing.
        var asOf = account.LastSyncedAt is { } synced
            ? clock.DateOf(synced)
            : latest.Date;
        DateOnly? next = null;
        var state = "unknown";
        if (
            cadence is not null
            && status is not (RecurringDecision.Cancelled or RecurringDecision.Dismissed)
        )
        {
            var due = RecurringDetector.Next(latest.Date, cadence);
            var grace = RecurringDetector.GraceDays(cadence);
            state =
                asOf > RecurringDetector.Next(due, cadence).AddDays(grace) ? "likely-ended"
                : asOf > due.AddDays(grace) ? "missed"
                : today > due.AddDays(grace) ? "unknown"
                : "expected";
            next = state == "likely-ended" ? null : due;
        }
        return new Item(
            series,
            pattern,
            status,
            decision?.DisplayName ?? series.Merchant,
            cadence,
            next,
            state,
            account,
            status == RecurringDecision.Cancelled
                && decision!.CancelledOn is { } cancelled
                && latest.Date > cancelled,
            status == RecurringDecision.Confirmed
                && pattern is not null
                && pattern.Cadence != cadence,
            merged
        );
    }

    private static object View(Item item, bool possibleDuplicate)
    {
        var charges = item.Series.Charges;
        var recent = charges.TakeLast(6).Select(c => c.Amount).ToList();
        return new
        {
            seriesId = item.Series.SeriesId,
            mergedSeriesIds = item.MergedSeriesIds,
            name = item.Name,
            merchant = item.Series.Merchant,
            status = item.Status ?? "candidate",
            state = item.State,
            cadence = item.Cadence,
            detectedCadence = item.Pattern?.Cadence,
            previousCadence = item.Pattern?.PreviousCadence,
            confidence = item.Pattern?.Confidence,
            evidence = item.Pattern?.Evidence
                ?? ["No pattern can be read from the stored charges."],
            currency = item.Series.Currency,
            lastAmount = charges[^1].Amount,
            lowestRecentAmount = recent.Min(),
            highestRecentAmount = recent.Max(),
            amountVaries = item.Pattern?.AmountVaries,
            priceChanges = item.Pattern?.PriceChanges.Select(c => new
            {
                date = Format(c.Date),
                from = c.From,
                to = c.To,
            }),
            lastObserved = Format(charges[^1].Date),
            nextExpected = item.NextExpected is { } next ? Format(next) : null,
            nextExpectedBasis = item.NextExpected is null ? null : "predicted",
            account = new
            {
                accountId = item.Account.Id,
                name = item.Account.Name,
                mask = item.Account.Mask,
                connectionStatus = item.Account.ConnectionStatus,
            },
            dataAsOf = item.Account.LastSyncedAt,
            chargedAfterCancellation = item.ChargedAfterCancellation,
            cadenceDiffersFromConfirmed = item.CadenceDiffers,
            possibleDuplicateService = possibleDuplicate,
            sameDayRepeatCharges = item.Series.SameDayRepeats,
        };
    }

    private static string Format(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record AccountState(
        Guid Id,
        string Name,
        string? Mask,
        string ConnectionStatus,
        DateTimeOffset? LastSyncedAt
    );

    private sealed record Item(
        ChargeSeries Series,
        RecurringPattern? Pattern,
        string? Status,
        string Name,
        string? Cadence,
        DateOnly? NextExpected,
        string State,
        AccountState Account,
        bool ChargedAfterCancellation,
        bool CadenceDiffers,
        IReadOnlyList<string> MergedSeriesIds
    )
    {
        /// <summary>Whether the series needs attention because its charges or cadence changed.</summary>
        public bool Changed =>
            ChargedAfterCancellation
            || CadenceDiffers
            || Pattern?.PreviousCadence is not null
            || Pattern?.PriceChanges.Count > 0;
    }
}
