using Sailfold.Lens.Bills.Tools;
using Sailfold.Lens.Coordination;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Mail;
using Sailfold.Lens.Media.Tools;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.SmartHome.Tools;
using Sailfold.Lens.Vehicles.Tools;
using Sailfold.Lens.Wellness.Tools;
using Sailfold.Lens.Weather;

namespace Sailfold.Gateway;

/// <summary>
/// The single list of the Lenses the gateway reports and the tool types it registers for remote clients, so the version tool, the
/// server instructions and the registered tools cannot drift apart without a test failing.
/// </summary>
internal static class GatewayToolSurface
{
    /// <summary>The Lenses the version tool reports, each with a type from the Lens's own assembly. Smart Home is included only when enabled.</summary>
    /// <param name="smartHomeEnabled">Whether the Smart Home Lens is enabled on this host.</param>
    /// <returns>The Lens names and a marker type for each.</returns>
    internal static IReadOnlyList<(string Lens, Type Marker)> Lenses(bool smartHomeEnabled = false)
    {
        var lenses = new List<(string, Type)>
        {
            ("pets", typeof(PetsTools)),
            ("health", typeof(HealthTools)),
            ("finance", typeof(FinanceTools)),
            ("mail", typeof(MailTools)),
            ("bills", typeof(BillHistoryTools)),
            ("goals", typeof(GoalTools)),
            ("vehicles", typeof(VehicleReadTools)),
            ("coordination", typeof(CommitmentTools)),
            ("wellness", typeof(WellnessTools)),
            ("weather", typeof(WeatherTools)),
            ("media", typeof(MediaTools)),
        };
        if (smartHomeEnabled)
            lenses.Add(("smarthome", typeof(SmartHomeTools)));
        return lenses;
    }

    /// <summary>The tool types registered for every remote client. Smart Home tools are included only when enabled.</summary>
    /// <param name="smartHomeEnabled">Whether the Smart Home Lens is enabled on this host.</param>
    /// <returns>The registered tool types, in registration order.</returns>
    internal static IReadOnlyList<Type> ToolTypes(bool smartHomeEnabled = false)
    {
        var types = new List<Type>
        {
            typeof(PetsTools),
            typeof(PetCareShareTools),
            typeof(AttachmentTools),
            typeof(HealthTools),
            typeof(FinanceTools),
            typeof(LiabilityTools),
            typeof(RecurringTools),
            typeof(MailTools),
            // Stored history only: the live BillsTool (get_all_bills) stays on the host with the provider logins.
            typeof(BillHistoryTools),
            typeof(GoalTools),
            typeof(VehicleReadTools),
            typeof(VehicleWriteTools),
            typeof(CommitmentTools),
            typeof(WellnessTools),
            typeof(WeatherTools),
            typeof(MediaTools),
            typeof(VersionTools),
            typeof(HostStatusTools),
            typeof(SignedInPersonTools),
            typeof(CallRecordingTools),
            typeof(MobileDevices),
            typeof(HouseholdLocationTools),
            typeof(ActivityTools),
            typeof(TimelineTools),
            typeof(ConnectedServiceTools),
            typeof(InboundEventTools),
            typeof(PushTools),
            typeof(MonitorTools),
            typeof(ConfirmedActionTools),
            typeof(SetupVerification),
        };
        if (smartHomeEnabled)
            types.AddRange([typeof(SmartHomeTools), typeof(SmartHomeControlTools)]);
        return types;
    }

    /// <summary>Registers the tools of every type in <see cref="ToolTypes">ToolTypes</see> with the gateway's MCP server.</summary>
    /// <param name="builder">The MCP server builder to add the tools to.</param>
    /// <param name="smartHomeEnabled">Whether the Smart Home Lens is enabled on this host.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static IMcpServerBuilder WithGatewayTools(
        this IMcpServerBuilder builder,
        bool smartHomeEnabled = false
    ) =>
        // The cast is required: an IReadOnlyList<Type> argument binds to the generic WithTools<TToolType>(target) overload,
        // which treats the list itself as the tool type and registers nothing.
        builder.WithTools((IEnumerable<Type>)ToolTypes(smartHomeEnabled));
}
