using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Scopes smart home tables to their current household and, where they have one, their audience (ADR-0002).</summary>
[DbContext(typeof(SmartHomeDbContext))]
[Migration("20261222151100_EnableHouseholdRowLevelSecurity")]
public sealed class EnableHouseholdRowLevelSecurity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            SmartHomeDbContext.Schema,
            new Dictionary<string, string>
            {
                ["connection"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
                ["entity"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId",
                    subjectNullable: true
                ),
                ["state_change"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId",
                    subjectNullable: true
                ),
                ["sync_run"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
            }
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        HouseholdRowLevelSecurity.Disable(
            migrationBuilder,
            SmartHomeDbContext.Schema,
            "connection",
            "entity",
            "state_change",
            "sync_run"
        );
}
