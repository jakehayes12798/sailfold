using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Renames the <c>smarthome</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
public partial class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "Outcome",
            schema: "smarthome",
            table: "sync_run",
            newName: "outcome");

        migrationBuilder.RenameColumn(
            name: "Error",
            schema: "smarthome",
            table: "sync_run",
            newName: "error");

        migrationBuilder.RenameColumn(
            name: "Added",
            schema: "smarthome",
            table: "sync_run",
            newName: "added");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "smarthome",
            table: "sync_run",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "smarthome",
            table: "sync_run",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "StartedAt",
            schema: "smarthome",
            table: "sync_run",
            newName: "started_at");

        migrationBuilder.RenameColumn(
            name: "FinishedAt",
            schema: "smarthome",
            table: "sync_run",
            newName: "finished_at");

        migrationBuilder.RenameColumn(
            name: "ConnectionId",
            schema: "smarthome",
            table: "sync_run",
            newName: "connection_id");

        migrationBuilder.RenameIndex(
            name: "IX_sync_run_ConnectionId_StartedAt",
            schema: "smarthome",
            table: "sync_run",
            newName: "IX_sync_run_connection_id_started_at");

        migrationBuilder.RenameColumn(
            name: "State",
            schema: "smarthome",
            table: "state_change",
            newName: "state");

        migrationBuilder.RenameColumn(
            name: "Attributes",
            schema: "smarthome",
            table: "state_change",
            newName: "attributes");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "smarthome",
            table: "state_change",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SyncRunId",
            schema: "smarthome",
            table: "state_change",
            newName: "sync_run_id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "smarthome",
            table: "state_change",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SourceUpdatedAt",
            schema: "smarthome",
            table: "state_change",
            newName: "source_updated_at");

        migrationBuilder.RenameColumn(
            name: "SourceChangedAt",
            schema: "smarthome",
            table: "state_change",
            newName: "source_changed_at");

        migrationBuilder.RenameColumn(
            name: "RecordedAt",
            schema: "smarthome",
            table: "state_change",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "EntityId",
            schema: "smarthome",
            table: "state_change",
            newName: "entity_id");

        migrationBuilder.RenameIndex(
            name: "IX_state_change_SyncRunId",
            schema: "smarthome",
            table: "state_change",
            newName: "IX_state_change_sync_run_id");

        migrationBuilder.RenameIndex(
            name: "IX_state_change_SubjectId",
            schema: "smarthome",
            table: "state_change",
            newName: "IX_state_change_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_state_change_EntityId_SourceUpdatedAt",
            schema: "smarthome",
            table: "state_change",
            newName: "IX_state_change_entity_id_source_updated_at");

        migrationBuilder.RenameColumn(
            name: "State",
            schema: "smarthome",
            table: "entity",
            newName: "state");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "smarthome",
            table: "entity",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Missing",
            schema: "smarthome",
            table: "entity",
            newName: "missing");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "smarthome",
            table: "entity",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Attributes",
            schema: "smarthome",
            table: "entity",
            newName: "attributes");

        migrationBuilder.RenameColumn(
            name: "Active",
            schema: "smarthome",
            table: "entity",
            newName: "active");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "smarthome",
            table: "entity",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "smarthome",
            table: "entity",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SourceUpdatedAt",
            schema: "smarthome",
            table: "entity",
            newName: "source_updated_at");

        migrationBuilder.RenameColumn(
            name: "SourceReportedAt",
            schema: "smarthome",
            table: "entity",
            newName: "source_reported_at");

        migrationBuilder.RenameColumn(
            name: "SourceChangedAt",
            schema: "smarthome",
            table: "entity",
            newName: "source_changed_at");

        migrationBuilder.RenameColumn(
            name: "RefreshedAt",
            schema: "smarthome",
            table: "entity",
            newName: "refreshed_at");

        migrationBuilder.RenameColumn(
            name: "HistorySyncedThrough",
            schema: "smarthome",
            table: "entity",
            newName: "history_synced_through");

        migrationBuilder.RenameColumn(
            name: "ExternalId",
            schema: "smarthome",
            table: "entity",
            newName: "external_id");

        migrationBuilder.RenameColumn(
            name: "ControllerIds",
            schema: "smarthome",
            table: "entity",
            newName: "controller_ids");

        migrationBuilder.RenameColumn(
            name: "ControlEnabledAt",
            schema: "smarthome",
            table: "entity",
            newName: "control_enabled_at");

        migrationBuilder.RenameColumn(
            name: "ConnectionId",
            schema: "smarthome",
            table: "entity",
            newName: "connection_id");

        migrationBuilder.RenameColumn(
            name: "BaselineUpdatedAt",
            schema: "smarthome",
            table: "entity",
            newName: "baseline_updated_at");

        migrationBuilder.RenameColumn(
            name: "AllowedAt",
            schema: "smarthome",
            table: "entity",
            newName: "allowed_at");

        migrationBuilder.RenameIndex(
            name: "IX_entity_SubjectId",
            schema: "smarthome",
            table: "entity",
            newName: "IX_entity_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_entity_ConnectionId_ExternalId",
            schema: "smarthome",
            table: "entity",
            newName: "IX_entity_connection_id_external_id");

        migrationBuilder.RenameColumn(
            name: "Outcome",
            schema: "smarthome",
            table: "control_event",
            newName: "outcome");

        migrationBuilder.RenameColumn(
            name: "Detail",
            schema: "smarthome",
            table: "control_event",
            newName: "detail");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "smarthome",
            table: "control_event",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "smarthome",
            table: "control_event",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "smarthome",
            table: "control_event",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "PersonId",
            schema: "smarthome",
            table: "control_event",
            newName: "person_id");

        migrationBuilder.RenameColumn(
            name: "ExternalId",
            schema: "smarthome",
            table: "control_event",
            newName: "external_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "smarthome",
            table: "control_event",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_control_event_At",
            schema: "smarthome",
            table: "control_event",
            newName: "IX_control_event_created_at");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "smarthome",
            table: "connection",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "smarthome",
            table: "connection",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "smarthome",
            table: "connection",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TokenSecretId",
            schema: "smarthome",
            table: "connection",
            newName: "token_secret_id");

        migrationBuilder.RenameColumn(
            name: "LastSyncAt",
            schema: "smarthome",
            table: "connection",
            newName: "last_sync_at");

        migrationBuilder.RenameColumn(
            name: "LastSuccessAt",
            schema: "smarthome",
            table: "connection",
            newName: "last_success_at");

        migrationBuilder.RenameColumn(
            name: "LastError",
            schema: "smarthome",
            table: "connection",
            newName: "last_error");

        migrationBuilder.RenameColumn(
            name: "HubVersion",
            schema: "smarthome",
            table: "connection",
            newName: "hub_version");

        migrationBuilder.RenameColumn(
            name: "HubTimeZone",
            schema: "smarthome",
            table: "connection",
            newName: "hub_time_zone");

        migrationBuilder.RenameColumn(
            name: "DisconnectedAt",
            schema: "smarthome",
            table: "connection",
            newName: "disconnected_at");

        migrationBuilder.RenameColumn(
            name: "ConnectedBy",
            schema: "smarthome",
            table: "connection",
            newName: "connected_by");

        migrationBuilder.RenameColumn(
            name: "ConnectedAt",
            schema: "smarthome",
            table: "connection",
            newName: "connected_at");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "smarthome",
            table: "sync_run",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "smarthome",
            table: "sync_run",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "smarthome",
            table: "state_change",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "smarthome",
            table: "entity",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "smarthome",
            table: "entity",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "smarthome",
            table: "control_event",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "smarthome",
            table: "connection",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "smarthome",
            table: "connection",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        // Renaming keeps each constraint and index in place; PostgreSQL rewrites index predicates, checks and generated columns itself.
        NamingMigration.RenameConstraint(migrationBuilder, "smarthome.entity", "FK_entity_connection_ConnectionId", "FK_entity_connection_connection_id");
        NamingMigration.RenameConstraint(migrationBuilder, "smarthome.entity", "FK_entity_data_subject_SubjectId", "FK_entity_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "smarthome.state_change", "FK_state_change_data_subject_SubjectId", "FK_state_change_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "smarthome.state_change", "FK_state_change_entity_EntityId", "FK_state_change_entity_entity_id");
        NamingMigration.RenameConstraint(migrationBuilder, "smarthome.state_change", "FK_state_change_sync_run_SyncRunId", "FK_state_change_sync_run_sync_run_id");
        NamingMigration.RenameConstraint(migrationBuilder, "smarthome.sync_run", "FK_sync_run_connection_ConnectionId", "FK_sync_run_connection_connection_id");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "smarthome.connection", "connected_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "smarthome.sync_run", "started_at");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "smarthome.connection",
            "smarthome.control_event",
            "smarthome.entity",
            "smarthome.state_change",
            "smarthome.sync_run");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("SmartHomeDbContext");
}
