using System.Data.Common;

namespace Sailfold.Core.Tools;

/// <summary>
/// What to tell a caller when the database refuses a write under one of the integrity rules a person can run into. The messages
/// name the rule that clashed and the next step, and never repeat the refused values, which are household data.
/// </summary>
public static class IntegrityRules
{
    private const string PickAnother = " Next step: use the existing entry, or choose a different name. Nothing was changed.";
    // An import or sync saves record by record, so this must not say that nothing changed.
    private const string Reload = " Anything saved before this point is kept. Next step: read the record again, then retry the change, import or sync.";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        ["ux_data_subject_kind_name"] = DuplicateName("person, pet or household"),
        ["IX_data_subject_kind_display_name"] = DuplicateName("person, pet or household"),
        ["ux_provider_name"] = DuplicateName("health provider"),
        ["IX_provider_name"] = DuplicateName("health provider"),
        ["ux_location_owner_name"] = DuplicateName("saved location of yours"),
        ["IX_location_owner_person_id_name"] = DuplicateName("saved location of yours"),
        ["ux_location_shared_name"] = DuplicateName("shared location"),
        ["IX_location_name"] = DuplicateName("shared location"),
        ["ux_mailbox_owner_alias"] = DuplicateName("mailbox of yours"),
        ["IX_mailbox_owner_person_id_alias"] = DuplicateName("mailbox of yours"),
        ["ux_mailbox_shared_alias"] = DuplicateName("shared mailbox"),
        ["IX_mailbox_alias"] = DuplicateName("shared mailbox"),
        ["ex_resource_one_current"] = "Another change made a version of this health record current at the same time." + Reload,
        ["ux_transaction_one_current"] = "Another sync made a version of this transaction current at the same time." + Reload,
        ["owner_is_person"] = "Only a person can own this record, and a pet or the household was given. Next step: name a household member. Nothing was changed.",
        ["ck_location_sharing_mode"] = "The requested location collection mode is invalid. Refresh Household Location and choose an available mode.",
        ["ck_location_observation_state"] = "The submitted location status is unknown. Update Sailfold and collect a new observation.",
        ["ck_location_observation_point"] = "The point or accuracy does not match the location status. Collect a fresh observation or submit the status without a point.",
        ["ex_guardianship_overlap"] = "These two already have a guardianship covering some of those days. Next step: change the existing one, or choose days outside it. Nothing was changed.",
        ["ex_pause_overlap"] = "This goal already has a pause covering some of those days. Next step: resume the goal first, or choose days outside that pause. Nothing was changed.",
    };

    /// <summary>The message for a refused write, or null when the failure is not one of these rules.</summary>
    /// <param name="exception">The failure, possibly wrapping the database's own.</param>
    /// <returns>What clashed and what to do next, or null.</returns>
    public static string? Describe(Exception exception) =>
        exception.GetBaseException() is DbException database
        && database.Data["ConstraintName"] is string constraint
            ? Messages.GetValueOrDefault(constraint)
            : null;

    private static string DuplicateName(string what) =>
        $"A {what} with this name already exists; letter case and surrounding spaces do not make it different." + PickAnother;
}
