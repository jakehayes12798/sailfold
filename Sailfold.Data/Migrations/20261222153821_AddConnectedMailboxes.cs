using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Connected Google mailboxes, scoped to the household by row-level security.</summary>
public partial class AddConnectedMailboxes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "connected_mailbox",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                Alias = table.Column<string>(
                    type: "character varying(40)",
                    maxLength: 40,
                    nullable: false
                ),
                IsShared = table.Column<bool>(type: "boolean", nullable: false),
                TokenSecretId = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: false
                ),
                ConnectedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_connected_mailbox", x => x.Id);
                table.ForeignKey(
                    name: "FK_connected_mailbox_data_subject_OwnerPersonId",
                    column: x => x.OwnerPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_connected_mailbox_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_connected_mailbox_HouseholdId_Alias",
            schema: "core",
            table: "connected_mailbox",
            columns: new[] { "HouseholdId", "Alias" },
            unique: true,
            filter: "\"IsShared\""
        );

        migrationBuilder.CreateIndex(
            name: "IX_connected_mailbox_HouseholdId_OwnerPersonId_Alias",
            schema: "core",
            table: "connected_mailbox",
            columns: new[] { "HouseholdId", "OwnerPersonId", "Alias" },
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_connected_mailbox_OwnerPersonId",
            schema: "core",
            table: "connected_mailbox",
            column: "OwnerPersonId"
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["connected_mailbox"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "OwnerPersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "connected_mailbox", schema: "core");
    }
}
