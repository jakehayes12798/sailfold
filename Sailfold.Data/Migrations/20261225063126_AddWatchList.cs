using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>The household watch list, scoped to the household by row-level security.</summary>
public partial class AddWatchList : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "watch_list_entry",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                TitleKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Year = table.Column<int>(type: "integer", nullable: true),
                AddedByPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_watch_list_entry", x => x.Id);
                table.ForeignKey(
                    name: "FK_watch_list_entry_data_subject_AddedByPersonId",
                    column: x => x.AddedByPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_watch_list_entry_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_watch_list_entry_AddedByPersonId",
            schema: "core",
            table: "watch_list_entry",
            column: "AddedByPersonId");

        migrationBuilder.CreateIndex(
            name: "IX_watch_list_entry_HouseholdId_TitleKey_Kind_Year",
            schema: "core",
            table: "watch_list_entry",
            columns: new[] { "HouseholdId", "TitleKey", "Kind", "Year" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["watch_list_entry"] = HouseholdRowLevelSecurity.HouseholdPredicate("HouseholdId", "AddedByPersonId"),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "watch_list_entry",
            schema: "core");
    }
}
