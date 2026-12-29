using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Lens.SmartHome.Services;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.SmartHome.Tools;

/// <summary>
/// Smart home reading and setup tools. None of them controls a device; opt-in control is in
/// <see cref="SmartHomeControlTools">SmartHomeControlTools</see>. No tool accepts or returns the access
/// token. Tool descriptions are guidance for the assistant, not a security boundary; the services enforce the rules.
/// </summary>
[McpServerToolType]
public class SmartHomeTools(
    SmartHomeConnections connections,
    SmartHomeQueries queries,
    SmartHomeSync sync,
    SmartHomeAccess access
)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Ser(object o) => JsonSerializer.Serialize(o, Json);

    /// <summary>Returns a one-use link to the page where the owner enters the Home Assistant token.</summary>
    /// <param name="baseUrl">An operator-approved address.</param>
    /// <returns>The link as JSON.</returns>
    [
        McpServerTool(
            Name = "start_home_assistant_connection",
            ReadOnly = false,
            Destructive = false
        ),
        Description(
            "Connects the household's Home Assistant (owner only, or replaces its token). Returns a one-use link where the person pastes a Home Assistant long-lived access token. Never ask for, accept or repeat the token in chat. Connecting turns on reading only; control is a separate opt-in per device."
        )
    ]
    public Task<string> StartConnection(
        [Description(
            "Optional: one of the operator-approved Home Assistant addresses, needed only when there are several."
        )]
            string? baseUrl = null
    ) => ToolErrors.RunAsync("start_home_assistant_connection", async () =>
        {
            var (url, origin, expiresAt) = await connections.StartAsync(baseUrl);
            return Ser(
                new
                {
                    openThisLink = url,
                    connectsTo = origin,
                    expiresAt,
                }
            );
        });

    /// <summary>Reports the hub connection and the last read.</summary>
    /// <returns>The status as JSON.</returns>
    [
        McpServerTool(Name = "get_smart_home_status", ReadOnly = true),
        Description(
            "Reports whether Home Assistant is connected, when it was last read successfully and why not. Say so plainly when it is not connected or the data is old."
        )
    ]
    public Task<string> Status() =>
        ToolErrors.RunAsync("get_smart_home_status", async () => Ser(await queries.StatusAsync()));

    /// <summary>Lists hub entities the owner could allowlist.</summary>
    /// <param name="domain">Optional domain filter.</param>
    /// <returns>The entities as JSON.</returns>
    [
        McpServerTool(Name = "list_home_assistant_entities", ReadOnly = true),
        Description(
            "Owner only. Lists the Home Assistant entities that could be shared with Sailfold, without their values. Nothing is read until one is allowed."
        )
    ]
    public Task<string> ListEntities(
        [Description("Optional domain such as sensor, binary_sensor, light, switch or lock.")]
            string? domain = null
    ) =>
        ToolErrors.RunAsync("list_home_assistant_entities", async () =>
            Ser(new { entities = await connections.CandidatesAsync(domain) })
        );

    /// <summary>Allowlists an entity for an audience.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="audience">Who may see it.</param>
    /// <returns>What happened.</returns>
    [
        McpServerTool(Name = "allow_smart_home_entity", ReadOnly = false, Destructive = false),
        Description(
            "Owner only. Starts reading one Home Assistant entity and sets who may see it. Ask the person who should see it; never assume. Door, lock, motion, occupancy and presence sensors can reveal who is home, so say so and confirm the audience."
        )
    ]
    public Task<string> Allow(
        [Description("Entity id from list_home_assistant_entities.")] string entityId,
        [Description("'household', 'me', or one household person's exact name or id.")]
            string audience
    ) =>
        ToolErrors.RunAsync("allow_smart_home_entity", () =>
            connections.AllowAsync(entityId, audience)
        );

    /// <summary>Stops reading an entity.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <returns>What happened.</returns>
    [
        McpServerTool(Name = "remove_smart_home_entity", ReadOnly = false, Destructive = true),
        Description("Owner only. Stops reading one entity. History already recorded is kept.")
    ]
    public Task<string> Remove([Description("Entity id.")] string entityId) =>
        ToolErrors.RunAsync("remove_smart_home_entity", () => connections.RemoveAsync(entityId));

    /// <summary>Reads the hub now.</summary>
    /// <returns>The outcome as JSON.</returns>
    [
        McpServerTool(Name = "sync_smart_home", ReadOnly = false, Destructive = false),
        Description(
            "Owner only. Reads the allowlisted entities now instead of waiting for the next automatic read."
        )
    ]
    public Task<string> Sync() => ToolErrors.RunAsync("sync_smart_home", async () =>
        {
            var viewer = await access.OwnerAsync("sync_smart_home");
            var result = await sync.RunAsync();
            await access.LogAsync(viewer.Caller, null, "sync_smart_home", "allowed", result.Added);
            return Ser(result);
        });

    /// <summary>Ends the hub connection.</summary>
    /// <returns>What happened.</returns>
    [
        McpServerTool(Name = "disconnect_home_assistant", ReadOnly = false, Destructive = true),
        Description(
            "Owner only. Stops reading Home Assistant and deletes Sailfold's copy of the token. Recorded history is kept. Confirm before using."
        )
    ]
    public Task<string> Disconnect() =>
        ToolErrors.RunAsync("disconnect_home_assistant", () => connections.DisconnectAsync());

    /// <summary>The last readings the caller may see.</summary>
    /// <returns>The readings as JSON.</returns>
    [
        McpServerTool(Name = "get_smart_home_states", ReadOnly = true),
        Description(
            "Current readings of the household's selected smart home entities that you may see: temperature, humidity, doors, leak sensors, energy, lights and so on. Give the refreshedAt time, and say when a reading is stale, unavailable or missing. Times are UTC. Never infer from them whether a particular person is home."
        )
    ]
    public Task<string> States() =>
        ToolErrors.RunAsync("get_smart_home_states", async () =>
            Ser(new { readings = await queries.CurrentAsync() })
        );

    /// <summary>History and numeric trend of one entity.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="from">Window start.</param>
    /// <param name="to">Window end.</param>
    /// <param name="limit">Most records returned.</param>
    /// <returns>The history as JSON.</returns>
    [
        McpServerTool(Name = "get_smart_home_history", ReadOnly = true),
        Description(
            "Recorded history and numeric trend of one smart home entity. History starts when the entity was shared. Times are UTC. When TrendTruncated is true, say the trend covers only the newest records, not the whole window. Report only what is returned."
        )
    ]
    public Task<string> History(
        [Description("Entity id from get_smart_home_states.")] string entityId,
        [Description(
            "Optional start with a UTC offset, such as 2026-01-31T00:00:00-05:00. Default: one day before 'to'."
        )]
            string? from = null,
        [Description("Optional end with a UTC offset. Default: now.")] string? to = null,
        [Description("Most records to return, 1 to 1000.")] int limit = 200
    ) =>
        ToolErrors.RunAsync("get_smart_home_history", async () =>
            Ser(await queries.HistoryAsync(entityId, from, to, limit))
        );
}
