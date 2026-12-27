using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Named weather locations, scoped to the household by row-level security.</summary>
public partial class AddNamedLocations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "named_location",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(
                    type: "character varying(40)",
                    maxLength: 40,
                    nullable: false
                ),
                Latitude = table.Column<double>(type: "double precision", nullable: false),
                Longitude = table.Column<double>(type: "double precision", nullable: false),
                IsShared = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_named_location", x => x.Id);
                table.ForeignKey(
                    name: "FK_named_location_data_subject_OwnerPersonId",
                    column: x => x.OwnerPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_named_location_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_named_location_HouseholdId_Name",
            schema: "core",
            table: "named_location",
            columns: new[] { "HouseholdId", "Name" },
            unique: true,
            filter: "\"IsShared\""
        );

        migrationBuilder.CreateIndex(
            name: "IX_named_location_HouseholdId_OwnerPersonId_Name",
            schema: "core",
            table: "named_location",
            columns: new[] { "HouseholdId", "OwnerPersonId", "Name" },
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_named_location_OwnerPersonId",
            schema: "core",
            table: "named_location",
            column: "OwnerPersonId"
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["named_location"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "OwnerPersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "named_location", schema: "core");
    }
}
