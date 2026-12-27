using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Lens.SmartHome.Services;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.SmartHome.Tools;

/// <summary>
/// Opt-in control of lights and plugs (ADR-0023), kept apart from the reading tools. No tool here switches a device or turns
/// control on: those return a one-use link that the person opens and confirms. The services enforce every rule.
/// </summary>
[McpServerToolType]
public class SmartHomeControlTools(SmartHomeControl control)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Ser(object o) => JsonSerializer.Serialize(o, Json);

    /// <summary>Asks to turn control of a light or plug on for named people.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="people">Who may switch it.</param>
    /// <returns>The confirmation link as JSON.</returns>
    [
        McpServerTool(Name = "enable_smart_home_control", ReadOnly = false, Destructive = false),
        Description(
            "Owner only. Asks to let named people switch one allowlisted light or plug. Returns a one-use link the owner must open and confirm; control stays off until then. Ask who should be included; never assume. Give the link to the person and do not open or submit it yourself."
        )
    ]
    public Task<string> Enable(
        [Description("Entity id of an allowlisted light or plug.")] string entityId,
        [Description("Who may switch it: 'me' or household people's exact names or ids. Replaces any earlier list.")]
            string[] people
    ) =>
        ToolErrors.RunAsync("enable_smart_home_control", async () =>
            Ser(await control.EnableAsync(entityId, people))
        );

    /// <summary>Turns control of a device off at once.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <returns>What happened.</returns>
    [
        McpServerTool(Name = "disable_smart_home_control", ReadOnly = false, Destructive = true),
        Description(
            "Turns control of one device off for everyone, at once, and cancels what is waiting for confirmation. For the owner or someone who may switch the device."
        )
    ]
    public Task<string> Disable([Description("Entity id.")] string entityId) =>
        ToolErrors.RunAsync("disable_smart_home_control", () => control.DisableAsync(entityId));

    /// <summary>Asks to switch a light or plug.</summary>
    /// <param name="entityId">The entity id.</param>
    /// <param name="action">On or off.</param>
    /// <returns>The confirmation link as JSON.</returns>
    [
        McpServerTool(Name = "request_smart_home_action", ReadOnly = false, Destructive = false),
        Description(
            "Asks to turn a light or plug on or off. It does NOT switch anything: it returns a one-use link the person must open and confirm. Give them the link, do not open or submit it yourself, and do not say the device changed until a reading shows it."
        )
    ]
    public Task<string> Request(
        [Description("Entity id from get_smart_home_control.")] string entityId,
        [Description("'on' or 'off'.")] string action
    ) =>
        ToolErrors.RunAsync("request_smart_home_action", async () =>
            Ser(await control.RequestAsync(entityId, action))
        );

    /// <summary>Reports what the caller may switch and the recent control log.</summary>
    /// <returns>The status as JSON.</returns>
    [
        McpServerTool(Name = "get_smart_home_control", ReadOnly = true),
        Description(
            "Which lights and plugs have control turned on for you, and the recent log of requests and their outcomes. The owner sees all of them."
        )
    ]
    public Task<string> Status() =>
        ToolErrors.RunAsync("get_smart_home_control", async () => Ser(await control.StatusAsync()));
}
