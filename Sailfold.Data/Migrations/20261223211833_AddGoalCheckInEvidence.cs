using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <inheritdoc />
public partial class AddGoalCheckInEvidence : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Evidence",
            schema: "core",
            table: "goal_check_in",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_goal_check_in_GoalId_Date_Evidence",
            schema: "core",
            table: "goal_check_in",
            columns: new[] { "GoalId", "Date", "Evidence" },
            unique: true,
            filter: "\"Evidence\" IS NOT NULL AND NOT \"IsSuperseded\" AND NOT \"IsRemoval\"");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_goal_check_in_GoalId_Date_Evidence",
            schema: "core",
            table: "goal_check_in");

        migrationBuilder.DropColumn(
            name: "Evidence",
            schema: "core",
            table: "goal_check_in");
    }
}
