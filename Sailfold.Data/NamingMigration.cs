using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data;

/// <summary>
/// The statements the <c>ApplyNamingStandard</c> migrations share. Every change renames in place, so existing rows survive.
/// </summary>
public static class NamingMigration
{
    /// <summary>The function that sets <c>updated_at</c> when a row changes; the core migration creates it.</summary>
    public const string CreateTouchFunction =
        """
        CREATE FUNCTION core.touch_updated_at()
        RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            NEW.updated_at := now();
            RETURN NEW;
        END;
        $$;
        """;

    /// <summary>Renames a primary key, foreign key or unique constraint without rebuilding it.</summary>
    /// <param name="migrationBuilder">The migration builder.</param>
    /// <param name="table">The table as <c>schema.table</c>, under its new name.</param>
    /// <param name="from">The current constraint name.</param>
    /// <param name="to">The new constraint name.</param>
    public static void RenameConstraint(MigrationBuilder migrationBuilder, string table, string from, string to) =>
        migrationBuilder.Sql($"""ALTER TABLE {table} RENAME CONSTRAINT "{from}" TO "{to}";""");

    /// <summary>
    /// Gives rows that existed before <c>created_at</c> did the closest time the table already records. Call it before
    /// <see cref="KeepUpdatedAt">KeepUpdatedAt</see>, so the copy does not count as a change.
    /// </summary>
    /// <param name="migrationBuilder">The migration builder.</param>
    /// <param name="table">The table as <c>schema.table</c>.</param>
    /// <param name="source">The column to copy.</param>
    public static void BackfillCreatedAt(MigrationBuilder migrationBuilder, string table, string source) =>
        migrationBuilder.Sql($"UPDATE {table} SET created_at = {source};");

    /// <summary>Adds the trigger that keeps a table's <c>updated_at</c> current.</summary>
    /// <param name="migrationBuilder">The migration builder.</param>
    /// <param name="tables">The tables as <c>schema.table</c>.</param>
    public static void KeepUpdatedAt(MigrationBuilder migrationBuilder, params string[] tables)
    {
        foreach (var table in tables)
            migrationBuilder.Sql($"CREATE TRIGGER touch_updated_at BEFORE UPDATE ON {table} FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();");
    }

    /// <summary>The error a naming migration throws when asked to revert.</summary>
    /// <param name="context">The <c>DbContext</c> whose migration was asked to revert.</param>
    /// <returns>The exception to throw.</returns>
    public static NotSupportedException CannotRevert(string context) =>
        new(
            $"The ApplyNamingStandard migration of {context} cannot be reverted: it renames tables, columns and constraints that the other contexts and the database functions rely on. "
                + "Next step: restore the backup taken before the upgrade, then run the earlier release."
        );
}
