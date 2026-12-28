using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

namespace Sailfold.Lens.Wellness.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0025).</summary>
[DbContext(typeof(WellnessDbContext))]
[Migration("20261228060000_RemoveHouseholdId")]
public sealed class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);
        migrationBuilder.Sql(
            """
            ALTER TABLE wellness.usage_app DROP COLUMN "HouseholdId";
            ALTER TABLE wellness.usage_day DROP COLUMN "HouseholdId";
            ALTER TABLE wellness.usage_device DROP COLUMN "HouseholdId";
            """
        );
        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
