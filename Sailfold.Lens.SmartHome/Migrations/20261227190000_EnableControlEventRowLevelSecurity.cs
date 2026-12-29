using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Scopes the smart home control log to its household (ADR-0002).</summary>
[DbContext(typeof(SmartHomeDbContext))]
[Migration("20261227190000_EnableControlEventRowLevelSecurity")]
public sealed class EnableControlEventRowLevelSecurity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            SmartHomeDbContext.Schema,
            new Dictionary<string, string>
            {
                ["control_event"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
            }
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        HouseholdRowLevelSecurity.Disable(migrationBuilder, SmartHomeDbContext.Schema, "control_event");
}
