using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>The household's inbound webhook and the events other apps push to it, scoped by row-level security.</summary>
public partial class AddInboundWebhooks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "inbound_event",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                DeliveryId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbound_event", x => x.Id);
                table.ForeignKey(
                    name: "FK_inbound_event_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "inbound_webhook",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                TokenHash = table.Column<byte[]>(type: "bytea", nullable: false),
                SecretHash = table.Column<byte[]>(type: "bytea", nullable: false),
                SealedSigningKey = table.Column<byte[]>(type: "bytea", nullable: true),
                IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbound_webhook", x => x.Id);
                table.ForeignKey(
                    name: "FK_inbound_webhook_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_inbound_event_HouseholdId_DeliveryId",
            schema: "core",
            table: "inbound_event",
            columns: new[] { "HouseholdId", "DeliveryId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_inbound_event_HouseholdId_ReceivedAt",
            schema: "core",
            table: "inbound_event",
            columns: new[] { "HouseholdId", "ReceivedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_inbound_webhook_HouseholdId",
            schema: "core",
            table: "inbound_webhook",
            column: "HouseholdId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_inbound_webhook_TokenHash",
            schema: "core",
            table: "inbound_webhook",
            column: "TokenHash",
            unique: true);

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["inbound_webhook"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
                ["inbound_event"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "inbound_event",
            schema: "core");

        migrationBuilder.DropTable(
            name: "inbound_webhook",
            schema: "core");
    }
}
