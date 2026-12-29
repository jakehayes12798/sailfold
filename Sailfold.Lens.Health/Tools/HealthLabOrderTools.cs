using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using static Sailfold.Lens.Health.Services.HealthReminderSources;

namespace Sailfold.Lens.Health.Tools;

/// <summary>Laboratory orders: what was ordered, what it needs and whether a linked result has arrived.</summary>
public partial class HealthTools
{
    private const string OrderCoverage =
        "Only orders imported into Sailfold or entered by hand are listed. No order here does not mean the provider never placed one: ask the ordering office for a copy.";

    private const string FollowUpMeaning =
        "needsFollowUp is a Sailfold reminder based on dates and missing linked results. It is not the provider's status and does not show that the order is still valid.";

    /// <summary>Lists a person's laboratory orders with linked results and local follow-up state.</summary>
    /// <param name="person">A person name or <c>me</c>.</param>
    /// <param name="includeClosed">Whether to include completed, revoked and stopped orders.</param>
    /// <param name="followUpAfterDays">Days after the order date before an unresulted order with no window is flagged.</param>
    /// <returns>The orders as JSON.</returns>
    [
        McpServerTool(Name = "get_lab_orders", ReadOnly = true),
        Description(
            "Lists laboratory and other test orders (FHIR ServiceRequest) for a person the caller may access: what was ordered, by whom, where, preparation such as fasting, status and history, linked results, and whether a local follow-up is due. Orders are separate from results. To record an order from a paper requisition, use add_self_reported_health_fact with a ServiceRequest. Use followUpReminderId with set_health_reminder_due_date, set_health_reminder_opt_in, complete_health_reminder or dismiss_health_reminder. followUpReminderId is null when no follow-up is needed, and also until the reminder is stored, which a caller who may only read can see; the gateway stores it within an hour."
        )
    ]
    public Task<string> GetLabOrders(
        string? person = null,
        bool includeClosed = true,
        int followUpAfterDays = 14
    ) =>
        ToolErrors.RunAsync("get_lab_orders", async () =>
        {
            if (followUpAfterDays is < 0 or > 3650)
                throw new ArgumentOutOfRangeException(
                    nameof(followUpAfterDays),
                    followUpAfterDays,
                    "followUpAfterDays must be between 0 and 3650. Choose a smaller number and retry."
                );
            var (subject, caller) = await access.ResolveAsync(person, "get_lab_orders");
            await using var db = await dbFactory.CreateDbContextAsync();
            var rows = (
                await db
                    .Resources.AsNoTracking()
                    .Where(r =>
                        r.SubjectId == subject.Id
                        && (
                            r.ResourceType == LabOrders.ResourceType
                            || r.ResourceType == "Observation"
                            || r.ResourceType == "DiagnosticReport"
                        )
                    )
                    .ToListAsync()
            )
                .Where(r => AccessService.Allows(subject.Reach, r.Sensitivity))
                .ToList();
            var providers = await db
                .Providers.AsNoTracking()
                .ToDictionaryAsync(p => p.Id, p => p.Name);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var current = rows.Where(r => r.IsCurrent).ToList();
            var mayStore = await MayStoreRemindersAsync(caller, subject);
            var orders = new List<object>();
            foreach (
                var order in current
                    .Where(r => r.ResourceType == LabOrders.ResourceType)
                    .OrderByDescending(r => r.EffectiveAt)
            )
            {
                var open = LabOrders.IsOpen(order);
                if (!open && !includeClosed)
                    continue;
                var linked = LabOrders.LinkedResults(order, current);
                using var document = JsonDocument.Parse(order.Resource);
                var details = LabOrders.Details(document.RootElement);
                CareReminder? reminder = null;
                if (open && linked.Count == 0)
                    reminder = (
                        await ReminderStore.ReadForSourcesAsync(
                            [ToDueEvent(order, ExplicitDueDate(order.Resource))],
                            mayStore
                        )
                    )[0];
                var deadline = reminder?.DueOn ?? details.PerformBy ?? details.ExpiresOn;
                var needsFollowUp =
                    reminder is { Status: CareReminder.Active }
                    && (
                        deadline is { } by
                            ? by < today
                            : details.OrderedOn is { } ordered
                                && ordered.AddDays(followUpAfterDays) <= today
                    );
                orders.Add(
                    new
                    {
                        recordId = order.Id,
                        test = order.Display,
                        code = order.Code,
                        codeSystem = order.CodeSystem,
                        details,
                        expired = open && details.ExpiresOn < today,
                        stopped = order.ClaimStatus == "stopped",
                        statusHistory = rows.Where(r =>
                                r.ResourceType == LabOrders.ResourceType
                                && r.FhirId == order.FhirId
                                && r.ProviderId == order.ProviderId
                            )
                            .OrderBy(r => r.Version)
                            .Select(r =>
                            {
                                using var version = JsonDocument.Parse(r.Resource);
                                return new
                                {
                                    r.Version,
                                    status = LabOrders.Details(version.RootElement).Status,
                                    r.AssertedAt,
                                };
                            })
                            .ToList(),
                        results = linked.Select(r => new
                        {
                            recordId = r.Id,
                            type = r.ResourceType,
                            test = r.Display,
                        }),
                        followUpReminderId = reminder is null ? null : StoredId(reminder),
                        followUp = reminder?.Status,
                        needsFollowUp,
                        provider = order.ProviderId is { } p
                            ? providers.GetValueOrDefault(p)
                            : null,
                        sourceKind = order.SourceKind,
                        sourceType = order.SourceType,
                        sourceRecordId = order.SourceRecordId,
                        lastImportedAt = order.IngestedAt,
                    }
                );
            }
            await access.LogReadAsync(caller, subject.Id, "get_lab_orders", orders.Count);
            return Ser(
                new
                {
                    person = subject.Name,
                    coverage = OrderCoverage,
                    followUpMeaning = FollowUpMeaning,
                    orders,
                }
            );
        });
}
