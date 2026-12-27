using System;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Finance.Migrations;

/// <inheritdoc />
public partial class _20261222175009_AddRecurringDecisions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "recurring_decision",
            schema: "finance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                SeriesId = table.Column<string>(
                    type: "character varying(32)",
                    maxLength: 32,
                    nullable: false
                ),
                Status = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: true
                ),
                DisplayName = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: true
                ),
                Cadence = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: true
                ),
                CancelledOn = table.Column<DateOnly>(type: "date", nullable: true),
                MergedIntoSeriesId = table.Column<string>(
                    type: "character varying(32)",
                    maxLength: 32,
                    nullable: true
                ),
                UpdatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_recurring_decision", x => x.Id);
                table.ForeignKey(
                    name: "FK_recurring_decision_data_subject_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_recurring_decision_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_recurring_decision_HouseholdId",
            schema: "finance",
            table: "recurring_decision",
            column: "HouseholdId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_recurring_decision_SubjectId_SeriesId",
            schema: "finance",
            table: "recurring_decision",
            columns: new[] { "SubjectId", "SeriesId" },
            unique: true
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            FinanceDbContext.Schema,
            new Dictionary<string, string>
            {
                ["recurring_decision"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "recurring_decision", schema: "finance");
    }
}
