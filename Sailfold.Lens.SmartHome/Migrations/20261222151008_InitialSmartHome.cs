using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.SmartHome.Migrations;

/// <inheritdoc />
public partial class InitialSmartHome : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "smarthome");

        migrationBuilder.CreateTable(
            name: "connection",
            schema: "smarthome",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                Origin = table.Column<string>(
                    type: "character varying(300)",
                    maxLength: 300,
                    nullable: false
                ),
                TokenSecretId = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: true
                ),
                Status = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: false
                ),
                HubTimeZone = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: true
                ),
                HubVersion = table.Column<string>(
                    type: "character varying(50)",
                    maxLength: 50,
                    nullable: true
                ),
                ConnectedBy = table.Column<string>(
                    type: "character varying(400)",
                    maxLength: 400,
                    nullable: false
                ),
                ConnectedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                DisconnectedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                LastSyncAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                LastSuccessAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                LastError = table.Column<string>(
                    type: "character varying(1000)",
                    maxLength: 1000,
                    nullable: true
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_connection", x => x.Id);
                table.ForeignKey(
                    name: "FK_connection_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "entity",
            schema: "smarthome",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                ExternalId = table.Column<string>(
                    type: "character varying(255)",
                    maxLength: 255,
                    nullable: false
                ),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                Active = table.Column<bool>(type: "boolean", nullable: false),
                Name = table.Column<string>(
                    type: "character varying(200)",
                    maxLength: 200,
                    nullable: false
                ),
                Domain = table.Column<string>(
                    type: "character varying(50)",
                    maxLength: 50,
                    nullable: false
                ),
                State = table.Column<string>(
                    type: "character varying(255)",
                    maxLength: 255,
                    nullable: true
                ),
                Attributes = table.Column<string>(type: "jsonb", nullable: true),
                SourceChangedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                SourceUpdatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                SourceReportedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                RefreshedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                Missing = table.Column<bool>(type: "boolean", nullable: false),
                BaselineUpdatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                HistorySyncedThrough = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                AllowedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_entity", x => x.Id);
                table.ForeignKey(
                    name: "FK_entity_connection_ConnectionId",
                    column: x => x.ConnectionId,
                    principalSchema: "smarthome",
                    principalTable: "connection",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_entity_data_subject_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "sync_run",
            schema: "smarthome",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                Actor = table.Column<string>(
                    type: "character varying(400)",
                    maxLength: 400,
                    nullable: false
                ),
                StartedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                FinishedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                Outcome = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: false
                ),
                Added = table.Column<int>(type: "integer", nullable: false),
                Error = table.Column<string>(
                    type: "character varying(1000)",
                    maxLength: 1000,
                    nullable: true
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sync_run", x => x.Id);
                table.ForeignKey(
                    name: "FK_sync_run_connection_ConnectionId",
                    column: x => x.ConnectionId,
                    principalSchema: "smarthome",
                    principalTable: "connection",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "state_change",
            schema: "smarthome",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                State = table.Column<string>(
                    type: "character varying(255)",
                    maxLength: 255,
                    nullable: false
                ),
                Attributes = table.Column<string>(type: "jsonb", nullable: false),
                SourceChangedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                SourceUpdatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                RecordedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                SyncRunId = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_state_change", x => x.Id);
                table.ForeignKey(
                    name: "FK_state_change_data_subject_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_state_change_entity_EntityId",
                    column: x => x.EntityId,
                    principalSchema: "smarthome",
                    principalTable: "entity",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_state_change_sync_run_SyncRunId",
                    column: x => x.SyncRunId,
                    principalSchema: "smarthome",
                    principalTable: "sync_run",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_connection_HouseholdId",
            schema: "smarthome",
            table: "connection",
            column: "HouseholdId",
            unique: true,
            filter: "\"Status\" <> 'disconnected'"
        );

        migrationBuilder.CreateIndex(
            name: "IX_entity_ConnectionId_ExternalId",
            schema: "smarthome",
            table: "entity",
            columns: new[] { "ConnectionId", "ExternalId" },
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_entity_SubjectId",
            schema: "smarthome",
            table: "entity",
            column: "SubjectId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_state_change_EntityId_SourceUpdatedAt",
            schema: "smarthome",
            table: "state_change",
            columns: new[] { "EntityId", "SourceUpdatedAt" },
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_state_change_SubjectId",
            schema: "smarthome",
            table: "state_change",
            column: "SubjectId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_state_change_SyncRunId",
            schema: "smarthome",
            table: "state_change",
            column: "SyncRunId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_sync_run_ConnectionId_StartedAt",
            schema: "smarthome",
            table: "sync_run",
            columns: new[] { "ConnectionId", "StartedAt" }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "state_change", schema: "smarthome");

        migrationBuilder.DropTable(name: "entity", schema: "smarthome");

        migrationBuilder.DropTable(name: "sync_run", schema: "smarthome");

        migrationBuilder.DropTable(name: "connection", schema: "smarthome");
    }
}
