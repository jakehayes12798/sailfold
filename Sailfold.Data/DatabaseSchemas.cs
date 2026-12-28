namespace Sailfold.Data;

/// <summary>
/// The database schemas the migrations create. <c>core</c> holds only what two or more areas share; every other table is in
/// the schema of the area that owns it. A new schema is added here and to <c>scripts/sql/gateway-role.sql</c>.
/// </summary>
public static class DatabaseSchemas
{
    /// <summary>People, access, documents, attachments, facts and reminders, shared by the areas.</summary>
    public const string Core = "core";

    /// <summary>Personal goals and habits.</summary>
    public const string Goals = "goals";

    /// <summary>Household commitments.</summary>
    public const string Commitments = "commitments";

    /// <summary>Call recordings and their transcripts.</summary>
    public const string Calls = "calls";

    /// <summary>Push delivery, activity state and host alerts.</summary>
    public const string Notifications = "notifications";

    /// <summary>Phone sign-ins, reminder monitor events and confirmed actions.</summary>
    public const string Mobile = "mobile";

    /// <summary>Connected apps and the inbound webhook.</summary>
    public const string Integrations = "integrations";

    /// <summary>Connected mailboxes.</summary>
    public const string Mail = "mail";

    /// <summary>The watch list.</summary>
    public const string Media = "media";

    /// <summary>Places chosen for weather.</summary>
    public const string Weather = "weather";

    /// <summary>The schemas whose tables <see cref="CoreDbContext">CoreDbContext</see> migrates.</summary>
    public static IReadOnlyList<string> CoreContext { get; } =
    [
        Core, Goals, Commitments, Calls, Notifications, Mobile, Integrations, Mail, Media, Weather,
    ];

    /// <summary>
    /// Every schema the Gateway reads and writes. <c>bills</c> is not one of them: the Gateway may only read it.
    /// </summary>
    public static IReadOnlyList<string> Household { get; } =
    [
        .. CoreContext, "pets", "health", "finance", "smarthome", "vehicles", "wellness",
    ];
}
