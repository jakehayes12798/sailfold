using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sailfold.Gateway.Admin;

/// <summary>
/// Decides what the admin explorer may show (ADR-0006). Columns are denied by default: only a column listed as visible in
/// <c>AdminColumns.txt</c> is ever read. Visible values are also scrubbed of anything that looks like a credential.
/// </summary>
internal static partial class AdminColumnPolicy
{
    /// <summary>What replaces a value that looks like a credential.</summary>
    internal const string Redacted = "[redacted]";

    /// <summary>
    /// A case-insensitive pattern, in the syntax PostgreSQL and .NET share, that matches every text
    /// <see cref="ScrubText">ScrubText</see> would change, and more. The explorer never compares a stored value that matches it.
    /// </summary>
    internal const string SecretHint =
        @"eyJ[A-Za-z0-9_-]{8,}\.|bearer\s|(access|public|link|processor)-(sandbox|development|production)-|PRIVATE KEY-----|[?&#](access_token|refresh_token|id_token|token|code|key|sig|signature|secret|password|authSig)=";

    private static readonly Lazy<IReadOnlyDictionary<string, bool>> Columns = new(Load);

    /// <summary>Every classified column, as <c>schema.table.Column</c>, with whether it may be shown.</summary>
    internal static IReadOnlyDictionary<string, bool> Classified => Columns.Value;

    /// <summary>Whether a column may be read. An unclassified column may not.</summary>
    /// <param name="table">The table as <c>schema.table</c>.</param>
    /// <param name="column">The column name.</param>
    /// <returns>True only for a column classified as visible.</returns>
    internal static bool IsVisible(string table, string column) =>
        Classified.TryGetValue($"{table}.{column}", out var visible) && visible;

    /// <summary>Whether a column or JSON property name suggests a credential.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when the name suggests a credential.</returns>
    internal static bool LooksSecretName(string name) => SecretName().IsMatch(name);

    /// <summary>Removes credential-looking parts of a text value.</summary>
    /// <param name="value">The stored text.</param>
    /// <returns>The text with each credential replaced by <see cref="Redacted">Redacted</see>.</returns>
    internal static string ScrubText(string value) =>
        SecretParameter().Replace(SecretValue().Replace(value, Redacted), "$1" + Redacted);

    /// <summary>Removes credentials from a JSON document: values under secret-looking names, and credential-looking strings.</summary>
    /// <param name="json">The stored JSON.</param>
    /// <returns>The scrubbed JSON, or a fully redacted string when it cannot be parsed.</returns>
    internal static string ScrubJson(string json)
    {
        try
        {
            return Scrub(JsonNode.Parse(json))?.ToJsonString() ?? "null";
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // A document that cannot be walked cannot be shown safely.
            return JsonSerializer.Serialize(Redacted);
        }
    }

    private static JsonNode? Scrub(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject map:
                // FHIR and similar documents carry a credential as { "name": "access_token", "value": "..." } too.
                var named = map.FirstOrDefault(p => p.Key is "name" or "key").Value is JsonValue n
                    && n.TryGetValue<string>(out var label)
                    && LooksSecretName(label);
                var copy = new JsonObject();
                foreach (var (name, child) in map)
                    copy[name] =
                        LooksSecretName(name) || named && name.StartsWith("value", StringComparison.OrdinalIgnoreCase)
                            ? Redacted
                            : Scrub(child);
                return copy;
            case JsonArray array:
                return new JsonArray([.. array.Select(Scrub)]);
            case JsonValue value when value.TryGetValue<string>(out var text):
                return ScrubText(text);
            default:
                return node?.DeepClone();
        }
    }

    private static IReadOnlyDictionary<string, bool> Load()
    {
        const string resource = "Admin.AdminColumns.txt";
        using var stream =
            typeof(AdminColumnPolicy).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(
                $"The embedded resource {resource} is missing from Sailfold.Gateway, so the admin explorer cannot tell which columns are safe. Rebuild the Gateway from a complete checkout."
            );
        using var reader = new StreamReader(stream);
        var columns = new Dictionary<string, bool>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].StartsWith('#'))
                continue;
            foreach (var column in parts.Skip(1))
                columns[$"{parts[0]}.{column.TrimStart('!')}"] = !column.StartsWith('!');
        }
        return columns;
    }

    [GeneratedRegex("token|secret|passw|passphrase|api[_-]?key|authorization|credential|cookie|private[_-]?key|code[_-]?verifier|session[_-]?hash|\\bpin\\b", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    // JSON Web Tokens, bearer headers, Plaid tokens and PEM private keys.
    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*|(?i:bearer)\s+[A-Za-z0-9._~+/=-]{16,}|(access|public|link|processor)-(sandbox|development|production)-[0-9a-f-]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|$)")]
    private static partial Regex SecretValue();

    // Credentials carried in a web address.
    [GeneratedRegex(@"([?&#](?:access_token|refresh_token|id_token|token|code|key|sig|signature|secret|password|authSig)=)[^&#\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretParameter();
}
