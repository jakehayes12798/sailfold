using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Pets.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0024).</summary>
public partial class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "FK_care_share_household_HouseholdId",
            schema: "pets",
            table: "care_share");

        migrationBuilder.DropForeignKey(
            name: "FK_clinic_household_HouseholdId",
            schema: "pets",
            table: "clinic");

        migrationBuilder.DropIndex(
            name: "IX_clinic_HouseholdId_NameKey",
            schema: "pets",
            table: "clinic");

        migrationBuilder.DropIndex(
            name: "IX_care_share_HouseholdId",
            schema: "pets",
            table: "care_share");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "pets",
            table: "clinic");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "pets",
            table: "change_log");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "pets",
            table: "care_share");

        migrationBuilder.CreateIndex(
            name: "IX_clinic_NameKey",
            schema: "pets",
            table: "clinic",
            column: "NameKey",
            unique: true);

        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
