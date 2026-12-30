using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <inheritdoc />
public partial class _20261230193405_AddConfirmedActionReviewPayload : Migration
{
    private const string OutcomeConstraint = "ck_confirmed_action_proposal_outcome";
    private const string Outcomes =
        "'applied', 'denied', 'expired', 'resource-changed', 'provider-failed', 'disconnect-pending', 'cleanup-pending', 'sync-running'";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "review_payload",
            schema: "mobile",
            table: "confirmed_action_proposal",
            type: "jsonb",
            nullable: true);
        migrationBuilder.DropCheckConstraint(OutcomeConstraint, "confirmed_action_proposal", "mobile");
        migrationBuilder.AddCheckConstraint(
            OutcomeConstraint, "confirmed_action_proposal", $"outcome IN ({Outcomes}, 'unchanged')", "mobile");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE mobile.confirmed_action_proposal SET outcome = 'applied' WHERE outcome = 'unchanged'");
        migrationBuilder.DropCheckConstraint(OutcomeConstraint, "confirmed_action_proposal", "mobile");
        migrationBuilder.AddCheckConstraint(
            OutcomeConstraint, "confirmed_action_proposal", $"outcome IN ({Outcomes})", "mobile");
        migrationBuilder.DropColumn(
            name: "review_payload",
            schema: "mobile",
            table: "confirmed_action_proposal");
    }
}
