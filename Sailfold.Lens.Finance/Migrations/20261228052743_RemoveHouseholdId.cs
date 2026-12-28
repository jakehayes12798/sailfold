using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Finance.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0025).</summary>
public partial class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "FK_account_household_HouseholdId",
            schema: "finance",
            table: "account");

        migrationBuilder.DropForeignKey(
            name: "FK_credit_report_household_HouseholdId",
            schema: "finance",
            table: "credit_report");

        migrationBuilder.DropForeignKey(
            name: "FK_investment_holding_household_HouseholdId",
            schema: "finance",
            table: "investment_holding");

        migrationBuilder.DropForeignKey(
            name: "FK_liability_household_HouseholdId",
            schema: "finance",
            table: "liability");

        migrationBuilder.DropForeignKey(
            name: "FK_liability_observation_credit_report_CreditReportId_Househol~",
            schema: "finance",
            table: "liability_observation");

        migrationBuilder.DropForeignKey(
            name: "FK_liability_observation_liability_LiabilityId_HouseholdId_Sub~",
            schema: "finance",
            table: "liability_observation");

        migrationBuilder.DropForeignKey(
            name: "FK_plaid_item_household_HouseholdId",
            schema: "finance",
            table: "plaid_item");

        migrationBuilder.DropForeignKey(
            name: "FK_recurring_decision_household_HouseholdId",
            schema: "finance",
            table: "recurring_decision");

        migrationBuilder.DropIndex(
            name: "IX_recurring_decision_HouseholdId",
            schema: "finance",
            table: "recurring_decision");

        migrationBuilder.DropIndex(
            name: "IX_plaid_item_HouseholdId",
            schema: "finance",
            table: "plaid_item");

        migrationBuilder.DropIndex(
            name: "IX_liability_observation_CreditReportId_HouseholdId_SubjectId",
            schema: "finance",
            table: "liability_observation");

        migrationBuilder.DropIndex(
            name: "IX_liability_observation_LiabilityId_HouseholdId_SubjectId",
            schema: "finance",
            table: "liability_observation");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_liability_Id_HouseholdId_SubjectId",
            schema: "finance",
            table: "liability");

        migrationBuilder.DropIndex(
            name: "IX_liability_HouseholdId",
            schema: "finance",
            table: "liability");

        migrationBuilder.DropIndex(
            name: "IX_investment_holding_HouseholdId",
            schema: "finance",
            table: "investment_holding");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_credit_report_Id_HouseholdId_SubjectId",
            schema: "finance",
            table: "credit_report");

        migrationBuilder.DropIndex(
            name: "IX_credit_report_HouseholdId",
            schema: "finance",
            table: "credit_report");

        migrationBuilder.DropIndex(
            name: "IX_account_HouseholdId",
            schema: "finance",
            table: "account");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "recurring_decision");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "plaid_item");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "liability_observation");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "liability");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "investment_holding");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "ingest_run");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "finance_transaction");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "credit_report");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "change_log");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "finance",
            table: "account");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_liability_Id_SubjectId",
            schema: "finance",
            table: "liability",
            columns: new[] { "Id", "SubjectId" });

        migrationBuilder.AddUniqueConstraint(
            name: "AK_credit_report_Id_SubjectId",
            schema: "finance",
            table: "credit_report",
            columns: new[] { "Id", "SubjectId" });

        migrationBuilder.CreateIndex(
            name: "IX_liability_observation_CreditReportId_SubjectId",
            schema: "finance",
            table: "liability_observation",
            columns: new[] { "CreditReportId", "SubjectId" });

        migrationBuilder.CreateIndex(
            name: "IX_liability_observation_LiabilityId_SubjectId",
            schema: "finance",
            table: "liability_observation",
            columns: new[] { "LiabilityId", "SubjectId" });

        migrationBuilder.AddForeignKey(
            name: "FK_liability_observation_credit_report_CreditReportId_SubjectId",
            schema: "finance",
            table: "liability_observation",
            columns: new[] { "CreditReportId", "SubjectId" },
            principalSchema: "finance",
            principalTable: "credit_report",
            principalColumns: new[] { "Id", "SubjectId" },
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_liability_observation_liability_LiabilityId_SubjectId",
            schema: "finance",
            table: "liability_observation",
            columns: new[] { "LiabilityId", "SubjectId" },
            principalSchema: "finance",
            principalTable: "liability",
            principalColumns: new[] { "Id", "SubjectId" },
            onDelete: ReferentialAction.Restrict);

        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
