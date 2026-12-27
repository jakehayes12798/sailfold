namespace Sailfold.Lens.SmartHome;

/// <summary>Server-level guidance sent to AI clients. Guidance only: access is enforced by the node, not by this text.</summary>
public static class SmartHomeInstructions
{
    /// <summary>The guidance text.</summary>
    public const string Text =
        "Smart home tools (get_smart_home_status, get_smart_home_states, get_smart_home_history, list_home_assistant_entities, allow_smart_home_entity, "
        + "remove_smart_home_entity, sync_smart_home, start_home_assistant_connection, disconnect_home_assistant) read the household's Home Assistant. "
        + "Use them for questions about the home's temperature, humidity, doors, leaks, energy use, lights and device availability. "
        + "This release only reads: you cannot turn anything on or off, lock, unlock or disarm, so say so if asked. "
        + "Say when a reading is stale, unavailable or missing, never guess a value, and do not infer who is home. "
        + "Never ask for a Home Assistant token in chat.";
}
