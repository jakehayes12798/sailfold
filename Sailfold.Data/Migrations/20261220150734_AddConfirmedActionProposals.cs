using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <inheritdoc />
public partial class _20261220150734_AddConfirmedActionProposals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "confirmed_action_proposal",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(
                    type: "character varying(80)",
                    maxLength: 80,
                    nullable: false
                ),
                ResourceVersion = table.Column<Guid>(type: "uuid", nullable: false),
                Hash = table.Column<string>(
                    type: "character varying(64)",
                    maxLength: 64,
                    nullable: false
                ),
                IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                PreparedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                ExpiresAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                ReceiptId = table.Column<Guid>(type: "uuid", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                Outcome = table.Column<string>(
                    type: "character varying(32)",
                    maxLength: 32,
                    nullable: true
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_confirmed_action_proposal", x => x.Id);
            }
        );

        // The table has no household column, so scope rows through the person who owns the proposal.
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            CoreModel.Schema,
            new Dictionary<string, string>
            {
                ["confirmed_action_proposal"] = HouseholdRowLevelSecurity.SubjectPredicate(
                    "PersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "confirmed_action_proposal", schema: "core");
    }
}
