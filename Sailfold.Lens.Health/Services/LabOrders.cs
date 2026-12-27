using System.Globalization;
using System.Text.Json;
using Sailfold.Lens.Health.Models;

namespace Sailfold.Lens.Health.Services;

/// <summary>
/// Reads laboratory orders stored as FHIR R4 <c>ServiceRequest</c> resources. An order is its own record: it is never
/// created from a result or a visit note, and only an explicit reference or identifier links a result to it.
/// </summary>
public static class LabOrders
{
    /// <summary>The FHIR resource type that holds an order.</summary>
    public const string ResourceType = "ServiceRequest";

    /// <summary>Last URL segment of the GuardianEye extension that carries an order's expiry date.</summary>
    public const string ExpiryExtension = "order-expires";

    /// <summary>Whether the order still waits on something: not stopped, completed, revoked or entered in error.</summary>
    /// <param name="order">A current <c>ServiceRequest</c> record.</param>
    /// <returns>False once the source or the person who entered it has closed the order.</returns>
    public static bool IsOpen(HealthResource order)
    {
        if (order.ClaimStatus != "current")
            return false;
        using var document = JsonDocument.Parse(order.Resource);
        return Text(document.RootElement, "status")
            is not ("completed" or "revoked" or "entered-in-error");
    }

    /// <summary>
    /// Finds the results that name this order, either by a <c>basedOn</c> reference from the same provider or by a
    /// <c>basedOn</c> identifier whose system and value equal the order's. Test names are never compared.
    /// </summary>
    /// <param name="order">A current <c>ServiceRequest</c> record.</param>
    /// <param name="candidates">Current records for the same person, already filtered to what the caller may see.</param>
    /// <returns>The linked <c>Observation</c> and <c>DiagnosticReport</c> records.</returns>
    public static IReadOnlyList<HealthResource> LinkedResults(
        HealthResource order,
        IEnumerable<HealthResource> candidates
    )
    {
        using var document = JsonDocument.Parse(order.Resource);
        var identifiers = Identifiers(document.RootElement).ToHashSet();
        var reference = $"{ResourceType}/{order.FhirId}";
        return candidates
            .Where(r =>
                r.SubjectId == order.SubjectId
                && r.ResourceType is "Observation" or "DiagnosticReport"
                && IsBasedOn(r, order, reference, identifiers)
            )
            .ToList();
    }

    /// <summary>The last date to have the test done: the end of the requested window, or the single requested date.</summary>
    /// <param name="order">The <c>ServiceRequest</c> JSON object.</param>
    /// <returns>The date, or null when the order gives none.</returns>
    public static DateOnly? PerformBy(JsonElement order) =>
        order.TryGetProperty("occurrencePeriod", out var period)
            ? Date(Text(period, "end"))
            : Date(Text(order, "occurrenceDateTime"));

    /// <summary>The expiry date, when the source or the person supplied one.</summary>
    /// <param name="order">The <c>ServiceRequest</c> JSON object.</param>
    /// <returns>The date, or null when none was supplied.</returns>
    public static DateOnly? Expires(JsonElement order)
    {
        foreach (var extension in Items(order, "extension"))
            if (
                Text(extension, "url")?.EndsWith("/" + ExpiryExtension, StringComparison.Ordinal)
                == true
            )
                return Date(Text(extension, "valueDate"));
        return null;
    }

    /// <summary>Summarizes one order using only what its record says; an absent detail stays null or empty.</summary>
    /// <param name="order">The <c>ServiceRequest</c> JSON object.</param>
    /// <returns>The details a person needs to act on the order.</returns>
    public static LabOrderDetails Details(JsonElement order) =>
        new(
            Text(order, "status") ?? "unknown",
            Items(order, "orderDetail")
                .Select(ConceptText)
                .OfType<string>()
                .ToList(),
            Date(Text(order, "authoredOn")),
            order.TryGetProperty("occurrencePeriod", out var period)
                ? Date(Text(period, "start"))
                : null,
            PerformBy(order),
            Expires(order),
            order.TryGetProperty("requester", out var requester) ? Text(requester, "display") : null,
            Displays(order, "performer"),
            Displays(order, "locationReference"),
            Text(order, "patientInstruction"),
            Items(order, "note").Select(n => Text(n, "text")).OfType<string>().ToList(),
            Identifiers(order).Select(i => i.Value).ToList()
        );

    private static bool IsBasedOn(
        HealthResource result,
        HealthResource order,
        string reference,
        HashSet<(string System, string Value)> identifiers
    )
    {
        using var document = JsonDocument.Parse(result.Resource);
        var root = document.RootElement;
        if (Text(root, "status") is "entered-in-error" or "cancelled")
            return false;
        // A resource id is only unique on the server that issued it, so a reference counts within one provider.
        var sameSource = order.ProviderId is null || order.ProviderId == result.ProviderId;
        return Items(root, "basedOn")
            .Any(b =>
                (
                    sameSource
                    && Text(b, "reference") is { } target
                    && (
                        target == reference
                        || target.EndsWith("/" + reference, StringComparison.Ordinal)
                    )
                )
                || (
                    b.TryGetProperty("identifier", out var identifier)
                    && Identifier(identifier) is { } pair
                    && identifiers.Contains(pair)
                )
            );
    }

    private static IEnumerable<(string System, string Value)> Identifiers(JsonElement order)
    {
        foreach (var identifier in Items(order, "identifier"))
            if (Identifier(identifier) is { } pair)
                yield return pair;
        if (
            order.TryGetProperty("requisition", out var requisition)
            && Identifier(requisition) is { } group
        )
            yield return group;
    }

    // A value without a system is only a local number, so it links nothing.
    private static (string System, string Value)? Identifier(JsonElement identifier) =>
        Text(identifier, "system") is { Length: > 0 } system
        && Text(identifier, "value") is { Length: > 0 } value
            ? (system, value)
            : null;

    private static List<string> Displays(JsonElement order, string name) =>
        Items(order, name).Select(i => Text(i, "display")).OfType<string>().ToList();

    private static string? ConceptText(JsonElement concept) =>
        Text(concept, "text")
        ?? Items(concept, "coding").Select(c => Text(c, "display")).FirstOrDefault(d => d != null);

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateOnly? Date(string? value) =>
        value is { Length: >= 10 }
        && DateOnly.TryParseExact(
            value[..10],
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date
        )
            ? date
            : null;
}

/// <summary>What one laboratory order says, without interpretation.</summary>
/// <param name="Status">The FHIR request status; <c>unknown</c> when nobody stated one.</param>
/// <param name="Tests">The tests listed inside a panel order.</param>
/// <param name="OrderedOn">When the order was written.</param>
/// <param name="PerformFrom">Start of the requested window.</param>
/// <param name="PerformBy">End of the requested window.</param>
/// <param name="ExpiresOn">When the order expires.</param>
/// <param name="OrderedBy">The ordering practitioner or organization.</param>
/// <param name="Performers">The performing laboratory.</param>
/// <param name="Locations">Where to have the specimen collected.</param>
/// <param name="Preparation">Preparation instructions such as fasting, as supplied.</param>
/// <param name="Notes">Other notes, such as specimen requirements.</param>
/// <param name="Identifiers">Order or requisition numbers that carry a naming system.</param>
public sealed record LabOrderDetails(
    string Status,
    IReadOnlyList<string> Tests,
    DateOnly? OrderedOn,
    DateOnly? PerformFrom,
    DateOnly? PerformBy,
    DateOnly? ExpiresOn,
    string? OrderedBy,
    IReadOnlyList<string> Performers,
    IReadOnlyList<string> Locations,
    string? Preparation,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Identifiers
);
