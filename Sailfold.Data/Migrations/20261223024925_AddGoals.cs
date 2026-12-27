using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Goals, pauses, check-ins and shares, scoped to the household by row-level security.</summary>
public partial class AddGoals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "goal",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(
                    type: "character varying(200)",
                    maxLength: 200,
                    nullable: false
                ),
                TitleKey = table.Column<string>(
                    type: "character varying(200)",
                    maxLength: 200,
                    nullable: false
                ),
                Target = table.Column<decimal>(
                    type: "numeric(18,4)",
                    precision: 18,
                    scale: 4,
                    nullable: false
                ),
                Unit = table.Column<string>(
                    type: "character varying(40)",
                    maxLength: 40,
                    nullable: false
                ),
                Period = table.Column<string>(
                    type: "character varying(10)",
                    maxLength: 10,
                    nullable: false
                ),
                Weekdays = table.Column<int>(type: "integer", nullable: false),
                TimeZone = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: false
                ),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                EndsOn = table.Column<DateOnly>(type: "date", nullable: true),
                ArchivedOn = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                CreatedBy = table.Column<string>(
                    type: "character varying(400)",
                    maxLength: 400,
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_goal", x => x.Id);
                table.ForeignKey(
                    name: "FK_goal_data_subject_OwnerPersonId",
                    column: x => x.OwnerPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_goal_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "goal_check_in",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(
                    type: "numeric(18,4)",
                    precision: 18,
                    scale: 4,
                    nullable: false
                ),
                Note = table.Column<string>(
                    type: "character varying(1000)",
                    maxLength: 1000,
                    nullable: true
                ),
                RecordedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                RecordedBy = table.Column<string>(
                    type: "character varying(400)",
                    maxLength: 400,
                    nullable: false
                ),
                SupersedesId = table.Column<Guid>(type: "uuid", nullable: true),
                IsSuperseded = table.Column<bool>(type: "boolean", nullable: false),
                IsRemoval = table.Column<bool>(type: "boolean", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_goal_check_in", x => x.Id);
                table.ForeignKey(
                    name: "FK_goal_check_in_goal_GoalId",
                    column: x => x.GoalId,
                    principalSchema: "core",
                    principalTable: "goal",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                );
                table.ForeignKey(
                    name: "FK_goal_check_in_goal_check_in_SupersedesId",
                    column: x => x.SupersedesId,
                    principalSchema: "core",
                    principalTable: "goal_check_in",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "goal_pause",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                EndsOn = table.Column<DateOnly>(type: "date", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_goal_pause", x => x.Id);
                table.ForeignKey(
                    name: "FK_goal_pause_goal_GoalId",
                    column: x => x.GoalId,
                    principalSchema: "core",
                    principalTable: "goal",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "goal_share",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                GranteePersonId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                RevokedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                RevokedBy = table.Column<Guid>(type: "uuid", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_goal_share", x => x.Id);
                table.ForeignKey(
                    name: "FK_goal_share_data_subject_GranteePersonId",
                    column: x => x.GranteePersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_goal_share_goal_GoalId",
                    column: x => x.GoalId,
                    principalSchema: "core",
                    principalTable: "goal",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_HouseholdId_OwnerPersonId_TitleKey",
            schema: "core",
            table: "goal",
            columns: new[] { "HouseholdId", "OwnerPersonId", "TitleKey" },
            unique: true,
            filter: "\"ArchivedOn\" IS NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_OwnerPersonId",
            schema: "core",
            table: "goal",
            column: "OwnerPersonId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_check_in_GoalId_Date",
            schema: "core",
            table: "goal_check_in",
            columns: new[] { "GoalId", "Date" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_check_in_SupersedesId",
            schema: "core",
            table: "goal_check_in",
            column: "SupersedesId",
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_pause_GoalId",
            schema: "core",
            table: "goal_pause",
            column: "GoalId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_share_GoalId_GranteePersonId",
            schema: "core",
            table: "goal_share",
            columns: new[] { "GoalId", "GranteePersonId" },
            unique: true,
            filter: "\"RevokedAt\" IS NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_goal_share_GranteePersonId",
            schema: "core",
            table: "goal_share",
            column: "GranteePersonId"
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["goal"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "OwnerPersonId"
                ),
                ["goal_pause"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
                ["goal_check_in"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
                ["goal_share"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "GranteePersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "goal_check_in", schema: "core");

        migrationBuilder.DropTable(name: "goal_pause", schema: "core");

        migrationBuilder.DropTable(name: "goal_share", schema: "core");

        migrationBuilder.DropTable(name: "goal", schema: "core");
    }
}
