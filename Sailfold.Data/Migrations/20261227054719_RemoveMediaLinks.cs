using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>
/// Removes the linked media server accounts with their stored sign-ins, and the alert for that server not answering. The watch
/// list is kept.
/// </summary>
public partial class RemoveMediaLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "media_link",
            schema: "core");

        // Nothing reports this condition any more, so an open alert would never clear. Row-level security is forced on the
        // table and a migration has no household, so it is lifted for the one statement, inside the migration's transaction.
        // Deliveries go with the alert by their foreign key.
        migrationBuilder.Sql(
            """
            ALTER TABLE core.host_alert NO FORCE ROW LEVEL SECURITY;
            DELETE FROM core.host_alert WHERE "Key" NOT IN ('watch', 'backup') AND "Key" NOT LIKE 'space:%';
            ALTER TABLE core.host_alert FORCE ROW LEVEL SECURITY;
            """
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "media_link",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                IsShared = table.Column<bool>(type: "boolean", nullable: false),
                LinkedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                ProtectedToken = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_media_link", x => x.Id);
                table.ForeignKey(
                    name: "FK_media_link_data_subject_PersonId",
                    column: x => x.PersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_media_link_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_media_link_HouseholdId",
            schema: "core",
            table: "media_link",
            column: "HouseholdId",
            unique: true,
            filter: "\"IsShared\"");

        migrationBuilder.CreateIndex(
            name: "IX_media_link_HouseholdId_PersonId",
            schema: "core",
            table: "media_link",
            columns: new[] { "HouseholdId", "PersonId" },
            unique: true,
            filter: "NOT \"IsShared\"");

        migrationBuilder.CreateIndex(
            name: "IX_media_link_PersonId",
            schema: "core",
            table: "media_link",
            column: "PersonId");

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["media_link"] = HouseholdRowLevelSecurity.HouseholdPredicate("HouseholdId", "PersonId"),
            }
        );
    }
}
