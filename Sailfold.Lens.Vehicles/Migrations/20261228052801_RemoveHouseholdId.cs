using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Vehicles.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0025).</summary>
public partial class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "vehicles",
            table: "vehicle_driver");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "vehicles",
            table: "vehicle");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "vehicles",
            table: "service_record");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "vehicles",
            table: "renewal");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "vehicles",
            table: "odometer_reading");

        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
