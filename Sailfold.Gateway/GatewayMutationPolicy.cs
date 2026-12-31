using System.Collections.Frozen;
using System.Reflection;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.SmartHome.Tools;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

internal enum GatewayMutationKind
{
    Reversible,
    SensitiveRecord,
    ExternalConnectionOrSync,
    Disclosure,
    DestructiveOrRevocation,
    VersionedConsent,
}

internal static class GatewayMutationPolicy
{
    internal static FrozenDictionary<string, GatewayMutationKind> Catalog { get; } =
        new Dictionary<string, GatewayMutationKind>(StringComparer.Ordinal)
        {
            [MobileDevices.RenameTool] = GatewayMutationKind.Reversible,
            [ConfirmedActionTools.PrepareTool] = GatewayMutationKind.Reversible,
            [ConfirmedActionTools.ConfirmTool] = GatewayMutationKind.Reversible,
            [ConfirmedActionTools.DenyTool] = GatewayMutationKind.Reversible,
            [ActivityTools.MarkReadTool] = GatewayMutationKind.Reversible,
            [ActivityTools.SetPreferencesTool] = GatewayMutationKind.Reversible,
            [ActivityTools.SnoozeTool] = GatewayMutationKind.Reversible,
            [PushTools.RegisterTool] = GatewayMutationKind.Reversible,
            ["set_pet_care_reminder_opt_in"] = GatewayMutationKind.Reversible,
            ["complete_pet_care_reminder"] = GatewayMutationKind.Reversible,
            ["dismiss_pet_care_reminder"] = GatewayMutationKind.Reversible,
            ["set_health_reminder_due_date"] = GatewayMutationKind.Reversible,
            ["set_health_reminder_opt_in"] = GatewayMutationKind.Reversible,
            ["complete_health_reminder"] = GatewayMutationKind.Reversible,
            ["dismiss_health_reminder"] = GatewayMutationKind.Reversible,
            ["add_vehicle"] = GatewayMutationKind.SensitiveRecord,
            ["set_vehicle_vin"] = GatewayMutationKind.SensitiveRecord,
            ["record_vehicle_odometer"] = GatewayMutationKind.SensitiveRecord,
            ["correct_vehicle_odometer"] = GatewayMutationKind.SensitiveRecord,
            ["record_vehicle_service"] = GatewayMutationKind.SensitiveRecord,
            ["add_vehicle_renewal"] = GatewayMutationKind.SensitiveRecord,
            ["close_vehicle_renewal"] = GatewayMutationKind.SensitiveRecord,
            ["add_vehicle_driver"] = GatewayMutationKind.Disclosure,
            ["remove_vehicle_driver"] = GatewayMutationKind.DestructiveOrRevocation,
            ["void_vehicle_service"] = GatewayMutationKind.DestructiveOrRevocation,
            ["set_goal_state"] = GatewayMutationKind.Reversible,
            ["create_goal"] = GatewayMutationKind.SensitiveRecord,
            ["record_goal_check_in"] = GatewayMutationKind.SensitiveRecord,
            ["correct_goal_check_in"] = GatewayMutationKind.SensitiveRecord,
            ["accept_goal_suggestion"] = GatewayMutationKind.SensitiveRecord,
            ["share_goal"] = GatewayMutationKind.Disclosure,
            ["revoke_goal_share"] = GatewayMutationKind.DestructiveOrRevocation,
            [ConnectedServiceTools.AddTool] = GatewayMutationKind.Reversible,
            [ConnectedServiceTools.UpdateTool] = GatewayMutationKind.Reversible,
            [ConnectedServiceTools.ReorderTool] = GatewayMutationKind.Reversible,
            ["add_commitment"] = GatewayMutationKind.Reversible,
            ["update_commitment"] = GatewayMutationKind.Reversible,
            ["set_commitment_status"] = GatewayMutationKind.Reversible,
            ["set_commitment_visibility"] = GatewayMutationKind.Disclosure,
            ["set_attachment_caption"] = GatewayMutationKind.SensitiveRecord,
            ["remove_attachment"] = GatewayMutationKind.DestructiveOrRevocation,
            ["add_pet"] = GatewayMutationKind.SensitiveRecord,
            ["update_pet"] = GatewayMutationKind.SensitiveRecord,
            ["record_visit"] = GatewayMutationKind.SensitiveRecord,
            ["record_vaccination"] = GatewayMutationKind.SensitiveRecord,
            ["record_medication"] = GatewayMutationKind.SensitiveRecord,
            ["record_condition"] = GatewayMutationKind.SensitiveRecord,
            ["record_measurement"] = GatewayMutationKind.SensitiveRecord,
            ["add_self_reported_health_fact"] = GatewayMutationKind.SensitiveRecord,
            ["import_lab_results"] = GatewayMutationKind.SensitiveRecord,
            ["correct_self_reported_health_fact"] = GatewayMutationKind.SensitiveRecord,
            ["stop_self_reported_health_fact"] = GatewayMutationKind.DestructiveOrRevocation,
            ["resolve_conflict"] = GatewayMutationKind.DestructiveOrRevocation,
            ["start_credit_report_import"] = GatewayMutationKind.SensitiveRecord,
            ["resolve_liability_match"] = GatewayMutationKind.SensitiveRecord,
            ["update_recurring_charge"] = GatewayMutationKind.Reversible,
            ["start_health_connection"] = GatewayMutationKind.ExternalConnectionOrSync,
            ["start_plaid_link"] = GatewayMutationKind.ExternalConnectionOrSync,
            ["start_home_assistant_connection"] = GatewayMutationKind.ExternalConnectionOrSync,
            ["sync_smart_home"] = GatewayMutationKind.ExternalConnectionOrSync,
            // Choosing an entity records data about the home and sets who may see it.
            ["allow_smart_home_entity"] = GatewayMutationKind.SensitiveRecord,
            ["remove_smart_home_entity"] = GatewayMutationKind.DestructiveOrRevocation,
            ["disconnect_home_assistant"] = GatewayMutationKind.DestructiveOrRevocation,
            // These two only create a link: the change waits for a person to confirm it on a gateway page.
            ["enable_smart_home_control"] = GatewayMutationKind.Disclosure,
            ["request_smart_home_action"] = GatewayMutationKind.Reversible,
            ["disable_smart_home_control"] = GatewayMutationKind.DestructiveOrRevocation,
            ["sync_finance_item"] = GatewayMutationKind.ExternalConnectionOrSync,
            ["start_mailbox_connection"] = GatewayMutationKind.ExternalConnectionOrSync,
            ["disconnect_mailbox"] = GatewayMutationKind.DestructiveOrRevocation,
            ["add_to_watch_list"] = GatewayMutationKind.Reversible,
            ["remove_from_watch_list"] = GatewayMutationKind.DestructiveOrRevocation,
            ["add_weather_location"] = GatewayMutationKind.SensitiveRecord,
            ["remove_weather_location"] = GatewayMutationKind.DestructiveOrRevocation,
            [PetCareShareTools.CreateTool] = GatewayMutationKind.Disclosure,
            [PetCareShareTools.RevokeTool] = GatewayMutationKind.DestructiveOrRevocation,
            [MobileDevices.RevokeTool] = GatewayMutationKind.DestructiveOrRevocation,
            [HouseholdLocationTools.ModeTool] = GatewayMutationKind.VersionedConsent,
            [HouseholdLocationTools.GrantTool] = GatewayMutationKind.Disclosure,
            [HouseholdLocationTools.RevokeTool] = GatewayMutationKind.DestructiveOrRevocation,
            ["revoke_health_share"] = GatewayMutationKind.DestructiveOrRevocation,
            [ConfirmedActionTools.DisconnectBankAction] =
                GatewayMutationKind.DestructiveOrRevocation,
            [ConfirmedActionTools.DeleteReport] = GatewayMutationKind.DestructiveOrRevocation,
            ["delete_call_recording"] = GatewayMutationKind.DestructiveOrRevocation,
            ["delete_usage_device"] = GatewayMutationKind.DestructiveOrRevocation,
            [HealthDataDeletionService.ToolName] = GatewayMutationKind.DestructiveOrRevocation,
            [HealthConnectionDisconnectService.ToolName] =
                GatewayMutationKind.DestructiveOrRevocation,
            [MonitorTools.ChangeTool] = GatewayMutationKind.VersionedConsent,
            [MonitorTools.RunTool] = GatewayMutationKind.VersionedConsent,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static GatewayMutationKind? Classify(string tool) =>
        Catalog.TryGetValue(tool, out var kind) ? kind : null;

    // Smart Home tools are registered only on a host that enables the Lens, so other hosts must not be told about them.
    private static readonly FrozenSet<string> SmartHomeToolNames = ToolNames(
        typeof(SmartHomeTools),
        typeof(SmartHomeControlTools)
    );

    private static FrozenSet<string> ToolNames(params Type[] tools) =>
        tools
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The write confirmation policy naming every cataloged write.</summary>
    internal static string Instructions { get; } = InstructionsFor(smartHomeEnabled: true);

    /// <summary>The write confirmation policy naming only the writes this host offers.</summary>
    /// <param name="smartHomeEnabled">Whether the Smart Home Lens is enabled on this host.</param>
    /// <returns>The policy text.</returns>
    internal static string InstructionsFor(bool smartHomeEnabled) =>
        """
            Before any remote write, use only tools visible to this account. Reads require no write confirmation.
            A current confirmation is an explicit instruction from the signed-in person in this request for the exact operation, target and effect.
            Ask again if any part is unclear or changes, if the person previously approved a different operation, or if the preparation expires.
            The confirmation policy below guides clients. Legacy writes still enforce their existing server authorization and validation.
            Use a server prepare/confirm flow wherever the tool supports it. In the phone or web app, use prepare_sailfold_action with action revoke_health_share, disconnect_bank_connection, delete_credit_report, delete_health_data or disconnect_health_connection and its exact ID (for disconnect_bank_connection: the itemId; for delete_health_data: me or the child's name; for disconnect_health_connection: the connectionId from list_health_providers) as target, followed by confirm_sailfold_action after approval. The direct tools are refused in those app sessions. Elsewhere, call disconnect_bank_connection, delete_health_data or disconnect_health_connection without confirm first, show what it returns, and only after approval call it with confirm=true and that previewCode. Do not interpret a tool annotation or the presence of a tool as approval.
            """
        + "\n"
        + string.Join(
            '\n',
            Enum.GetValues<GatewayMutationKind>()
                .Select(kind =>
                    $"{Describe(kind)} Tools: {string.Join(", ", Catalog.Where(pair => pair.Value == kind && (smartHomeEnabled || !SmartHomeToolNames.Contains(pair.Key))).Select(pair => pair.Key).Order(StringComparer.Ordinal))}."
                )
        );

    private static string Describe(GatewayMutationKind kind) =>
        kind switch
        {
            GatewayMutationKind.Reversible =>
                "Reversible settings, reminders and commitments: confirm the exact settings, device, reminder, commitment or connected service (with its address) and proposed change, including who will see a new commitment.",
            GatewayMutationKind.SensitiveRecord =>
                "Sensitive records and imports: explain what is recorded or corrected and for whom. Confirm those details. Review a credit report in the gateway before saving it.",
            GatewayMutationKind.ExternalConnectionOrSync =>
                "External connections and sync: confirm the exact person, provider, bank or mailbox and whether to link, reconnect or refresh. The person completes sign-in in their browser. A stale status alone does not justify a refresh.",
            GatewayMutationKind.Disclosure =>
                "Disclosure: confirm exactly what is shared and with whom. For a pet care link, confirm the exact pets and expiry and give the link privately to the household owner. For a goal, confirm the goal and the person.",
            GatewayMutationKind.DestructiveOrRevocation =>
                "Destructive changes and revocations: confirm the exact record, session or share and explain the effect before invoking the tool.",
            GatewayMutationKind.VersionedConsent =>
                "Versioned monitor consent: show the exact scope and schedule before approval. Approve only the current unexpired pending version. A foreground run uses an existing valid approval and the server schedule. Honor the member’s current request to pause or revoke access.",
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Assign the mutation category explicit confirmation instructions."
            ),
        };
}
