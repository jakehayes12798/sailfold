using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Household commitments and their append-only history, scoped to the household by row-level security.</summary>
public partial class AddCommitments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "commitment",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                TitleKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Visibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SharedWith = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_commitment", x => x.Id);
                table.ForeignKey(
                    name: "FK_commitment_data_subject_OwnerPersonId",
                    column: x => x.OwnerPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_commitment_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "commitment_event",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                CommitmentId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                Visibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_commitment_event", x => x.Id);
                table.ForeignKey(
                    name: "FK_commitment_event_commitment_CommitmentId",
                    column: x => x.CommitmentId,
                    principalSchema: "core",
                    principalTable: "commitment",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_commitment_event_data_subject_ActorPersonId",
                    column: x => x.ActorPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_commitment_event_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_commitment_HouseholdId_OwnerPersonId_TitleKey_DueOn",
            schema: "core",
            table: "commitment",
            columns: new[] { "HouseholdId", "OwnerPersonId", "TitleKey", "DueOn" },
            unique: true,
            filter: "\"Status\" = 'open'")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_commitment_OwnerPersonId",
            schema: "core",
            table: "commitment",
            column: "OwnerPersonId");

        migrationBuilder.CreateIndex(
            name: "IX_commitment_event_ActorPersonId",
            schema: "core",
            table: "commitment_event",
            column: "ActorPersonId");

        migrationBuilder.CreateIndex(
            name: "IX_commitment_event_CommitmentId_At",
            schema: "core",
            table: "commitment_event",
            columns: new[] { "CommitmentId", "At" });

        migrationBuilder.CreateIndex(
            name: "IX_commitment_event_HouseholdId",
            schema: "core",
            table: "commitment_event",
            column: "HouseholdId");

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            CoreModel.Schema,
            new Dictionary<string, string>
            {
                ["commitment"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "OwnerPersonId"
                ),
                ["commitment_event"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "ActorPersonId"
                ),
            }
        );

        // The history is append-only, like the other audit tables.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER commitment_event_no_update_or_delete BEFORE UPDATE OR DELETE ON core.commitment_event
            FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();
            CREATE TRIGGER commitment_event_no_truncate BEFORE TRUNCATE ON core.commitment_event
            FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();
            """
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "commitment_event",
            schema: "core");

        migrationBuilder.DropTable(
            name: "commitment",
            schema: "core");
    }
}
