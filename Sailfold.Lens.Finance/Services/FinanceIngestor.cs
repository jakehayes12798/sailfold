using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Sailfold.Lens.Finance.Services;

/// <summary>
/// Turns one <see cref="SyncPage">SyncPage</see> from <c>/transactions/sync</c> into <c>finance</c> schema rows: current
/// account balances, and the add/modify/remove batch applied to <see cref="FinanceTransaction">FinanceTransaction</see>
/// (ADR-0010). Safe to run on the same page twice: Plaid's own cursor already guarantees at-least-once delivery, and this
/// is the layer that makes a replay a no-op rather than a duplicate.
/// </summary>
public sealed class FinanceIngestor(
    IDbContextFactory<FinanceDbContext> factory,
    IDbContextFactory<CoreDbContext> coreFactory
)
{
    /// <summary>Applies one complete transaction batch and records its history and provenance.</summary>
    public async Task<IngestRun> RunAsync(
        Guid householdId,
        Guid subjectId,
        Guid plaidItemId,
        SyncPage page,
        IReadOnlyList<SourceAccount> accounts,
        string actor,
        CancellationToken ct
    )
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var run = await ApplyAsync(
            db,
            householdId,
            subjectId,
            plaidItemId,
            page,
            accounts,
            actor,
            DateTimeOffset.UtcNow,
            ct
        );
        await transaction.CommitAsync(ct);
        return run;
    }

    internal async Task<IngestRun> ApplyAsync(
        FinanceDbContext db,
        Guid householdId,
        Guid subjectId,
        Guid plaidItemId,
        SyncPage page,
        IReadOnlyList<SourceAccount> accounts,
        string actor,
        DateTimeOffset startedAt,
        CancellationToken ct,
        IReadOnlyList<SourceHolding>? holdings = null
    )
    {
        var run = new IngestRun
        {
            HouseholdId = householdId,
            SubjectId = subjectId,
            PlaidItemId = plaidItemId,
            Actor = actor,
            StartedAt = startedAt,
        };
        db.IngestRuns.Add(run);
        await db.SaveChangesAsync(ct);

        var who = AuditContext.Current;
        foreach (var a in accounts)
            await UpsertAccountAsync(db, householdId, subjectId, plaidItemId, a, actor, who, ct);
        await db.SaveChangesAsync(ct);

        var accountIdByPlaidId = await db
            .Accounts.Where(a => a.PlaidItemId == plaidItemId)
            .ToDictionaryAsync(a => a.PlaidAccountId, a => a.Id, ct);

        await MergeTransactionsAsync(db, householdId, subjectId, run, accountIdByPlaidId, page, ct);

        if (holdings is not null)
            await MergeHoldingsAsync(db, run, accountIdByPlaidId, holdings, actor, who, ct);

        await using (var core = await coreFactory.CreateDbContextAsync(ct))
        {
            core.Database.SetDbConnection(db.Database.GetDbConnection());
            await core.Database.UseTransactionAsync(
                db.Database.CurrentTransaction!.GetDbTransaction(),
                ct
            );
            var accountRows = await db
                .Accounts.AsNoTracking()
                .Where(a => a.PlaidItemId == plaidItemId)
                .ToListAsync(ct);
            foreach (var account in accountRows)
            {
                var value = JsonSerializer.Serialize(
                    new
                    {
                        account.Name,
                        account.OfficialName,
                        account.Mask,
                        account.Type,
                        account.Subtype,
                        account.CurrentBalance,
                        account.AvailableBalance,
                        account.IsoCurrencyCode,
                    }
                );
                await FactClaims.AssertAsync(
                    core,
                    householdId,
                    subjectId,
                    "finance",
                    $"account|{account.PlaidAccountId}",
                    value,
                    "portal",
                    $"portal:{plaidItemId}:{account.PlaidAccountId}",
                    assertedAt: account.UpdatedAt,
                    cancellationToken: ct
                );
            }
            var persistedClaims = await db
                .Transactions.AsNoTracking()
                .Where(t => t.IngestRunId == run.Id && t.IsCurrent)
                .ToListAsync(ct);
            var pendingClaims = db
                .ChangeTracker.Entries<FinanceTransaction>()
                .Where(e =>
                    e.State is EntityState.Added or EntityState.Modified
                    && e.Entity.IngestRunId == run.Id
                    && e.Entity.IsCurrent
                )
                .Select(e => e.Entity);
            var claims = persistedClaims.Concat(pendingClaims).DistinctBy(t => t.Id).ToList();
            foreach (var transaction in claims)
            {
                var value = JsonSerializer.Serialize(
                    new
                    {
                        transaction.Amount,
                        transaction.IsoCurrencyCode,
                        transaction.Date,
                        transaction.AuthorizedDate,
                        transaction.MerchantName,
                        transaction.Name,
                        transaction.CategoryPrimary,
                        transaction.CategoryDetailed,
                        transaction.Pending,
                    }
                );
                await FactClaims.AssertAsync(
                    core,
                    householdId,
                    subjectId,
                    "finance",
                    $"transaction|{transaction.PlaidTransactionId}",
                    value,
                    "portal",
                    $"portal:{plaidItemId}:{transaction.PlaidTransactionId}",
                    assertedAt: transaction.IngestedAt,
                    cancellationToken: ct
                );
            }
            foreach (var removedId in page.RemovedTransactionIds)
            {
                var source = $"portal:{plaidItemId}:{removedId}";
                var importedClaim = await core.FactClaims.FirstOrDefaultAsync(
                    c =>
                        c.HouseholdId == householdId
                        && c.SubjectId == subjectId
                        && c.Lens == "finance"
                        && c.FactKey == $"transaction|{removedId}"
                        && c.Source == source
                        && c.ClaimStatus == "active"
                        && c.IsEffective
                        && !core.FactClaims.Any(stopped =>
                            stopped.SupersedesId == c.Id && stopped.ClaimStatus == "stopped"
                        ),
                    ct
                );
                if (importedClaim is not null)
                    await FactClaims.StopClaimAsync(
                        core,
                        importedClaim.Id,
                        $"portal-removal:{plaidItemId}:{removedId}:{run.Id}",
                        cancellationToken: ct
                    );
            }
        }

        run.FinishedAt = DateTimeOffset.UtcNow;
        run.Outcome = "succeeded";
        // Saved in the same step as the transaction changes it describes, so the append-only log and the data cannot disagree.
        db.ChangeLog.Add(
            new FinanceChangeLogEntry
            {
                Action = "sync",
                Kind = "ingest_run",
                RecordId = run.Id,
                SubjectId = subjectId,
                After = JsonSerializer.Serialize(
                    new
                    {
                        run.Id,
                        plaidItemId,
                        run.Added,
                        run.Modified,
                        run.Removed,
                        accounts = accounts.Count,
                    }
                ),
                Actor = actor,
                Origin = who.Origin,
                RequestId = who.RequestId,
            }
        );
        await db.SaveChangesAsync(ct);
        return run;
    }

    private static async Task UpsertAccountAsync(
        FinanceDbContext db,
        Guid householdId,
        Guid subjectId,
        Guid plaidItemId,
        SourceAccount a,
        string actor,
        AuditContext.Identity who,
        CancellationToken ct
    )
    {
        var existing = await db.Accounts.FirstOrDefaultAsync(
            x => x.PlaidAccountId == a.AccountId,
            ct
        );
        if (existing is null)
        {
            db.Accounts.Add(
                new FinanceAccount
                {
                    HouseholdId = householdId,
                    SubjectId = subjectId,
                    PlaidItemId = plaidItemId,
                    PlaidAccountId = a.AccountId,
                    Name = a.Name,
                    OfficialName = a.OfficialName,
                    Mask = a.Mask,
                    Type = a.Type,
                    Subtype = a.Subtype,
                    CurrentBalance = a.CurrentBalance,
                    AvailableBalance = a.AvailableBalance,
                    IsoCurrencyCode = a.IsoCurrencyCode,
                }
            );
        }
        else
        {
            // Balances are overwritten in place, so each change is kept in the log with the figures it replaced.
            if (
                existing.CurrentBalance != a.CurrentBalance
                || existing.AvailableBalance != a.AvailableBalance
            )
                db.ChangeLog.Add(
                    new FinanceChangeLogEntry
                    {
                        Action = "balance",
                        Kind = "account",
                        RecordId = existing.Id,
                        SubjectId = subjectId,
                        Before = JsonSerializer.Serialize(
                            new { existing.CurrentBalance, existing.AvailableBalance }
                        ),
                        After = JsonSerializer.Serialize(
                            new { a.CurrentBalance, a.AvailableBalance }
                        ),
                        Actor = actor,
                        Origin = who.Origin,
                        RequestId = who.RequestId,
                    }
                );
            existing.Name = a.Name;
            existing.OfficialName = a.OfficialName;
            existing.Mask = a.Mask;
            existing.Type = a.Type;
            existing.Subtype = a.Subtype;
            existing.CurrentBalance = a.CurrentBalance;
            existing.AvailableBalance = a.AvailableBalance;
            existing.IsoCurrencyCode = a.IsoCurrencyCode;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// Makes the stored positions of one item match a complete snapshot: one row per account and security, updated in place, with
    /// the replaced figures kept in the change log. Positions absent from the snapshot are marked removed. A repeat changes
    /// nothing. For a holdings run, <paramref name="run"/>'s Added/Modified/Removed count positions.
    /// </summary>
    private static async Task MergeHoldingsAsync(
        FinanceDbContext db,
        IngestRun run,
        IReadOnlyDictionary<string, Guid> accountIdByPlaidId,
        IReadOnlyList<SourceHolding> holdings,
        string actor,
        AuditContext.Identity who,
        CancellationToken ct
    )
    {
        var unknown = holdings.Count(h => !accountIdByPlaidId.ContainsKey(h.AccountId));
        if (unknown > 0)
            throw new ToolException(
                $"Plaid returned {unknown} holding(s) for an account it did not list. The last holdings snapshot was kept; run sync_finance_item again."
            );

        var accountIds = accountIdByPlaidId.Values.ToList();
        var existing = await db
            .Holdings.Where(h => accountIds.Contains(h.FinanceAccountId))
            .ToDictionaryAsync(h => (h.FinanceAccountId, h.PlaidSecurityId), ct);
        var now = DateTimeOffset.UtcNow;
        var reported = new HashSet<(Guid, string)>();

        void Record(string action, InvestmentHolding row, string? before) =>
            db.ChangeLog.Add(
                new FinanceChangeLogEntry
                {
                    Action = action,
                    Kind = "holding",
                    RecordId = row.Id,
                    SubjectId = run.SubjectId,
                    Before = before,
                    After = JsonSerializer.Serialize(Figures(row)),
                    Actor = actor,
                    Origin = who.Origin,
                    RequestId = who.RequestId,
                }
            );

        // Some institutions report one security in an account as several lots; they are one position here.
        foreach (var lots in holdings.GroupBy(h => (h.AccountId, h.SecurityId)))
        {
            var first = lots.First();
            var key = (accountIdByPlaidId[first.AccountId], first.SecurityId);
            reported.Add(key);
            var isNew = !existing.TryGetValue(key, out var row);
            row ??= new InvestmentHolding
            {
                HouseholdId = run.HouseholdId,
                SubjectId = run.SubjectId,
                FinanceAccountId = key.Item1,
                PlaidSecurityId = first.SecurityId,
            };
            var before = JsonSerializer.Serialize(Figures(row));
            var wasRemoved = row.RemovedAt is not null;
            row.Name = Limit(first.Name, 200);
            row.Ticker = Limit(first.Ticker, 50);
            row.SecurityType = Limit(first.SecurityType, 50);
            // Rounded to the column scales so an unchanged figure compares equal on the next sync. A missing lot makes the total missing.
            row.Quantity = Round(Total(lots.Select(l => l.Quantity)), 10);
            row.MarketValue = Round(Total(lots.Select(l => l.MarketValue)), 2);
            row.Price = Round(lots.All(l => l.Price == first.Price) ? first.Price : null, 10);
            row.PriceAsOf = lots.Min(l => l.PriceAsOf);
            row.IsoCurrencyCode = first.IsoCurrencyCode;
            row.RemovedAt = null;
            if (isNew)
            {
                row.UpdatedAt = now;
                db.Holdings.Add(row);
                Record("add", row, null);
                run.Added++;
            }
            else if (wasRemoved || before != JsonSerializer.Serialize(Figures(row)))
            {
                row.UpdatedAt = now;
                Record("update", row, before);
                run.Modified++;
            }
        }

        foreach (var (key, row) in existing)
        {
            if (reported.Contains(key) || row.RemovedAt is not null)
                continue;
            var before = JsonSerializer.Serialize(Figures(row));
            row.RemovedAt = now;
            Record("remove", row, before);
            run.Removed++;
        }
    }

    // Trailing zeros differ between a stored numeric and a parsed one, so figures are normalized before they are compared.
    private static object Figures(InvestmentHolding h) =>
        new
        {
            h.Name,
            h.Ticker,
            h.SecurityType,
            Quantity = h.Quantity / 1.0000000000000000000000000000m,
            Price = h.Price / 1.0000000000000000000000000000m,
            h.PriceAsOf,
            MarketValue = h.MarketValue / 1.0000000000000000000000000000m,
            h.IsoCurrencyCode,
        };

    private static decimal? Total(IEnumerable<decimal?> values) =>
        values.Aggregate((decimal?)0m, (sum, value) => sum + value);

    private static decimal? Round(decimal? value, int places) =>
        value is { } v ? Math.Round(v, places, MidpointRounding.AwayFromZero) : null;

    private static string? Limit(string? value, int length) =>
        value is null || value.Length <= length ? value : value[..length];

    /// <summary>
    /// Applies one sync page's added/modified/removed batch to <see cref="FinanceTransaction">FinanceTransaction</see>,
    /// idempotently, using the <c>Version</c>/<c>IsCurrent</c>/<c>SupersededAt</c> scheme (mirrors <c>HealthResource</c>,
    /// ADR-0010: "preserve corrections instead of silently overwriting"). Increments <paramref name="run"/>'s
    /// Added/Modified/Removed counters as it goes.
    /// </summary>
    private static async Task MergeTransactionsAsync(
        FinanceDbContext db,
        Guid householdId,
        Guid subjectId,
        IngestRun run,
        IReadOnlyDictionary<string, Guid> accountIdByPlaidId,
        SyncPage page,
        CancellationToken ct
    )
    {
        var ids = page
            .Added.Concat(page.Modified)
            .Select(t => t.TransactionId)
            .Concat(page.RemovedTransactionIds)
            .Distinct()
            .ToList();
        var existing = await db
            .Transactions.Where(t => ids.Contains(t.PlaidTransactionId))
            .ToListAsync(ct);
        var seen = existing.Select(t => t.PlaidTransactionId).ToHashSet();
        var current = existing.Where(t => t.IsCurrent).ToDictionary(t => t.PlaidTransactionId);
        var warnings = new List<string>();
        var now = DateTimeOffset.UtcNow;

        FinanceTransaction? Build(SourceTransaction s, int version)
        {
            if (!accountIdByPlaidId.TryGetValue(s.AccountId, out var accountId))
            {
                warnings.Add(
                    $"Skipped transaction {s.TransactionId}: unknown account {s.AccountId}."
                );
                return null;
            }
            return new FinanceTransaction
            {
                HouseholdId = householdId,
                SubjectId = subjectId,
                FinanceAccountId = accountId,
                PlaidTransactionId = s.TransactionId,
                Version = version,
                IsCurrent = true,
                Amount = s.Amount,
                IsoCurrencyCode = s.IsoCurrencyCode,
                Date = s.Date,
                AuthorizedDate = s.AuthorizedDate,
                MerchantName = s.MerchantName,
                Name = s.Name,
                CategoryPrimary = s.CategoryPrimary,
                CategoryDetailed = s.CategoryDetailed,
                Pending = s.Pending,
                IngestRunId = run.Id,
                IngestedAt = now,
            };
        }

        void Insert(FinanceTransaction row)
        {
            db.Transactions.Add(row);
            current[row.PlaidTransactionId] = row;
            seen.Add(row.PlaidTransactionId);
        }

        foreach (var s in page.Added)
        {
            // A transaction we already hold (current, superseded or removed) means this page is a replay, not a new transaction.
            if (seen.Contains(s.TransactionId))
                continue;
            if (Build(s, 1) is { } row)
            {
                Insert(row);
                run.Added++;
            }
        }

        foreach (var s in page.Modified)
        {
            if (!current.TryGetValue(s.TransactionId, out var old))
            {
                // Modified for a transaction we never held as current: only insert it when it was never seen at all.
                if (!seen.Contains(s.TransactionId) && Build(s, 1) is { } fresh)
                {
                    Insert(fresh);
                    run.Added++;
                }
                continue;
            }
            if (Build(s, old.Version + 1) is not { } next)
                continue;
            if (SameContent(old, next))
                continue;
            old.IsCurrent = false;
            old.SupersededAt = now;
            Insert(next);
            run.Modified++;
        }

        foreach (var id in page.RemovedTransactionIds)
        {
            if (!current.TryGetValue(id, out var old))
                continue;
            old.IsCurrent = false;
            old.SupersededAt = now;
            current.Remove(id);
            run.Removed++;
        }

        run.Warnings = JsonSerializer.Serialize(warnings);
    }

    private static bool SameContent(FinanceTransaction a, FinanceTransaction b) =>
        a.FinanceAccountId == b.FinanceAccountId
        && a.Amount == b.Amount
        && a.IsoCurrencyCode == b.IsoCurrencyCode
        && a.Date == b.Date
        && a.AuthorizedDate == b.AuthorizedDate
        && a.MerchantName == b.MerchantName
        && a.Name == b.Name
        && a.CategoryPrimary == b.CategoryPrimary
        && a.CategoryDetailed == b.CategoryDetailed
        && a.Pending == b.Pending;
}
