using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sailfold.Core.Tools;
using Sailfold.Lens.Pets.Tools;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>Answers a phone member's question about an authorized pet with the local model.</summary>
[McpServerToolType]
internal sealed class LocalPetAskTools(
    IHttpContextAccessor http,
    PetsTools pets,
    LocalChatModel model,
    LocalChatOptions options
)
{
    internal const string ToolName = "ask_local_about_pet";

    /// <summary>Answers one selected-pet question using only the bounded record projection.</summary>
    /// <param name="petId">The selected authorized pet's identifier.</param>
    /// <param name="question">The member's question about the selected pet.</param>
    /// <param name="history">Earlier exchanges kept on this device.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The answer and its selected-pet source.</returns>
    [McpServerTool(Name = ToolName, ReadOnly = true)]
    [Description("Answer one selected-pet question with the household's local model.")]
    public Task<string> Ask(Guid petId, string question, HostedPetTurn[]? history = null, CancellationToken ct = default) =>
        ToolErrors.RunAsync(ToolName, async () =>
        {
            _ = MobileSession.Require(http.HttpContext);
            return await PetQuestion.AnswerAsync(pets, petId, question, history,
                (prompt, thread, facts, cancellation) => AnswerAsync(model, options, prompt, thread, facts, cancellation),
                ct);
        });

    /// <summary>Calls the loopback transport with no tools or alternate provider.</summary>
    internal static async Task<string> AnswerAsync(
        LocalChatModel model,
        LocalChatOptions options,
        string question,
        HostedPetTurn[] history,
        string facts,
        CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(options.Timeout);
        try
        {
            await model.RequireLocalModelAsync(deadline.Token);
            var reply = await model.AskAsync(
                [
                    new JsonObject { ["role"] = "system", ["content"] = PetQuestion.Instructions },
                    new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = JsonSerializer.Serialize(new { question, history, petFacts = facts }, ToolJson.Options),
                    },
                ],
                [],
                deadline.Token
            );
            if (reply.ToolRequests.Count != 0 || reply.Content.Length is 0 or > HostedPetModel.MaxAnswerChars)
                throw new ToolException(
                    "The local model did not return a usable selected-pet answer. Try a shorter question or open the pet record."
                );
            return reply.Content;
        }
        catch (LocalChatException ex)
        {
            throw new ToolException(ex.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolException(
                "The local pet model exceeded its configured time limit. Try a shorter question or open the pet record."
            );
        }
    }
}
