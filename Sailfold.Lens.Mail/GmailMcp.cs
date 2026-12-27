using System.Net;
using System.Text.Json;
using Sailfold.Core.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Serilog;

namespace Sailfold.Lens.Mail;

/// <summary>Calls one tool on Google's Gmail MCP server as the mailbox whose access token is given.</summary>
public interface IGmailMcp
{
    /// <summary>Calls a tool and returns its JSON result.</summary>
    /// <param name="accessToken">The mailbox's access token.</param>
    /// <param name="tool">The Gmail MCP tool name.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The result.</returns>
    Task<JsonElement> CallAsync(
        string accessToken,
        string tool,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct
    );
}

/// <summary>
/// The Gmail MCP server's endpoint for hosts without form elicitation, which also leaves out its send tools. GuardianEye only ever
/// calls the read tools in <see cref="MailboxService">MailboxService</see>, so no other Google tool is reachable by a caller.
/// </summary>
/// <param name="http">A client that does not follow redirects.</param>
public sealed class GmailMcp(HttpClient http) : IGmailMcp
{
    private static readonly Uri Endpoint = new("https://gmailmcp.googleapis.com/mcp/v1self");

    /// <inheritdoc />
    public async Task<JsonElement> CallAsync(
        string accessToken,
        string tool,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct
    )
    {
        try
        {
            var transport = new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = Endpoint,
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string>
                    {
                        ["Authorization"] = $"Bearer {accessToken}",
                    },
                },
                http,
                loggerFactory: null,
                ownsHttpClient: false
            );
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);
            var result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
            return Read(tool, result);
        }
        catch (McpException ex)
        {
            // The protocol error text comes from Google and can repeat the search, so only its type is kept.
            Log.Warning("Gmail MCP {Tool} failed with {Error}", tool, ex.GetType().Name);
            throw new ToolException(
                $"Google's Gmail service rejected {tool} ({ex.GetType().Name}). Next step: check the search text or message id and try again."
            );
        }
        catch (HttpRequestException ex)
        {
            Log.Warning("Gmail MCP {Tool} failed with HTTP status {Status}", tool, ex.StatusCode);
            var next = ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "the household administrator should check that the Gmail MCP API is enabled and that the OAuth client has 'Use this client for an AI-powered agent' selected (docs/operations.md), then connect the mailbox again"
                : "try again in a few minutes";
            throw new ToolException(
                $"Google's Gmail service could not be called (HTTP {(int?)ex.StatusCode}). Next step: {next}.",
                ex
            );
        }
    }

    /// <summary>Takes the JSON out of a tool result, from its structured content or else its first text block.</summary>
    /// <param name="tool">The tool name, for messages.</param>
    /// <param name="result">The result.</param>
    /// <returns>The JSON.</returns>
    /// <exception cref="ToolException">The tool reported an error or returned no JSON.</exception>
    internal static JsonElement Read(string tool, CallToolResult result)
    {
        if (result.IsError != true)
        {
            if (result.StructuredContent is { ValueKind: JsonValueKind.Object } structured)
                return structured;
            if (result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text is { } text)
            {
                try
                {
                    using var json = JsonDocument.Parse(text);
                    return json.RootElement.Clone();
                }
                catch (JsonException)
                { /* reported below */
                }
            }
        }
        // Google's error text can repeat the search or an address, so it is not passed on or logged.
        Log.Warning("Gmail MCP {Tool} returned an error or an unreadable result", tool);
        throw new ToolException(
            $"Google's Gmail service rejected {tool} or returned an unreadable result. Next step: check the search text or message id and try again."
        );
    }
}
