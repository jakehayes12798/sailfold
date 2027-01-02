namespace Sailfold.Lens.Health.Services;

/// <summary>What deleting a person's Health Lens data does to one table.</summary>
public enum DeletionTreatment
{
    /// <summary>The person's rows are removed.</summary>
    Deleted,

    /// <summary>The rows are kept with their content removed.</summary>
    Blanked,

    /// <summary>The table is left alone, for the stated reason.</summary>
    Kept,
}

/// <summary>How deletion treats one table.</summary>
/// <param name="Table">The table as <c>schema.table</c>.</param>
/// <param name="Treatment">What deletion does.</param>
/// <param name="Reason">Why, in one sentence.</param>
/// <param name="Remaining">
/// An SQL condition, with <c>@subject</c> as the person, matching rows that must not exist after a deletion; null when there is
/// nothing to check directly.
/// </param>
public sealed record DeletionCoverage(
    string Table,
    DeletionTreatment Treatment,
    string Reason,
    string? Remaining = null
);

/// <summary>
/// Every table in the <c>core</c> and <c>health</c> schemas and what <see cref="HealthDataDeletionService">deletion</see> does with it.
/// A test fails when a table exists that is not listed here, so a new table holding person data cannot be forgotten.
/// </summary>
public static class HealthDataDeletionCoverage
{
    private const string Subject = "subject_id = @subject";
    private const string Health = Subject + " AND domain = 'health'";
    private const string HealthLens = Subject + " AND lens = 'health'";

    /// <summary>Gets the treatment of every <c>core</c> and <c>health</c> table.</summary>
    public static IReadOnlyList<DeletionCoverage> Tables { get; } =
    [
        new(
            "health.resource",
            DeletionTreatment.Deleted,
            "Health records and their versions.",
            Subject
        ),
        new(
            "health.ingest_run",
            DeletionTreatment.Deleted,
            "Import history of the person's files.",
            Subject
        ),
        new(
            "health.connection",
            DeletionTreatment.Deleted,
            "Live-feed connections.",
            Subject
        ),
        new(
            "health.provider",
            DeletionTreatment.Deleted,
            "Only providers that nobody else's records, imports or connections use."
        ),
        new(
            "core.source_document",
            DeletionTreatment.Deleted,
            "Imported health documents.",
            Health
        ),
        new(
            "core.care_reminder",
            DeletionTreatment.Deleted,
            "Health reminders copied from records.",
            Subject + " AND domain = 'health'"
        ),
        new("core.fact_claim", DeletionTreatment.Deleted, "Sourced health claims.", HealthLens),
        new(
            "core.fact_conflict",
            DeletionTreatment.Deleted,
            "Disagreements between health claims.",
            HealthLens
        ),
        new(
            "core.access_grant",
            DeletionTreatment.Deleted,
            "Health shares of the person's records.",
            Health
        ),
        new(
            "notifications.activity_read_receipt",
            DeletionTreatment.Deleted,
            "Removed by cascade with the reminder it refers to."
        ),
        new(
            "notifications.activity_snooze",
            DeletionTreatment.Deleted,
            "Removed by cascade with the reminder it refers to."
        ),
        new(
            "notifications.push_delivery",
            DeletionTreatment.Deleted,
            "Removed by cascade with the reminder it refers to."
        ),
        new(
            "health.change_log",
            DeletionTreatment.Blanked,
            "Append-only; keeps who, when and kind.",
            Subject
                + " AND kind <> 'health_data' AND (before IS NOT NULL OR after IS NOT NULL)"
        ),
        new(
            "core.grant_event",
            DeletionTreatment.Blanked,
            "Append-only; the free-text share note is removed.",
            Health + " AND note IS NOT NULL"
        ),
        new(
            "core.access_log",
            DeletionTreatment.Kept,
            "Append-only; holds who, when, tool and count, never record content."
        ),
        new(
            "health.data_deletion",
            DeletionTreatment.Kept,
            "The record of the deletion itself: who, when and counts."
        ),
        new("core.household", DeletionTreatment.Kept, "The household, not a person."),
        new("notifications.host_alert", DeletionTreatment.Kept, "Home server problems, not a person."),
        new(
            "notifications.host_alert_delivery",
            DeletionTreatment.Kept,
            "Which home server alerts a device got, not health data."
        ),
        new(
            "core.data_subject",
            DeletionTreatment.Kept,
            "The person's name, which the other Lenses and sign-in use."
        ),
        new("core.person_account", DeletionTreatment.Kept, "Sign-in link, not health data."),
        new("core.location_sharing", DeletionTreatment.Kept, "Consent controlled by the owner in Household Location."),
        new("core.location_observation", DeletionTreatment.Kept, "The latest device observation is controlled by Household Location."),
        new("core.location_grant_place", DeletionTreatment.Kept, "Saved-place scopes for Household Location grants."),
        new(
            "core.guardianship",
            DeletionTreatment.Kept,
            "Household relationship, not health data."
        ),
        new(
            "goals.goal",
            DeletionTreatment.Kept,
            "Personal goals belong to the Goals Lens, not to health records."
        ),
        new(
            "goals.check_in",
            DeletionTreatment.Kept,
            "Belongs to a goal."
        ),
        new(
            "goals.pause",
            DeletionTreatment.Kept,
            "Belongs to a goal."
        ),
        new(
            "goals.share",
            DeletionTreatment.Kept,
            "Belongs to a goal."
        ),
        new(
            "mail.mailbox",
            DeletionTreatment.Kept,
            "Google mailbox connections belong to the Mail Lens, not to health records."
        ),
        new(
            "integrations.connected_service",
            DeletionTreatment.Kept,
            "The household's launcher entries; no health records."
        ),
        new(
            "integrations.inbound_webhook",
            DeletionTreatment.Kept,
            "The household's address for other apps; no health records."
        ),
        new(
            "integrations.inbound_event",
            DeletionTreatment.Kept,
            "Media, recipe and system events other apps sent; no health records."
        ),
        new(
            "media.watch_list_entry",
            DeletionTreatment.Kept,
            "The household watch list belongs to the Media Lens, not to health records."
        ),
        new(
            "commitments.commitment",
            DeletionTreatment.Kept,
            "Household commitments belong to the Coordination Lens, not to health records."
        ),
        new(
            "commitments.event",
            DeletionTreatment.Kept,
            "Append-only history of commitments; no health records."
        ),
        new(
            "weather.location",
            DeletionTreatment.Kept,
            "Weather locations belong to the Weather Lens, not to health records."
        ),
        new(
            "calls.recording",
            DeletionTreatment.Kept,
            "Call recordings are their own access domain with their own delete tool."
        ),
        new(
            "calls.transcript",
            DeletionTreatment.Kept,
            "Belongs to a call recording."
        ),
        new(
            "calls.audit",
            DeletionTreatment.Kept,
            "Append-only audit of call recordings; no health records."
        ),
        new(
            "core.attachment",
            DeletionTreatment.Deleted,
            "Photos and videos on the person's health records, with their files. Those on pet records, profile photos and call recordings follow their own record.",
            Health
        ),
        new(
            "core.attachment_audit",
            DeletionTreatment.Kept,
            "Append-only audit of attached photos; ids and file hashes, no record content."
        ),
        new(
            "mobile.confirmed_action_proposal",
            DeletionTreatment.Kept,
            "Approval receipts; identifiers and outcomes only."
        ),
        new("mobile.session", DeletionTreatment.Kept, "Phone sign-ins, not health data."),
        new(
            "mobile.monitor_event",
            DeletionTreatment.Kept,
            "Append-only consent history of the reminder monitor; no health records."
        ),
        new(
            "notifications.activity_preference",
            DeletionTreatment.Kept,
            "Notification settings, not health data."
        ),
        new(
            "notifications.push_registration",
            DeletionTreatment.Kept,
            "Phone and browser notification enrollment, not health data."
        ),
        new("core.__ef_migrations_history", DeletionTreatment.Kept, "Schema bookkeeping."),
        new("health.__ef_migrations_history", DeletionTreatment.Kept, "Schema bookkeeping."),
    ];
}
