using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data;

/// <summary>
/// Legacy: the household row-level policies that older migrations create. Used only by historical migrations until they are
/// rebaselined (Issue #195); new code must not call it. The policies are removed again by
/// <see cref="HouseholdKeyRemoval">HouseholdKeyRemoval</see>, and none is created once the household ID columns are gone.
/// </summary>
public static partial class HouseholdRowLevelSecurity
{
    private const string PolicyName = "guardianeye_household_isolation";

    /// <summary>Builds a policy predicate requiring a subject reference to belong to this household.</summary>
    /// <param name="subjectIdColumn">The quoted subject id column on the protected table.</param>
    /// <param name="nullable">Whether a null subject id is allowed for household-wide rows.</param>
    /// <returns>A PostgreSQL expression that scopes the subject reference to the current household.</returns>
    /// <exception cref="ArgumentException">The subject column is not a valid PostgreSQL identifier.</exception>
    public static string SubjectPredicate(string subjectIdColumn, bool nullable = false)
    {
        ValidateIdentifier(subjectIdColumn);
        var exists = SubjectExists(subjectIdColumn);
        return nullable
            ? $"(core.current_household_id() IS NOT NULL AND (\"{subjectIdColumn}\" IS NULL OR {exists}))"
            : exists;
    }

    /// <summary>Builds a policy predicate requiring a household id and optional subject reference to match.</summary>
    /// <param name="householdIdColumn">The quoted household id column on the protected table.</param>
    /// <param name="subjectIdColumn">Optional quoted subject id column to validate as well.</param>
    /// <param name="subjectNullable">Whether the subject column may be null for household-wide rows.</param>
    /// <returns>A PostgreSQL expression that scopes the row and optional subject to the current household.</returns>
    /// <exception cref="ArgumentException">A supplied column is not a valid PostgreSQL identifier.</exception>
    public static string HouseholdPredicate(
        string householdIdColumn = "HouseholdId",
        string? subjectIdColumn = null,
        bool subjectNullable = false
    )
    {
        ValidateIdentifier(householdIdColumn);
        var household = $"\"{householdIdColumn}\" = core.current_household_id()";
        return subjectIdColumn is null
            ? household
            : household + " AND " + SubjectPredicate(subjectIdColumn, subjectNullable);
    }

    /// <summary>Builds a predicate requiring a pet child row to join to a pet in this household.</summary>
    /// <param name="petIdColumn">The quoted pet id column on the protected table.</param>
    /// <returns>A PostgreSQL expression that scopes the pet relationship to the current household.</returns>
    /// <exception cref="ArgumentException">The pet id column is not a valid PostgreSQL identifier.</exception>
    public static string PetPredicate(string petIdColumn)
    {
        ValidateIdentifier(petIdColumn);
        return $"EXISTS (SELECT 1 FROM pets.pet AS scoped_pet JOIN core.data_subject AS scoped_subject ON scoped_subject.\"Id\" = scoped_pet.\"SubjectId\" WHERE scoped_pet.\"SubjectId\" = \"{petIdColumn}\" AND scoped_subject.\"HouseholdId\" = core.current_household_id())";
    }

    /// <summary>
    /// Readies a historical migration that needs the household session setting: creates <c>core.current_household_id()</c> if the
    /// removal migration has already dropped it, and sets the setting from the one household row, so that old column defaults
    /// resolve and old data statements still see rows behind forced row-level security. The app no longer sets it on connect.
    /// </summary>
    /// <param name="migrationBuilder">The EF migration builder.</param>
    public static void PrepareHistoricalMigration(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION core.current_household_id()
            RETURNS uuid
            LANGUAGE sql
            STABLE
            AS $function$
                SELECT CASE
                    WHEN current_setting('guardianeye.household_id', true) ~
                        '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
                    THEN current_setting('guardianeye.household_id', true)::uuid
                    ELSE NULL::uuid
                END
            $function$;
            SELECT set_config('guardianeye.household_id', '', false);
            SELECT set_config('guardianeye.household_id',
                -- The core migrations may already have renamed "Id" to id, so the column is read by either name.
                COALESCE((SELECT COALESCE(to_jsonb(h)->>'id', to_jsonb(h)->>'Id') FROM core.household h ORDER BY 1 LIMIT 1), ''), false);
            """
        );

    /// <summary>
    /// Enables and forces row-level security for each table and policy predicate. Does nothing when
    /// <c>core.data_subject</c> no longer has a household ID, which is the case when a lens's older migrations run on a new
    /// database after the core migrations.
    /// </summary>
    /// <param name="migrationBuilder">The EF migration builder.</param>
    /// <param name="schema">The schema containing the tables.</param>
    /// <param name="tablePredicates">Table names paired with trusted SQL predicates.</param>
    /// <exception cref="ArgumentException">The schema or a table name is not a valid PostgreSQL identifier.</exception>
    public static void Enable(
        MigrationBuilder migrationBuilder,
        string schema,
        IReadOnlyDictionary<string, string> tablePredicates
    )
    {
        ValidateIdentifier(schema);
        foreach (var (table, predicate) in tablePredicates)
        {
            ValidateIdentifier(table);
            migrationBuilder.Sql(
                $"""
                DO $legacy$
                BEGIN
                    IF EXISTS (SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'core' AND table_name = 'data_subject' AND column_name = 'HouseholdId') THEN
                        ALTER TABLE "{schema}"."{table}" ENABLE ROW LEVEL SECURITY;
                        ALTER TABLE "{schema}"."{table}" FORCE ROW LEVEL SECURITY;
                        CREATE POLICY {PolicyName} ON "{schema}"."{table}"
                            USING ({predicate})
                            WITH CHECK ({predicate});
                    END IF;
                END
                $legacy$;
                """
            );
        }
    }

    /// <summary>Removes row-level policies and disables row-level security for each named table.</summary>
    /// <param name="migrationBuilder">The EF migration builder.</param>
    /// <param name="schema">The schema containing the tables.</param>
    /// <param name="tables">The table names previously protected by <see cref="Enable">Enable</see>.</param>
    /// <exception cref="ArgumentException">The schema or a table name is not a valid PostgreSQL identifier.</exception>
    public static void Disable(
        MigrationBuilder migrationBuilder,
        string schema,
        params string[] tables
    )
    {
        ValidateIdentifier(schema);
        foreach (var table in tables)
        {
            ValidateIdentifier(table);
            migrationBuilder.Sql(
                $"""
                DROP POLICY IF EXISTS {PolicyName} ON "{schema}"."{table}";
                ALTER TABLE "{schema}"."{table}" NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE "{schema}"."{table}" DISABLE ROW LEVEL SECURITY;
                """
            );
        }
    }

    private static void ValidateIdentifier(string value)
    {
        if (!IdentifierPattern().IsMatch(value))
            throw new ArgumentException(
                $"'{value}' is not a valid RLS identifier; use an ASCII letter followed by ASCII letters, digits, or underscores.",
                nameof(value)
            );
    }

    private static string SubjectExists(string subjectIdColumn) =>
        $"EXISTS (SELECT 1 FROM core.data_subject AS scoped_subject WHERE scoped_subject.\"Id\" = \"{subjectIdColumn}\" AND scoped_subject.\"HouseholdId\" = core.current_household_id())";

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierPattern();
}
