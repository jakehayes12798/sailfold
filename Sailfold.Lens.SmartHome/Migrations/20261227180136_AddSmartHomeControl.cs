using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Adds who may switch a device, and the control log (ADR-0023). Existing entities start with control off.</summary>
public partial class AddSmartHomeControl : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ControlEnabledAt",
            schema: "smarthome",
            table: "entity",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<List<Guid>>(
            name: "ControllerIds",
            schema: "smarthome",
            table: "entity",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'");

        migrationBuilder.CreateTable(
            name: "control_event",
            schema: "smarthome",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                ExternalId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_control_event", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_control_event_HouseholdId_At",
            schema: "smarthome",
            table: "control_event",
            columns: new[] { "HouseholdId", "At" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "control_event",
            schema: "smarthome");

        migrationBuilder.DropColumn(
            name: "ControlEnabledAt",
            schema: "smarthome",
            table: "entity");

        migrationBuilder.DropColumn(
            name: "ControllerIds",
            schema: "smarthome",
            table: "entity");
    }
}
