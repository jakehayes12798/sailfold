using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Sailfold.Data;

/// <summary>
/// The database naming rules of <c>docs/standards/database.md</c> as every <see cref="DbContext">DbContext</see> applies them:
/// snake_case columns, one name (<c>created_at</c>) for the time a row was written, and an <c>updated_at</c> on rows that change.
/// </summary>
public static partial class DatabaseNaming
{
    /// <summary>The column that holds when a row was written.</summary>
    public const string CreatedAt = "created_at";

    /// <summary>The column that holds when a row last changed.</summary>
    public const string UpdatedAt = "updated_at";

    /// <summary>
    /// Tables whose rows are never changed, because triggers refuse it. They have no <see cref="UpdatedAt">updated_at</see>.
    /// </summary>
    public static readonly IReadOnlySet<string> AppendOnlyTables = new HashSet<string>(StringComparer.Ordinal)
    {
        "core.access_log",
        "core.attachment_audit",
        "core.call_recording_audit",
        "core.commitment_event",
        "core.grant_event",
        "core.monitor_event",
        "finance.change_log",
        "health.change_log",
        "pets.change_log",
    };

    // The property that already records when the row was written. Its column is named created_at instead of adding a second one.
    private static readonly IReadOnlyDictionary<string, string> CreationProperties = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["core.access_log"] = "At",
        ["core.attachment"] = "AddedAt",
        ["core.attachment_audit"] = "At",
        ["core.call_recording"] = "ImportedAt",
        ["core.call_recording_audit"] = "At",
        ["core.commitment_event"] = "At",
        ["core.confirmed_action_proposal"] = "PreparedAt",
        ["core.fact_conflict"] = "OpenedAt",
        ["core.goal_check_in"] = "RecordedAt",
        ["core.grant_event"] = "At",
        ["core.inbound_event"] = "ReceivedAt",
        ["core.source_document"] = "ImportedAt",
        ["core.watch_list_entry"] = "AddedAt",
        ["finance.change_log"] = "At",
        ["finance.credit_report"] = "ImportedAt",
        ["finance.transaction"] = "IngestedAt",
        ["health.change_log"] = "At",
        ["health.data_deletion"] = "At",
        ["health.resource"] = "IngestedAt",
        ["pets.change_log"] = "At",
        ["pets.extraction_candidate"] = "ExtractedAt",
        ["smarthome.control_event"] = "At",
        ["smarthome.state_change"] = "RecordedAt",
        ["vehicles.odometer_reading"] = "RecordedAt",
        ["vehicles.renewal"] = "RecordedAt",
        ["vehicles.service_record"] = "RecordedAt",
    };

    /// <summary>Turns a PascalCase name such as <c>PlaidItemId</c> into <c>plaid_item_id</c>.</summary>
    /// <param name="name">A property name.</param>
    /// <returns>The snake_case name.</returns>
    public static string ToSnakeCase(string name) => WordStart().Replace(name, "_").ToLowerInvariant();

    /// <summary>
    /// Names every mapped column by the rules. Call it last in <c>OnModelCreating</c>, after every entity is configured. A table
    /// without a creation or change column gets one that the database fills in (a trigger keeps <c>updated_at</c> current).
    /// </summary>
    /// <param name="builder">The model builder.</param>
    public static void Apply(ModelBuilder builder)
    {
        // Owned types kept inside a JSON column have no table columns of their own.
        foreach (var entity in builder.Model.GetEntityTypes().Where(e => e.GetTableName() is not null && !e.IsMappedToJson()).ToList())
        {
            var table = $"{entity.GetSchema()}.{entity.GetTableName()}";
            CreationProperties.TryGetValue(table, out var creation);
            // A row version is PostgreSQL's own xmin system column, which keeps its name.
            foreach (var property in entity.GetProperties().Where(p => !(p.ClrType == typeof(uint) && p.IsConcurrencyToken)))
                property.SetColumnName(property.Name == creation ? CreatedAt : ToSnakeCase(property.Name));

            AddTimestamp(entity, "CreatedAt", CreatedAt);
            if (!AppendOnlyTables.Contains(table))
                AddTimestamp(entity, "UpdatedAt", UpdatedAt);
        }
    }

    private static void AddTimestamp(IMutableEntityType entity, string name, string column)
    {
        if (entity.GetProperties().Any(p => p.GetColumnName() == column))
            return;
        var property = entity.AddProperty(name, typeof(DateTimeOffset));
        property.SetColumnName(column);
        property.SetDefaultValueSql("now()");
        property.ValueGenerated = ValueGenerated.OnAdd;
    }

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordStart();
}
