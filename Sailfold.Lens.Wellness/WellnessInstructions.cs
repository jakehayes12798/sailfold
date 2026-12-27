namespace Sailfold.Lens.Wellness;

/// <summary>Server instructions for the Digital Wellness Lens.</summary>
public static class WellnessInstructions
{
    /// <summary>The text added to the gateway's instructions.</summary>
    public const string Text =
        "Screen time and app usage from household members' Android phones are in get_screen_time, get_app_usage and list_usage_devices. "
        + "A person sees their own usage and a child's as their guardian. A day that is not returned is unknown, never zero. "
        + "Figures come from manual syncs, so check the device status before saying usage was low.";
}
