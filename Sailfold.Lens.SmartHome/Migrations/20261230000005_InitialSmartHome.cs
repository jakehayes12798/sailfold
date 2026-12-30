using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Creates the smart home schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialSmartHome : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS smarthome;

            CREATE TABLE smarthome.connection (
                id uuid CONSTRAINT "connection_Id_not_null" NOT NULL,
                origin character varying(300) CONSTRAINT "connection_Origin_not_null" NOT NULL,
                token_secret_id character varying(100),
                status character varying(20) CONSTRAINT "connection_Status_not_null" NOT NULL,
                hub_time_zone character varying(100),
                hub_version character varying(50),
                connected_by character varying(400) CONSTRAINT "connection_ConnectedBy_not_null" NOT NULL,
                connected_at timestamp with time zone CONSTRAINT "connection_ConnectedAt_not_null" NOT NULL,
                disconnected_at timestamp with time zone,
                last_sync_at timestamp with time zone,
                last_success_at timestamp with time zone,
                last_error character varying(1000),
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_connection_status CHECK ((status IN ('connected', 'needs_reconnect', 'disconnected')))
            );

            CREATE TABLE smarthome.control_event (
                id uuid CONSTRAINT "control_event_Id_not_null" NOT NULL,
                request_id uuid CONSTRAINT "control_event_RequestId_not_null" NOT NULL,
                person_id uuid CONSTRAINT "control_event_PersonId_not_null" NOT NULL,
                external_id character varying(255) CONSTRAINT "control_event_ExternalId_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "control_event_Action_not_null" NOT NULL,
                outcome character varying(20) CONSTRAINT "control_event_Outcome_not_null" NOT NULL,
                detail character varying(1000),
                created_at timestamp with time zone CONSTRAINT "control_event_At_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_control_event_outcome CHECK ((outcome IN ('requested', 'refused', 'cancelled', 'sending', 'done', 'failed', 'unknown')))
            );

            CREATE TABLE smarthome.entity (
                id uuid CONSTRAINT "entity_Id_not_null" NOT NULL,
                connection_id uuid CONSTRAINT "entity_ConnectionId_not_null" NOT NULL,
                external_id character varying(255) CONSTRAINT "entity_ExternalId_not_null" NOT NULL,
                subject_id uuid,
                active boolean CONSTRAINT "entity_Active_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "entity_Name_not_null" NOT NULL,
                domain character varying(50) CONSTRAINT "entity_Domain_not_null" NOT NULL,
                state character varying(255),
                attributes jsonb,
                source_changed_at timestamp with time zone,
                source_updated_at timestamp with time zone,
                source_reported_at timestamp with time zone,
                refreshed_at timestamp with time zone,
                missing boolean CONSTRAINT "entity_Missing_not_null" NOT NULL,
                baseline_updated_at timestamp with time zone CONSTRAINT "entity_BaselineUpdatedAt_not_null" NOT NULL,
                history_synced_through timestamp with time zone,
                allowed_at timestamp with time zone CONSTRAINT "entity_AllowedAt_not_null" NOT NULL,
                control_enabled_at timestamp with time zone,
                controller_ids uuid[] DEFAULT '{}'::uuid[] CONSTRAINT "entity_ControllerIds_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE smarthome.state_change (
                id uuid CONSTRAINT "state_change_Id_not_null" NOT NULL,
                entity_id uuid CONSTRAINT "state_change_EntityId_not_null" NOT NULL,
                subject_id uuid,
                state character varying(255) CONSTRAINT "state_change_State_not_null" NOT NULL,
                attributes jsonb CONSTRAINT "state_change_Attributes_not_null" NOT NULL,
                source_changed_at timestamp with time zone CONSTRAINT "state_change_SourceChangedAt_not_null" NOT NULL,
                source_updated_at timestamp with time zone CONSTRAINT "state_change_SourceUpdatedAt_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "state_change_RecordedAt_not_null" NOT NULL,
                sync_run_id uuid CONSTRAINT "state_change_SyncRunId_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE smarthome.sync_run (
                id uuid CONSTRAINT "sync_run_Id_not_null" NOT NULL,
                connection_id uuid CONSTRAINT "sync_run_ConnectionId_not_null" NOT NULL,
                actor character varying(400) CONSTRAINT "sync_run_Actor_not_null" NOT NULL,
                started_at timestamp with time zone CONSTRAINT "sync_run_StartedAt_not_null" NOT NULL,
                finished_at timestamp with time zone CONSTRAINT "sync_run_FinishedAt_not_null" NOT NULL,
                outcome character varying(20) CONSTRAINT "sync_run_Outcome_not_null" NOT NULL,
                added integer CONSTRAINT "sync_run_Added_not_null" NOT NULL,
                error character varying(1000),
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_sync_run_outcome CHECK ((outcome IN ('ok', 'partial', 'failed')))
            );

            ALTER TABLE ONLY smarthome.connection
                ADD CONSTRAINT "PK_connection" PRIMARY KEY (id);

            ALTER TABLE ONLY smarthome.entity
                ADD CONSTRAINT "PK_entity" PRIMARY KEY (id);

            ALTER TABLE ONLY smarthome.sync_run
                ADD CONSTRAINT "PK_sync_run" PRIMARY KEY (id);

            ALTER TABLE ONLY smarthome.state_change
                ADD CONSTRAINT "PK_state_change" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_entity_connection_id_external_id" ON smarthome.entity USING btree (connection_id, external_id);

            CREATE INDEX "IX_entity_subject_id" ON smarthome.entity USING btree (subject_id);

            CREATE UNIQUE INDEX "IX_state_change_entity_id_source_updated_at" ON smarthome.state_change USING btree (entity_id, source_updated_at);

            CREATE INDEX "IX_state_change_subject_id" ON smarthome.state_change USING btree (subject_id);

            CREATE INDEX "IX_state_change_sync_run_id" ON smarthome.state_change USING btree (sync_run_id);

            CREATE INDEX "IX_sync_run_connection_id_started_at" ON smarthome.sync_run USING btree (connection_id, started_at);

            ALTER TABLE ONLY smarthome.control_event
                ADD CONSTRAINT "PK_control_event" PRIMARY KEY (id);

            CREATE INDEX "IX_control_event_created_at" ON smarthome.control_event USING btree (created_at);

            CREATE UNIQUE INDEX ux_connection_one_live_hub ON smarthome.connection USING btree ((true)) WHERE ((status)::text <> 'disconnected'::text);

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON smarthome.connection FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON smarthome.control_event FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON smarthome.entity FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON smarthome.state_change FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON smarthome.sync_run FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            ALTER TABLE ONLY smarthome.entity
                ADD CONSTRAINT "FK_entity_connection_connection_id" FOREIGN KEY (connection_id) REFERENCES smarthome.connection(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY smarthome.entity
                ADD CONSTRAINT "FK_entity_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY smarthome.sync_run
                ADD CONSTRAINT "FK_sync_run_connection_connection_id" FOREIGN KEY (connection_id) REFERENCES smarthome.connection(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY smarthome.state_change
                ADD CONSTRAINT "FK_state_change_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY smarthome.state_change
                ADD CONSTRAINT "FK_state_change_entity_entity_id" FOREIGN KEY (entity_id) REFERENCES smarthome.entity(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY smarthome.state_change
                ADD CONSTRAINT "FK_state_change_sync_run_sync_run_id" FOREIGN KEY (sync_run_id) REFERENCES smarthome.sync_run(id) ON DELETE RESTRICT;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialSmartHome cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
