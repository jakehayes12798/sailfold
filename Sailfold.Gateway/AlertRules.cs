using Sailfold.Core;
using System.Globalization;
using Sailfold.Data;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Gateway;

/// <summary>What one evaluation of the alert rules found.</summary>
/// <param name="Current">Conditions that hold now, each with one alert.</param>
/// <param name="Resolved">Alerts completed because their condition no longer holds.</param>
internal sealed record AlertRuleResult(int Current, int Resolved);

/// <summary>
/// Deterministic rules over operational state that no Lens records as a care reminder: a health connection that is not
/// syncing and a health share that is about to expire. Each condition becomes one event in the shared reminder store, so
/// the Activity feed, its access rule and push delivery apply unchanged. The rules only read their sources.
/// </summary>
internal sealed class AlertRules(
    IDbContextFactory<CoreDbContext> coreFactory,
    IDbContextFactory<HealthDbContext> healthFactory,
    CareReminderService reminders,
    TimeProvider time
)
{
    /// <summary>The item kind of a stale or disconnected health connection.</summary>
    internal const string StaleSync = "stale-sync";

    /// <summary>The item kind of a health share close to its expiry.</summary>
    internal const string ShareExpiring = "share-expiring";

    /// <summary>How long an active connection may go without a sync before it is stale.</summary>
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromDays(3);

    /// <summary>How long before a share expires its owner is told.</summary>
    internal static readonly TimeSpan ExpiryNotice = TimeSpan.FromDays(7);

    // Both rules are about one person's health data, so they use the owner-only Health visibility rule.
    private const string Domain = "health";

    /// <summary>Returns the record an alert is about, read from its event key.</summary>
    /// <param name="itemKind">The event's item kind.</param>
    /// <param name="eventKey">The event's source identity.</param>
    /// <returns>The source kind and ID, or null when the event is not an alert.</returns>
    internal static (string Kind, Guid Id)? Source(string itemKind, string eventKey)
    {
        var kind = itemKind switch
        {
            StaleSync => "health-connection",
            ShareExpiring => "access-grant",
            _ => null,
        };
        var parts = eventKey.Split(':');
        return kind is not null && parts.Length == 3 && Guid.TryParse(parts[1], out var id)
            ? (kind, id)
            : null;
    }

    /// <summary>Creates or refreshes an alert for every condition that holds and completes the others.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>How many conditions hold and how many alerts were resolved.</returns>
    internal async Task<AlertRuleResult> EvaluateAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var due = new List<CareDueEvent>();
        await using (var health = await healthFactory.CreateDbContextAsync(cancellationToken))
        {
            var staleBefore = now - StaleAfter;
            var connections = await health
                .HealthConnections.AsNoTracking()
                .Where(c =>
                    c.Status == HealthConnection.NeedsReconnect
                    || (
                        c.Status == HealthConnection.Active
                        && (c.LastSyncedAt ?? c.ConnectedAt) < staleBefore
                    )
                )
                .ToListAsync(cancellationToken);
            foreach (var connection in connections)
            {
                var last = connection.LastSyncedAt ?? connection.ConnectedAt;
                // Each condition and last sync is its own episode, so a resolved alert cannot hide a later one.
                var reconnect = connection.Status == HealthConnection.NeedsReconnect;
                // The provider's name and error text stay out of the label, which can reach a phone.
                due.Add(
                    new(
                        connection.SubjectId,
                        Domain,
                        $"{StaleSync}:{connection.Id:N}:{(reconnect ? "reconnect" : "quiet")}-{last.UtcTicks}",
                        StaleSync,
                        reconnect
                            ? "A connected health record needs you to sign in again"
                            : $"A connected health record has not synced since {Day(last)}",
                        time.DateOf(last + StaleAfter)
                    )
                );
            }
        }

        await using (var core = await coreFactory.CreateDbContextAsync(cancellationToken))
        {
            var noticeUntil = now + ExpiryNotice;
            var shares = await core
                .AccessGrants.AsNoTracking()
                .Where(g =>
                    g.Domain == Domain
                    && g.RevokedAt == null
                    && g.ExpiresAt > now
                    && g.ExpiresAt <= noticeUntil
                )
                .ToListAsync(cancellationToken);
            foreach (var share in shares)
                due.Add(
                    new(
                        share.SubjectId,
                        Domain,
                        $"{ShareExpiring}:{share.Id:N}:{share.ExpiresAt!.Value.UtcTicks}",
                        ShareExpiring,
                        $"A health data share expires on {Day(share.ExpiresAt.Value)}",
                        time.DateOf(share.ExpiresAt.Value)
                    )
                );
        }

        foreach (var alert in due)
            await reminders.EnsureAsync(alert, cancellationToken);

        var keys = due.Select(a => a.EventKey).ToList();
        List<Guid> cleared;
        await using (var core = await coreFactory.CreateDbContextAsync(cancellationToken))
            cleared = await core
                .CareReminders.AsNoTracking()
                .Where(r =>
                    r.Domain == Domain
                    && (r.ItemKind == StaleSync || r.ItemKind == ShareExpiring)
                    && r.Status == CareReminder.Active
                    && !keys.Contains(r.EventKey)
                )
                .Select(r => r.Id)
                .ToListAsync(cancellationToken);
        foreach (var id in cleared)
            await reminders.SetStatusAsync(Domain, id, CareReminder.Completed, cancellationToken);
        return new(due.Count, cleared.Count);
    }

    private string Day(DateTimeOffset value) =>
        time.DateOf(value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Evaluates the alert rules and refreshes care reminders on a schedule, outside any interactive request.</summary>
internal sealed class AlertRuleWorker(
    AlertRules rules,
    CareReminderRefresh refresh,
    LiabilityLedger liabilities,
    IDbContextFactory<FinanceDbContext> financeFactory,
    TimeProvider time,
    ILogger<AlertRuleWorker> logger
) : PeriodicWorker(time, logger, TimeSpan.FromHours(1))
{
    /// <inheritdoc />
    protected override string FailureHelp =>
        "Alerts and care reminders were not updated. Check the database connection and that the core, Health and Pets migrations are applied.";

    /// <inheritdoc />
    protected override async Task RunPassAsync(CancellationToken cancellationToken)
    {
        var result = await rules.EvaluateAsync(cancellationToken);
        if (result.Resolved > 0)
            logger.LogInformation(
                "Alert rules: {Current} conditions hold, {Resolved} resolved.",
                result.Current,
                result.Resolved
            );
        await refresh.RunAsync(cancellationToken);
        await liabilities.IndexPendingReportsAsync(financeFactory, logger, cancellationToken);
    }
}
