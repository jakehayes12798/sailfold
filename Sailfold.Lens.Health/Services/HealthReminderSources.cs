using System.Globalization;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Health.Services;

/// <summary>
/// The one mapping from Health records to care reminder events, used by the read tools and by the Gateway's scheduled
/// pass that stores reminders whether or not anyone who may write has read them.
/// </summary>
public static class HealthReminderSources
{
    /// <summary>Returns the people with a current record that can be due.</summary>
    /// <param name="db">The Health context.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The subject ids.</returns>
    public static async Task<IReadOnlyList<Guid>> SubjectsAsync(
        HealthDbContext db,
        CancellationToken cancellationToken = default
    ) =>
        await db
            .Resources.AsNoTracking()
            .Where(r =>
                r.IsCurrent
                && (
                    r.ResourceType == "Immunization"
                    || r.ResourceType == "MedicationRequest"
                    || r.ResourceType == "MedicationStatement"
                    || r.ResourceType == LabOrders.ResourceType
                )
            )
            .Select(r => r.SubjectId)
            .Distinct()
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Returns every reminder event of one person, whatever the sensitivity of its record. For storing reminders only:
    /// a caller's reach still decides what a read tool shows.
    /// </summary>
    /// <param name="db">The Health context.</param>
    /// <param name="subjectId">The person.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The due events.</returns>
    public static async Task<IReadOnlyList<CareDueEvent>> DueEventsAsync(
        HealthDbContext db,
        Guid subjectId,
        CancellationToken cancellationToken = default
    )
    {
        var resources = await db
            .Resources.AsNoTracking()
            .Where(r => r.SubjectId == subjectId && r.IsCurrent)
            .ToListAsync(cancellationToken);
        return Open(resources).Select(r => ToDueEvent(r, ExplicitDueDate(r.Resource))).ToList();
    }

    // An order that is closed or already has a linked result needs no follow-up.
    internal static List<HealthResource> Open(IReadOnlyList<HealthResource> resources) =>
        resources
            .Where(r =>
                IsDueItem(r.ResourceType)
                && (
                    r.ResourceType != LabOrders.ResourceType
                    || (LabOrders.IsOpen(r) && LabOrders.LinkedResults(r, resources).Count == 0)
                )
            )
            .ToList();

    private const string Domain = "health";

    internal static bool IsDueItem(string resourceType) =>
        resourceType
            is "Immunization"
                or "MedicationRequest"
                or "MedicationStatement"
                or LabOrders.ResourceType;

    internal static CareDueEvent ToDueEvent(
        HealthResource resource,
        DateOnly? dueOn
    ) =>
        new(
            resource.SubjectId,
            Domain,
            EventKey(resource),
            resource.ResourceType switch
            {
                "Immunization" => "vaccination",
                LabOrders.ResourceType => "lab-order",
                _ => "medication",
            },
            string.IsNullOrWhiteSpace(resource.Display) ? resource.ResourceType : resource.Display,
            dueOn
        );

    internal static string EventKey(HealthResource resource) =>
        resource.ProviderId is { } providerId
            ? ProviderIdentities.ReminderKeyPrefix(resource.SubjectId, providerId)
                + $"{resource.ResourceType}:{resource.FhirId}"
            : $"health-resource:{resource.SubjectId:N}:{resource.SourceDocumentId?.ToString("N") ?? "local"}:{resource.ResourceType}:{resource.FhirId}";

    internal static DateOnly? ExplicitDueDate(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (
            root.TryGetProperty("resourceType", out var type)
            && type.GetString() == LabOrders.ResourceType
            && LabOrders.PerformBy(root) is { } performBy
        )
            return performBy;
        foreach (var name in new[] { "dueDate", "nextDueOn", "nextDoseDate" })
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                if (ParseExplicitDate(value.GetString()) is { } parsed)
                    return parsed;
            }
        if (
            root.TryGetProperty("extension", out var extensions)
            && extensions.ValueKind == JsonValueKind.Array
        )
            foreach (var extension in extensions.EnumerateArray())
            {
                if (!extension.TryGetProperty("url", out var urlValue))
                    continue;
                var url = urlValue.GetString() ?? "";
                var key = url[(url.LastIndexOf('/') + 1)..]
                    .Replace("_", "-", StringComparison.Ordinal)
                    .ToLowerInvariant();
                if (key is not ("due-date" or "next-due-on" or "next-dose-date"))
                    continue;
                foreach (var valueName in new[] { "valueDate", "valueDateTime" })
                    if (
                        extension.TryGetProperty(valueName, out var value)
                        && value.ValueKind == JsonValueKind.String
                    )
                    {
                        if (ParseExplicitDate(value.GetString()) is { } parsed)
                            return parsed;
                    }
            }
        return null;
    }

    private static DateOnly? ParseExplicitDate(string? value)
    {
        if (value is null)
            return null;
        var dateText = value.Length > 10 && value[10] == 'T' ? value[..10] : value;
        return DateOnly.TryParseExact(
            dateText,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date
        )
            ? date
            : null;
    }
}
