using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <inheritdoc />
public partial class _20261220043525_AddCallRecordingTranscripts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "call_recording_transcript",
            schema: "core",
            columns: table => new
            {
                RecordingId = table.Column<Guid>(type: "uuid", nullable: false),
                Text = table.Column<string>(
                    type: "character varying(24000)",
                    maxLength: 24000,
                    nullable: false
                ),
                EngineVersion = table.Column<string>(
                    type: "character varying(80)",
                    maxLength: 80,
                    nullable: false
                ),
                Model = table.Column<string>(
                    type: "character varying(120)",
                    maxLength: 120,
                    nullable: false
                ),
                Language = table.Column<string>(
                    type: "character varying(16)",
                    maxLength: 16,
                    nullable: true
                ),
                GeneratedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_call_recording_transcript", x => x.RecordingId);
                table.ForeignKey(
                    name: "FK_call_recording_transcript_call_recording_RecordingId",
                    column: x => x.RecordingId,
                    principalSchema: "core",
                    principalTable: "call_recording",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                );
            }
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            CoreModel.Schema,
            new Dictionary<string, string>
            {
                ["call_recording_transcript"] = """
                EXISTS (
                    SELECT 1 FROM core.call_recording AS scoped_recording
                    WHERE scoped_recording."Id" = "RecordingId"
                        AND scoped_recording."HouseholdId" = core.current_household_id()
                )
                """,
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "call_recording_transcript", schema: "core");
    }
}
