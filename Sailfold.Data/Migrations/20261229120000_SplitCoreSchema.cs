using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>
/// Moves the tables only one area uses out of <c>core</c> into that area's schema, keeping their rows. The functions the
/// tables' triggers run stay in <c>core</c>.
/// </summary>
public partial class SplitCoreSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_call_recording_data_subject_subject_id",
            schema: "core",
            table: "call_recording");

        migrationBuilder.DropForeignKey(
            name: "FK_call_recording_transcript_call_recording_recording_id",
            schema: "core",
            table: "call_recording_transcript");

        migrationBuilder.DropForeignKey(
            name: "FK_commitment_event_commitment_commitment_id",
            schema: "core",
            table: "commitment_event");

        migrationBuilder.DropForeignKey(
            name: "FK_commitment_event_data_subject_actor_person_id",
            schema: "core",
            table: "commitment_event");

        migrationBuilder.DropForeignKey(
            name: "FK_connected_mailbox_data_subject_owner_person_id",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropForeignKey(
            name: "FK_goal_check_in_goal_check_in_supersedes_id",
            schema: "core",
            table: "goal_check_in");

        migrationBuilder.DropForeignKey(
            name: "FK_goal_check_in_goal_goal_id",
            schema: "core",
            table: "goal_check_in");

        migrationBuilder.DropForeignKey(
            name: "FK_goal_pause_goal_goal_id",
            schema: "core",
            table: "goal_pause");

        migrationBuilder.DropForeignKey(
            name: "FK_goal_share_data_subject_grantee_person_id",
            schema: "core",
            table: "goal_share");

        migrationBuilder.DropForeignKey(
            name: "FK_goal_share_goal_goal_id",
            schema: "core",
            table: "goal_share");

        migrationBuilder.DropForeignKey(
            name: "FK_named_location_data_subject_owner_person_id",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropPrimaryKey(
            name: "PK_named_location",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropPrimaryKey(
            name: "PK_goal_share",
            schema: "core",
            table: "goal_share");

        migrationBuilder.DropPrimaryKey(
            name: "PK_goal_pause",
            schema: "core",
            table: "goal_pause");

        migrationBuilder.DropPrimaryKey(
            name: "PK_goal_check_in",
            schema: "core",
            table: "goal_check_in");

        migrationBuilder.DropPrimaryKey(
            name: "PK_connected_mailbox",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropPrimaryKey(
            name: "PK_commitment_event",
            schema: "core",
            table: "commitment_event");

        migrationBuilder.DropPrimaryKey(
            name: "PK_call_recording_transcript",
            schema: "core",
            table: "call_recording_transcript");

        migrationBuilder.DropPrimaryKey(
            name: "PK_call_recording_audit",
            schema: "core",
            table: "call_recording_audit");

        migrationBuilder.DropPrimaryKey(
            name: "PK_call_recording",
            schema: "core",
            table: "call_recording");

        migrationBuilder.EnsureSchema(
            name: "calls");

        migrationBuilder.EnsureSchema(
            name: "goals");

        migrationBuilder.EnsureSchema(
            name: "commitments");

        migrationBuilder.EnsureSchema(
            name: "mobile");

        migrationBuilder.EnsureSchema(
            name: "integrations");

        migrationBuilder.EnsureSchema(
            name: "weather");

        migrationBuilder.EnsureSchema(
            name: "mail");

        migrationBuilder.EnsureSchema(
            name: "media");

        migrationBuilder.RenameTable(
            name: "watch_list_entry",
            schema: "core",
            newName: "watch_list_entry",
            newSchema: "media");

        migrationBuilder.RenameTable(
            name: "inbound_webhook",
            schema: "core",
            newName: "inbound_webhook",
            newSchema: "integrations");

        migrationBuilder.RenameTable(
            name: "inbound_event",
            schema: "core",
            newName: "inbound_event",
            newSchema: "integrations");

        migrationBuilder.RenameTable(
            name: "goal",
            schema: "core",
            newName: "goal",
            newSchema: "goals");

        migrationBuilder.RenameTable(
            name: "connected_service",
            schema: "core",
            newName: "connected_service",
            newSchema: "integrations");

        migrationBuilder.RenameTable(
            name: "confirmed_action_proposal",
            schema: "core",
            newName: "confirmed_action_proposal",
            newSchema: "mobile");

        migrationBuilder.RenameTable(
            name: "commitment",
            schema: "core",
            newName: "commitment",
            newSchema: "commitments");

        migrationBuilder.RenameTable(
            name: "named_location",
            schema: "core",
            newName: "location",
            newSchema: "weather");

        migrationBuilder.RenameTable(
            name: "goal_share",
            schema: "core",
            newName: "share",
            newSchema: "goals");

        migrationBuilder.RenameTable(
            name: "goal_pause",
            schema: "core",
            newName: "pause",
            newSchema: "goals");

        migrationBuilder.RenameTable(
            name: "goal_check_in",
            schema: "core",
            newName: "check_in",
            newSchema: "goals");

        migrationBuilder.RenameTable(
            name: "connected_mailbox",
            schema: "core",
            newName: "mailbox",
            newSchema: "mail");

        migrationBuilder.RenameTable(
            name: "commitment_event",
            schema: "core",
            newName: "event",
            newSchema: "commitments");

        migrationBuilder.RenameTable(
            name: "call_recording_transcript",
            schema: "core",
            newName: "transcript",
            newSchema: "calls");

        migrationBuilder.RenameTable(
            name: "call_recording_audit",
            schema: "core",
            newName: "audit",
            newSchema: "calls");

        migrationBuilder.RenameTable(
            name: "call_recording",
            schema: "core",
            newName: "recording",
            newSchema: "calls");

        migrationBuilder.RenameIndex(
            name: "IX_named_location_owner_person_id_name",
            schema: "weather",
            table: "location",
            newName: "IX_location_owner_person_id_name");

        migrationBuilder.RenameIndex(
            name: "IX_named_location_name",
            schema: "weather",
            table: "location",
            newName: "IX_location_name");

        migrationBuilder.RenameIndex(
            name: "IX_goal_share_grantee_person_id",
            schema: "goals",
            table: "share",
            newName: "IX_share_grantee_person_id");

        migrationBuilder.RenameIndex(
            name: "IX_goal_share_goal_id_grantee_person_id",
            schema: "goals",
            table: "share",
            newName: "IX_share_goal_id_grantee_person_id");

        migrationBuilder.RenameIndex(
            name: "IX_goal_pause_goal_id",
            schema: "goals",
            table: "pause",
            newName: "IX_pause_goal_id");

        migrationBuilder.RenameIndex(
            name: "IX_goal_check_in_supersedes_id",
            schema: "goals",
            table: "check_in",
            newName: "IX_check_in_supersedes_id");

        migrationBuilder.RenameIndex(
            name: "IX_goal_check_in_goal_id_date_evidence",
            schema: "goals",
            table: "check_in",
            newName: "IX_check_in_goal_id_date_evidence");

        migrationBuilder.RenameIndex(
            name: "IX_goal_check_in_goal_id_date",
            schema: "goals",
            table: "check_in",
            newName: "IX_check_in_goal_id_date");

        migrationBuilder.RenameIndex(
            name: "IX_connected_mailbox_owner_person_id_alias",
            schema: "mail",
            table: "mailbox",
            newName: "IX_mailbox_owner_person_id_alias");

        migrationBuilder.RenameIndex(
            name: "IX_connected_mailbox_alias",
            schema: "mail",
            table: "mailbox",
            newName: "IX_mailbox_alias");

        migrationBuilder.RenameIndex(
            name: "IX_commitment_event_commitment_id_created_at",
            schema: "commitments",
            table: "event",
            newName: "IX_event_commitment_id_created_at");

        migrationBuilder.RenameIndex(
            name: "IX_commitment_event_actor_person_id",
            schema: "commitments",
            table: "event",
            newName: "IX_event_actor_person_id");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_audit_subject_id",
            schema: "calls",
            table: "audit",
            newName: "IX_audit_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_audit_recording_id",
            schema: "calls",
            table: "audit",
            newName: "IX_audit_recording_id");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_subject_id_called_at",
            schema: "calls",
            table: "recording",
            newName: "IX_recording_subject_id_called_at");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_sha256",
            schema: "calls",
            table: "recording",
            newName: "IX_recording_sha256");

        migrationBuilder.AddPrimaryKey(
            name: "PK_location",
            schema: "weather",
            table: "location",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_share",
            schema: "goals",
            table: "share",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_pause",
            schema: "goals",
            table: "pause",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_check_in",
            schema: "goals",
            table: "check_in",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_mailbox",
            schema: "mail",
            table: "mailbox",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_event",
            schema: "commitments",
            table: "event",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_transcript",
            schema: "calls",
            table: "transcript",
            column: "recording_id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_audit",
            schema: "calls",
            table: "audit",
            column: "id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_recording",
            schema: "calls",
            table: "recording",
            column: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_check_in_check_in_supersedes_id",
            schema: "goals",
            table: "check_in",
            column: "supersedes_id",
            principalSchema: "goals",
            principalTable: "check_in",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_check_in_goal_goal_id",
            schema: "goals",
            table: "check_in",
            column: "goal_id",
            principalSchema: "goals",
            principalTable: "goal",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_event_commitment_commitment_id",
            schema: "commitments",
            table: "event",
            column: "commitment_id",
            principalSchema: "commitments",
            principalTable: "commitment",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_event_data_subject_actor_person_id",
            schema: "commitments",
            table: "event",
            column: "actor_person_id",
            principalSchema: "core",
            principalTable: "data_subject",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_location_data_subject_owner_person_id",
            schema: "weather",
            table: "location",
            column: "owner_person_id",
            principalSchema: "core",
            principalTable: "data_subject",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_mailbox_data_subject_owner_person_id",
            schema: "mail",
            table: "mailbox",
            column: "owner_person_id",
            principalSchema: "core",
            principalTable: "data_subject",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_pause_goal_goal_id",
            schema: "goals",
            table: "pause",
            column: "goal_id",
            principalSchema: "goals",
            principalTable: "goal",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_recording_data_subject_subject_id",
            schema: "calls",
            table: "recording",
            column: "subject_id",
            principalSchema: "core",
            principalTable: "data_subject",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_share_data_subject_grantee_person_id",
            schema: "goals",
            table: "share",
            column: "grantee_person_id",
            principalSchema: "core",
            principalTable: "data_subject",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_share_goal_goal_id",
            schema: "goals",
            table: "share",
            column: "goal_id",
            principalSchema: "goals",
            principalTable: "goal",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_transcript_recording_recording_id",
            schema: "calls",
            table: "transcript",
            column: "recording_id",
            principalSchema: "calls",
            principalTable: "recording",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        MoveHandWrittenTables(migrationBuilder);
        ReplaceFunctions(migrationBuilder);
    }

    // These tables are created by hand-written SQL, so the model does not move them. Their constraints keep their names.
    private static void MoveHandWrittenTables(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "notifications");
        migrationBuilder.Sql(
            """
            ALTER TABLE core.mobile_session SET SCHEMA mobile;
            ALTER TABLE mobile.mobile_session RENAME TO session;
            ALTER TABLE core.monitor_event SET SCHEMA mobile;
            ALTER TABLE core.push_registration SET SCHEMA notifications;
            ALTER TABLE core.push_delivery SET SCHEMA notifications;
            ALTER TABLE core.activity_read_receipt SET SCHEMA notifications;
            ALTER TABLE core.activity_snooze SET SCHEMA notifications;
            ALTER TABLE core.activity_notification_preference SET SCHEMA notifications;
            ALTER TABLE notifications.activity_notification_preference RENAME TO activity_preference;
            ALTER TABLE core.host_alert SET SCHEMA notifications;
            ALTER TABLE core.host_alert_delivery SET SCHEMA notifications;
            """
        );
    }

    // A move does not rewrite the body of a function, so the ones that name a moved table are replaced. The trigger
    // functions also serve tables outside core, so their message names the table's own schema.
    private static void ReplaceFunctions(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION core.reject_audit_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION '%.% is append-only; % is not permitted', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP;
                RETURN NULL;
            END;
            $$;

            CREATE OR REPLACE FUNCTION core.guard_prunable_log_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'DELETE' AND current_setting('sailfold.log_pruning', true) = 'on' THEN
                    IF OLD.created_at < core.log_retention_cutoff() THEN
                        RETURN OLD;
                    END IF;
                END IF;
                RAISE EXCEPTION '%.% is append-only; % is not permitted', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP;
            END;
            $$;

            CREATE OR REPLACE FUNCTION core.prune_old_records(target text)
            RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp SET timezone = 'UTC' AS $$
            DECLARE
                removed bigint;
                run_cutoff timestamptz := now() - interval '90 days';
            BEGIN
                IF target = 'finance.ingest_run' THEN
                    DELETE FROM finance.ingest_run r WHERE r.started_at < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM finance.transaction t WHERE t.ingest_run_id = r.id);
                ELSIF target = 'health.ingest_run' THEN
                    -- The newest run of a stored document names its provider, which re-importing the document needs.
                    DELETE FROM health.ingest_run r WHERE r.started_at < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM health.resource x WHERE x.ingest_run_id = r.id)
                        AND r.id NOT IN (
                            SELECT DISTINCT ON (k.source_document_id) k.id FROM health.ingest_run k
                            WHERE k.source_document_id IS NOT NULL AND k.provider_id IS NOT NULL
                            ORDER BY k.source_document_id, k.started_at DESC, k.id);
                ELSIF target = 'smarthome.sync_run' THEN
                    DELETE FROM smarthome.sync_run r WHERE r.started_at < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM smarthome.state_change s WHERE s.sync_run_id = r.id);
                ELSIF target = 'integrations.inbound_event' THEN
                    DELETE FROM integrations.inbound_event WHERE created_at < run_cutoff;
                ELSIF target = 'core.access_log' THEN
                    PERFORM set_config('sailfold.log_pruning', 'on', true);
                    DELETE FROM core.access_log WHERE created_at < core.log_retention_cutoff();
                ELSIF target = 'mobile.monitor_event' THEN
                    PERFORM set_config('sailfold.log_pruning', 'on', true);
                    -- The newest event of each account and person is their current consent, so it stays at any age.
                    DELETE FROM mobile.monitor_event e WHERE e.created_at < core.log_retention_cutoff()
                        AND EXISTS (SELECT 1 FROM mobile.monitor_event newer WHERE newer.account_id = e.account_id
                            AND newer.person_id = e.person_id AND newer.sequence > e.sequence);
                ELSE
                    RAISE EXCEPTION 'prune_old_records has no retention period for %', coalesce(target, '(null)');
                END IF;
                GET DIAGNOSTICS removed = ROW_COUNT;
                PERFORM set_config('sailfold.log_pruning', '', true);
                RETURN removed;
            END;
            $$;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "The SplitCoreSchema migration of CoreDbContext cannot be reverted: the earlier release's functions and hand-written SQL expect every table in core. "
                + "Next step: restore the backup taken before the upgrade, then run the earlier release."
        );
}
