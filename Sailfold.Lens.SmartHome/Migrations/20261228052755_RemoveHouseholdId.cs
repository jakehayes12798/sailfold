using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0025).</summary>
public partial class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "FK_connection_household_HouseholdId",
            schema: "smarthome",
            table: "connection");

        migrationBuilder.DropIndex(
            name: "IX_control_event_HouseholdId_At",
            schema: "smarthome",
            table: "control_event");

        migrationBuilder.DropIndex(
            name: "IX_connection_HouseholdId",
            schema: "smarthome",
            table: "connection");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "smarthome",
            table: "sync_run");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "smarthome",
            table: "state_change");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "smarthome",
            table: "entity");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "smarthome",
            table: "control_event");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "smarthome",
            table: "connection");

        migrationBuilder.CreateIndex(
            name: "IX_control_event_At",
            schema: "smarthome",
            table: "control_event",
            column: "At");

        // One live hub. EF Core cannot model an index on a constant.
        migrationBuilder.Sql(
            """
            CREATE UNIQUE INDEX ux_connection_one_live_hub ON smarthome.connection ((true)) WHERE "Status" <> 'disconnected';
            """
        );

        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
