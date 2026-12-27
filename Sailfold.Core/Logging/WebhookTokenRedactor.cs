using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace Sailfold.Core.Logging;

/// <summary>
/// Removes the token from a webhook delivery's address in every log property. The token is part of the path, which the web
/// server and the request's logging scope put on log events that no code of ours writes.
/// </summary>
public sealed partial class WebhookTokenRedactor : ILogEventEnricher
{
    /// <inheritdoc />
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        List<LogEventProperty>? changed = null;
        foreach (var (name, value) in logEvent.Properties)
        {
            if (value is not ScalarValue { Value: { } raw } || raw.ToString() is not { } text || !Token().IsMatch(text))
                continue;
            (changed ??= []).Add(new LogEventProperty(name, new ScalarValue(Redact(text))));
        }
        foreach (var property in changed ?? [])
            logEvent.AddOrUpdateProperty(property);
    }

    /// <summary>Replaces a webhook token in a path or address with <c>[token]</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text without the token.</returns>
    public static string Redact(string text) => Token().Replace(text, "${route}[token]");

    [GeneratedRegex(@"(?<route>/api/webhooks/inbound/)(?!\[token\]|\{token\})[^/?#\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex Token();
}
