using System.Text.Json;
using System.Text.Json.Serialization;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Coordination;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Media.Services;

namespace Sailfold.Gateway;

/// <summary>Previews and applies the typed actions approved for chat using the existing confirmation transaction.</summary>
/// <param name="goals">The goal state service.</param>
/// <param name="commitments">The commitment status service.</param>
/// <param name="media">The shared watch list service.</param>
public sealed class ChatActionProposals(GoalService goals, CommitmentService commitments, MediaService media)
{
    internal const string GoalState = "set_goal_state";
    internal const string CommitmentStatus = "set_commitment_status";
    internal const string WatchListAdd = "add_to_watch_list";

    private static readonly JsonSerializerOptions InputJson = new(ToolJson.Options)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    internal static bool Handles(string? action) => action is GoalState or CommitmentStatus or WatchListAdd;

    private sealed record GoalInput(Guid GoalId, string? State, string? From, string? Until);
    private sealed record CommitmentInput(Guid CommitmentId, string? Status);
    private sealed record WatchListInput(string? Title, string? Kind, int? Year);
    private sealed record ReviewedGoal(GoalInput Input, string Version);
    private sealed record ReviewedCommitment(Guid CommitmentId, string Status, uint Version);

    internal async Task<(string Effect, string Payload)> PrepareAsync(
        CoreDbContext db, Guid personId, string action, JsonElement? details, CancellationToken ct)
    {
        switch (action)
        {
            case GoalState:
            {
                const string next = "Use goalId from list_goals and a state of pause, resume, archive or restore. Supply dates only for a pause.";
                var request = ReadInput<GoalInput>(details, next);
                if (request.GoalId == Guid.Empty || request.State?.Trim().ToLowerInvariant() is not { Length: > 0 } state
                    || (state != "pause" && (request.From is not null || request.Until is not null)))
                    throw new ToolException("The goal change has an invalid id, state or pause dates. " + next);
                var input = request with { State = state, From = request.From?.Trim(), Until = request.Until?.Trim() };
                var (effect, version) = await goals.ReviewOwnedStateAsync(
                    db, personId, input.GoalId, state, input.From, input.Until, ct);
                return (effect, JsonSerializer.Serialize(new ReviewedGoal(input, version), ToolJson.Options));
            }
            case CommitmentStatus:
            {
                const string next = "Use commitmentId from list_commitments and a status of open, done or cancelled.";
                var input = ReadInput<CommitmentInput>(details, next);
                if (input.CommitmentId == Guid.Empty || string.IsNullOrWhiteSpace(input.Status))
                    throw new ToolException("The commitment change needs a commitment id and status. " + next);
                var (status, version, effect) = await commitments.ReviewOwnedStatusAsync(
                    db, personId, input.CommitmentId, input.Status, ct);
                return (effect, JsonSerializer.Serialize(new ReviewedCommitment(input.CommitmentId, status, version), ToolJson.Options));
            }
            case WatchListAdd:
            {
                var input = ReadInput<WatchListInput>(details, "Use a title, kind movie or show, and an optional integer release year.");
                var review = await media.ReviewAdditionAsync(db, input.Title, input.Kind, input.Year, ct);
                return (review.Effect, JsonSerializer.Serialize(review, ToolJson.Options));
            }
            default:
                throw new ToolException("This chat action is unavailable. Choose a supported proposal from the app.");
        }
    }

    internal async Task<string> ApplyAsync(CoreDbContext db, ConfirmedActionProposal proposal, CancellationToken ct)
    {
        if (proposal.ReviewPayload is not { } payload)
            return "resource-changed";
        switch (proposal.Action)
        {
            case GoalState:
                if (ReadReview<ReviewedGoal>(payload) is not { Input.State: { } state } goal)
                    return "resource-changed";
                return await goals.StageReviewedStateAsync(db, proposal.PersonId,
                    goal.Input.GoalId, state, goal.Input.From, goal.Input.Until, goal.Version, ct);
            case CommitmentStatus:
                if (ReadReview<ReviewedCommitment>(payload) is not { } commitment)
                    return "resource-changed";
                return await commitments.StageReviewedStatusAsync(db, proposal.PersonId,
                    commitment.CommitmentId, commitment.Status, commitment.Version, ct);
            case WatchListAdd:
                if (ReadReview<WatchListAdditionReview>(payload) is not { } watchList)
                    return "resource-changed";
                return await media.ApplyReviewedAdditionAsync(db, watchList, ct);
            default:
                return "resource-changed";
        }
    }

    private static T ReadInput<T>(JsonElement? details, string next)
    {
        if (details is not { ValueKind: JsonValueKind.Object } value)
            throw new ToolException("The chat action details must be a JSON object. " + next);
        try
        {
            return value.Deserialize<T>(InputJson)
                ?? throw new ToolException("The chat action details are empty. " + next);
        }
        catch (JsonException)
        {
            throw new ToolException("The chat action details contain an unknown field or a value of the wrong type. " + next);
        }
    }

    private static T? ReadReview<T>(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, InputJson);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
