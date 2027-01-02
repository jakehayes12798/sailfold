using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sailfold.Gateway;

/// <summary>A question the local chat could not answer. The message names the cause and the next step.</summary>
/// <param name="message">What the member is told.</param>
/// <param name="inner">The underlying failure, for the log.</param>
internal sealed class LocalChatException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>One tool the model asked for.</summary>
/// <param name="Name">The tool's name.</param>
/// <param name="Arguments">Its arguments as the model wrote them.</param>
/// <param name="HasObjectArguments">Whether the model supplied a JSON object rather than an absent or invalid value.</param>
internal sealed record LocalToolRequest(string Name, JsonObject Arguments, bool HasObjectArguments = true);

/// <summary>One reply from the model: text, tool requests or both.</summary>
/// <param name="Message">The reply as received, to be sent back in the next request.</param>
/// <param name="Content">The text of the reply.</param>
/// <param name="ToolRequests">The tools it asked for.</param>
internal sealed record LocalChatReply(
    JsonObject Message,
    string Content,
    IReadOnlyList<LocalToolRequest> ToolRequests
);

/// <summary>Calls an Ollama server's chat API on this computer. Ollama's own API is used because it accepts the context length.</summary>
/// <param name="http">A client that follows no redirect and uses no proxy, so a request cannot leave this computer.</param>
/// <param name="options">The chat settings.</param>
internal sealed class LocalChatModel(HttpClient http, LocalChatOptions options)
{
    internal const string HttpClientName = "sailfold-local-chat";
    internal const int MaxResponseBytes = 1024 * 1024;

    /// <summary>
    /// Refuses a model the server runs somewhere else, such as a copy of a hosted model under a local name. Call it before
    /// any household data is sent.
    /// </summary>
    /// <param name="ct">Cancels the request.</param>
    /// <returns>A task that completes when the model runs on this computer.</returns>
    /// <exception cref="LocalChatException">The model is hosted elsewhere or the server could not describe it.</exception>
    internal async Task RequireLocalModelAsync(CancellationToken ct)
    {
        var model = await PostAsync("api/show", new JsonObject { ["model"] = options.Model }, ct);
        if (Set("remote_host") || Set("remote_model"))
            throw new LocalChatException(LocalChatOptions.CloudModel(options.Model) + " The guided questions still work.");

        bool Set(string name) =>
            model[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0;
    }

    /// <summary>Sends the conversation so far and returns the model's next reply.</summary>
    /// <param name="messages">The conversation.</param>
    /// <param name="tools">The offered tools, in Ollama's function format.</param>
    /// <param name="ct">Cancels the request.</param>
    /// <returns>The reply.</returns>
    /// <exception cref="LocalChatException">The server is stopped, refused the request or sent something unreadable.</exception>
    internal async Task<LocalChatReply> AskAsync(JsonArray messages, JsonArray tools, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = options.Model,
            ["messages"] = messages.DeepClone(),
            ["tools"] = tools.DeepClone(),
            ["stream"] = false,
            ["think"] = options.Think,
            ["options"] = new JsonObject
            {
                ["num_ctx"] = options.ContextLength,
                ["temperature"] = 0,
            },
        };
        var reply = await PostAsync("api/chat", body, ct);
        if (reply["message"] is not JsonObject message)
            throw Unreadable();
        var requests = new List<LocalToolRequest>();
        if (message["tool_calls"] is JsonArray calls)
            foreach (var call in calls)
            {
                if (
                    call?["function"] is not JsonObject function
                    || function["name"] is not JsonValue name
                    || !name.TryGetValue<string>(out var tool)
                )
                    throw Unreadable();
                requests.Add(
                    new LocalToolRequest(
                        tool,
                        function["arguments"] is JsonObject arguments
                            ? (JsonObject)arguments.DeepClone()
                            : [],
                        function["arguments"] is JsonObject
                    )
                );
            }
        var text = message["content"] is JsonValue value && value.TryGetValue<string>(out var said)
            ? said
            : "";
        return new LocalChatReply((JsonObject)message.DeepClone(), text.Trim(), requests);
    }

    private async Task<JsonObject> PostAsync(string path, JsonObject body, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(new Uri(options.Endpoint, path), content, ct);
            if (!response.IsSuccessStatusCode)
                throw new LocalChatException(
                    response.StatusCode == HttpStatusCode.NotFound
                        ? $"The model server at {options.Endpoint} has no model named '{options.Model}'. On the home computer run 'ollama pull {options.Model}', or set {LocalChatOptions.Section}:Model to a model 'ollama list' shows. The guided questions still work."
                        : $"The model server at {options.Endpoint} refused the question with HTTP {(int)response.StatusCode}. Check the Ollama log on the home computer, including whether '{options.Model}' supports tools. The guided questions still work."
                );
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject ?? throw Unreadable();
        }
        catch (JsonException ex)
        {
            throw Unreadable(ex);
        }
        catch (HttpRequestException ex)
        {
            throw new LocalChatException(
                $"The model server at {options.Endpoint} could not be reached or its reply was too large ({ex.HttpRequestError}). Start Ollama on the home computer and check {LocalChatOptions.Section}:Endpoint. The guided questions still work.",
                ex
            );
        }
    }

    private LocalChatException Unreadable(Exception? inner = null) =>
        new(
            $"The model server at {options.Endpoint} sent a reply that could not be read. Check that {LocalChatOptions.Section}:Endpoint points at Ollama. The guided questions still work.",
            inner
        );
}
