namespace Sailfold.Gateway;

/// <summary>Which tools exist only for a signed-in app session, by the kind of session they need.</summary>
internal static class SessionToolFilter
{
    /// <summary>Tools that need a phone session.</summary>
    internal static readonly IReadOnlySet<string> MobileOnly = new HashSet<string>(StringComparer.Ordinal)
    {
        MobileDevices.ListTool,
        MobileDevices.RenameTool,
        MobileDevices.RevokeTool,
        PushTools.RegisterTool,
        PushTools.StatusTool,
        HostedPetAskTools.ToolName,
        LocalPetAskTools.ToolName,
    };

    /// <summary>Tools that need a member's own app or browser session.</summary>
    internal static readonly IReadOnlySet<string> MemberOnly = new HashSet<string>(StringComparer.Ordinal)
    {
        ActivityTools.ListTool,
        ActivityTools.MarkReadTool,
        ActivityTools.GetPreferencesTool,
        ActivityTools.SetPreferencesTool,
        ActivityTools.SnoozeTool,
        ConfirmedActionTools.ListTool,
        ConfirmedActionTools.PrepareTool,
        ConfirmedActionTools.ConfirmTool,
        ConfirmedActionTools.DenyTool,
        ConfirmedActionTools.HistoryTool,
        // Consent an assistant must not give itself: a member's own app sessions only (ADR 0007).
        MonitorTools.InspectTool,
        MonitorTools.ChangeTool,
        MonitorTools.RunTool,
        HouseholdLocationTools.ModeTool,
        HouseholdLocationTools.GrantTool,
        HouseholdLocationTools.RevokeTool,
    };

    /// <summary>Whether this request's session is of the kind the tool needs.</summary>
    /// <param name="context">The current request, or null outside one.</param>
    /// <param name="name">The tool name.</param>
    /// <returns>False when the tool needs a session this request does not have.</returns>
    internal static bool Available(HttpContext? context, string name) =>
        (!MobileOnly.Contains(name) || context?.Features.Get<MobileSession>() is not null)
        && (!MemberOnly.Contains(name) || MemberSession.From(context) is not null);
}
