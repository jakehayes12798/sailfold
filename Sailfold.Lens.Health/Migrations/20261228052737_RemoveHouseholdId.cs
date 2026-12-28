using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Health.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0025).</summary>
public partial class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "FK_health_connection_household_HouseholdId",
            schema: "health",
            table: "health_connection");

        migrationBuilder.DropForeignKey(
            name: "FK_provider_household_HouseholdId",
            schema: "health",
            table: "provider");

        migrationBuilder.DropIndex(
            name: "IX_provider_HouseholdId_Name",
            schema: "health",
            table: "provider");

        migrationBuilder.DropIndex(
            name: "IX_health_connection_HouseholdId",
            schema: "health",
            table: "health_connection");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "health",
            table: "resource");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "health",
            table: "provider");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "health",
            table: "ingest_run");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "health",
            table: "health_connection");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "health",
            table: "data_deletion");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "health",
            table: "change_log");

        migrationBuilder.CreateIndex(
            name: "IX_provider_Name",
            schema: "health",
            table: "provider",
            column: "Name",
            unique: true);

        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
