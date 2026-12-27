using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Adds attached photos and their append-only history, both scoped to the household (ADR-0012).</summary>
public partial class _20261224164326_AddAttachments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "attachment",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                Domain = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                RecordKind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                RecordId = table.Column<Guid>(type: "uuid", nullable: false),
                FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StoragePath = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Caption = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AddedBy = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_attachment", x => x.Id);
                table.ForeignKey(
                    name: "FK_attachment_data_subject_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_attachment_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "attachment_audit",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                AttachmentId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CallerPersonId = table.Column<Guid>(type: "uuid", nullable: true),
                Actor = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                Origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                RequestId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_attachment_audit", x => x.Id);
                table.ForeignKey(
                    name: "FK_attachment_audit_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_attachment_HouseholdId_RecordKind_RecordId_Sha256",
            schema: "core",
            table: "attachment",
            columns: new[] { "HouseholdId", "RecordKind", "RecordId", "Sha256" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_attachment_Sha256",
            schema: "core",
            table: "attachment",
            column: "Sha256");

        migrationBuilder.CreateIndex(
            name: "IX_attachment_SubjectId",
            schema: "core",
            table: "attachment",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_attachment_audit_AttachmentId",
            schema: "core",
            table: "attachment_audit",
            column: "AttachmentId");

        migrationBuilder.CreateIndex(
            name: "IX_attachment_audit_HouseholdId",
            schema: "core",
            table: "attachment_audit",
            column: "HouseholdId");

        migrationBuilder.CreateIndex(
            name: "IX_attachment_audit_SubjectId",
            schema: "core",
            table: "attachment_audit",
            column: "SubjectId");

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            CoreModel.Schema,
            new Dictionary<string, string>
            {
                ["attachment"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId"
                ),
                ["attachment_audit"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId"
                ),
            }
        );
        migrationBuilder.Sql(
            """
            CREATE TRIGGER attachment_audit_no_update_or_delete BEFORE UPDATE OR DELETE ON core.attachment_audit
            FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();
            CREATE TRIGGER attachment_audit_no_truncate BEFORE TRUNCATE ON core.attachment_audit
            FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();
            """
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "attachment",
            schema: "core");

        migrationBuilder.DropTable(
            name: "attachment_audit",
            schema: "core");
    }
}
