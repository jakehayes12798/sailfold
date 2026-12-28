using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data;

/// <summary>
/// The SQL shared by the migrations that remove the household ID and household row-level security (ADR-0025). Each lens has
/// its own migration history, so every step is safe to repeat and works in whichever order the histories are applied.
/// </summary>
public static class HouseholdKeyRemoval
{
    /// <summary>
    /// Removes every household policy, in all schemas, and turns row-level security off on those tables. Run it before
    /// dropping a household ID column: the policies of one schema depend on columns of another. Refuses a database holding
    /// more than one household, because without the column their records could no longer be told apart.
    /// </summary>
    /// <param name="migrationBuilder">The EF migration builder.</param>
    public static void DropPolicies(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            SELECT set_config('guardianeye.household_id', '', false);
            DO $removal$
            DECLARE
                households bigint;
                policy record;
            BEGIN
                SELECT count(*) INTO households FROM core.household;
                IF households > 1 THEN
                    RAISE EXCEPTION 'Cannot remove the household ID: core.household has % rows, and this database must hold exactly one household (ADR-0002). Nothing was changed. Next step: restore each household into a database of its own, delete the other households'' rows from this one, and migrate again.', households;
                END IF;

                FOR policy IN SELECT schemaname, tablename FROM pg_policies WHERE policyname = 'guardianeye_household_isolation'
                LOOP
                    EXECUTE format('DROP POLICY guardianeye_household_isolation ON %I.%I', policy.schemaname, policy.tablename);
                    EXECUTE format('ALTER TABLE %I.%I NO FORCE ROW LEVEL SECURITY', policy.schemaname, policy.tablename);
                    EXECUTE format('ALTER TABLE %I.%I DISABLE ROW LEVEL SECURITY', policy.schemaname, policy.tablename);
                END LOOP;
            END
            $removal$;
            """
        );

    /// <summary>
    /// Drops <c>core.current_household_id()</c> unless a column default in a schema not yet migrated still uses it, in which
    /// case that schema's migration drops it. Run it after dropping the columns.
    /// </summary>
    /// <param name="migrationBuilder">The EF migration builder.</param>
    public static void DropFunctionIfUnused(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DO $removal$
            BEGIN
                DROP FUNCTION IF EXISTS core.current_household_id();
            EXCEPTION WHEN dependent_objects_still_exist THEN
                NULL;
            END
            $removal$;
            """
        );

    /// <summary>The <c>Down</c> of a removal migration: the dropped column cannot be rebuilt.</summary>
    /// <param name="migration">The migration's name.</param>
    /// <returns>The exception to throw.</returns>
    public static NotSupportedException CannotRevert(string migration) =>
        new(
            $"The migration '{migration}' cannot be reverted: it drops the household ID columns and row-level security (ADR-0025). Next step: restore the backup taken before the upgrade, then run the matching older release."
        );
}
