using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>The household's launcher entries, scoped to the household by row-level security.</summary>
public partial class AddConnectedServices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "connected_service",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                NameKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Subtitle = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                Url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IconKey = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_connected_service", x => x.Id);
                table.ForeignKey(
                    name: "FK_connected_service_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_connected_service_HouseholdId_NameKey",
            schema: "core",
            table: "connected_service",
            columns: new[] { "HouseholdId", "NameKey" },
            unique: true);

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["connected_service"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "connected_service",
            schema: "core");
    }
}
