using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Creates the shared and platform schemas in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialCore : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS calls;

            CREATE SCHEMA IF NOT EXISTS commitments;

            CREATE SCHEMA IF NOT EXISTS core;

            CREATE SCHEMA IF NOT EXISTS goals;

            CREATE SCHEMA IF NOT EXISTS integrations;

            CREATE SCHEMA IF NOT EXISTS mail;

            CREATE SCHEMA IF NOT EXISTS media;

            CREATE SCHEMA IF NOT EXISTS mobile;

            CREATE SCHEMA IF NOT EXISTS notifications;

            CREATE SCHEMA IF NOT EXISTS weather;

            CREATE EXTENSION IF NOT EXISTS btree_gist WITH SCHEMA public;

            COMMENT ON EXTENSION btree_gist IS 'support for indexing common datatypes in GiST';

            CREATE FUNCTION core.guard_prunable_log_mutation() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                IF TG_OP = 'DELETE' AND current_setting('sailfold.log_pruning', true) = 'on' THEN
                    IF OLD.created_at < core.log_retention_cutoff() THEN
                        RETURN OLD;
                    END IF;
                END IF;
                RAISE EXCEPTION '%.% is append-only; % is not permitted', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP;
            END;
            $$;

            CREATE FUNCTION core.keep_subject_kind() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                IF NEW.kind IS DISTINCT FROM OLD.kind THEN
                    RAISE EXCEPTION 'The kind of a data subject cannot change'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'data_subject_kind_is_fixed';
                END IF;
                RETURN NEW;
            END;
            $$;

            CREATE FUNCTION core.log_retention_cutoff() RETURNS timestamp with time zone
                LANGUAGE sql STABLE
                SET "TimeZone" TO 'UTC'
                AS $$ SELECT pg_catalog.now() - interval '1 year' $$;

            CREATE FUNCTION core.prune_old_records(target text) RETURNS bigint
                LANGUAGE plpgsql SECURITY DEFINER
                SET search_path TO 'pg_catalog', 'pg_temp'
                SET "TimeZone" TO 'UTC'
                AS $$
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

            CREATE FUNCTION core.reject_audit_mutation() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                RAISE EXCEPTION '%.% is append-only; % is not permitted', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP;
                RETURN NULL;
            END;
            $$;

            CREATE FUNCTION core.require_person_owner() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                IF EXISTS (SELECT 1 FROM core.data_subject s WHERE s.id = NEW.owner_person_id AND s.kind <> 'Person') THEN
                    RAISE EXCEPTION '%.% needs a person as its owner', TG_TABLE_SCHEMA, TG_TABLE_NAME
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'owner_is_person';
                END IF;
                RETURN NEW;
            END;
            $$;

            CREATE FUNCTION core.touch_updated_at() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                NEW.updated_at := now();
                RETURN NEW;
            END;
            $$;

            CREATE TABLE calls.audit (
                id uuid CONSTRAINT "call_recording_audit_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "call_recording_audit_At_not_null" NOT NULL,
                recording_id uuid CONSTRAINT "call_recording_audit_RecordingId_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "call_recording_audit_SubjectId_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "call_recording_audit_Action_not_null" NOT NULL,
                sha256 character varying(64) CONSTRAINT "call_recording_audit_Sha256_not_null" NOT NULL,
                size_bytes bigint CONSTRAINT "call_recording_audit_SizeBytes_not_null" NOT NULL,
                caller_person_id uuid,
                actor character varying(400) CONSTRAINT "call_recording_audit_Actor_not_null" NOT NULL,
                origin character varying(20) CONSTRAINT "call_recording_audit_Origin_not_null" NOT NULL,
                request_id character varying(100) CONSTRAINT "call_recording_audit_RequestId_not_null" NOT NULL
            );

            CREATE TABLE calls.recording (
                id uuid CONSTRAINT "call_recording_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "call_recording_SubjectId_not_null" NOT NULL,
                file_name character varying(255) CONSTRAINT "call_recording_FileName_not_null" NOT NULL,
                content_type character varying(100) CONSTRAINT "call_recording_ContentType_not_null" NOT NULL,
                sha256 character varying(64) CONSTRAINT "call_recording_Sha256_not_null" NOT NULL,
                size_bytes bigint CONSTRAINT "call_recording_SizeBytes_not_null" NOT NULL,
                duration_seconds integer,
                storage_path character varying(1000) CONSTRAINT "call_recording_StoragePath_not_null" NOT NULL,
                counterparty character varying(200),
                called_at timestamp with time zone,
                direction character varying(20) CONSTRAINT "call_recording_Direction_not_null" NOT NULL,
                captured_how character varying(30) CONSTRAINT "call_recording_CapturedHow_not_null" NOT NULL,
                source character varying(200),
                consent_note character varying(500) CONSTRAINT "call_recording_ConsentNote_not_null" NOT NULL,
                notes character varying(2000),
                expires_on date,
                created_at timestamp with time zone CONSTRAINT "call_recording_ImportedAt_not_null" NOT NULL,
                imported_by character varying(400) CONSTRAINT "call_recording_ImportedBy_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT call_recording_updated_at_not_null NOT NULL
            );

            CREATE TABLE calls.transcript (
                recording_id uuid CONSTRAINT "call_recording_transcript_RecordingId_not_null" NOT NULL,
                text character varying(24000) CONSTRAINT "call_recording_transcript_Text_not_null" NOT NULL,
                engine_version character varying(80) CONSTRAINT "call_recording_transcript_EngineVersion_not_null" NOT NULL,
                model character varying(120) CONSTRAINT "call_recording_transcript_Model_not_null" NOT NULL,
                language character varying(16),
                generated_at timestamp with time zone CONSTRAINT "call_recording_transcript_GeneratedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() CONSTRAINT call_recording_transcript_created_at_not_null NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT call_recording_transcript_updated_at_not_null NOT NULL
            );

            CREATE TABLE commitments.commitment (
                id uuid CONSTRAINT "commitment_Id_not_null" NOT NULL,
                owner_person_id uuid CONSTRAINT "commitment_OwnerPersonId_not_null" NOT NULL,
                title character varying(200) CONSTRAINT "commitment_Title_not_null" NOT NULL,
                title_key character varying(200) CONSTRAINT "commitment_TitleKey_not_null" NOT NULL,
                due_on date,
                status character varying(20) CONSTRAINT "commitment_Status_not_null" NOT NULL,
                visibility character varying(20) CONSTRAINT "commitment_Visibility_not_null" NOT NULL,
                shared_with uuid[] CONSTRAINT "commitment_SharedWith_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "commitment_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_commitment_status CHECK ((status IN ('open', 'done', 'cancelled')))
            );

            CREATE TABLE commitments.event (
                id uuid CONSTRAINT "commitment_event_Id_not_null" NOT NULL,
                commitment_id uuid CONSTRAINT "commitment_event_CommitmentId_not_null" NOT NULL,
                actor_person_id uuid CONSTRAINT "commitment_event_ActorPersonId_not_null" NOT NULL,
                action character varying(30) CONSTRAINT "commitment_event_Action_not_null" NOT NULL,
                due_on date,
                visibility character varying(20) CONSTRAINT "commitment_event_Visibility_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "commitment_event_At_not_null" NOT NULL
            );

            CREATE TABLE core.access_grant (
                id uuid CONSTRAINT "access_grant_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "access_grant_SubjectId_not_null" NOT NULL,
                grantee_id uuid CONSTRAINT "access_grant_GranteeId_not_null" NOT NULL,
                domain character varying(50) CONSTRAINT "access_grant_Domain_not_null" NOT NULL,
                includes_sensitive boolean CONSTRAINT "access_grant_IncludesSensitive_not_null" NOT NULL,
                level character varying(20) CONSTRAINT "access_grant_Level_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "access_grant_CreatedAt_not_null" NOT NULL,
                created_by uuid,
                expires_at timestamp with time zone,
                revoked_at timestamp with time zone,
                revoked_by uuid,
                note character varying(1000),
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE core.access_log (
                id uuid CONSTRAINT "access_log_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "access_log_At_not_null" NOT NULL,
                caller_person_id uuid,
                actor character varying(400) CONSTRAINT "access_log_Actor_not_null" NOT NULL,
                subject_id uuid,
                domain character varying(50) CONSTRAINT "access_log_Domain_not_null" NOT NULL,
                tool character varying(100) CONSTRAINT "access_log_Tool_not_null" NOT NULL,
                outcome character varying(20) CONSTRAINT "access_log_Outcome_not_null" NOT NULL,
                count integer CONSTRAINT "access_log_Count_not_null" NOT NULL,
                origin character varying(20) CONSTRAINT "access_log_Origin_not_null" NOT NULL,
                request_id character varying(100) CONSTRAINT "access_log_RequestId_not_null" NOT NULL
            );

            CREATE TABLE core.attachment (
                id uuid CONSTRAINT "attachment_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "attachment_SubjectId_not_null" NOT NULL,
                domain character varying(50) CONSTRAINT "attachment_Domain_not_null" NOT NULL,
                record_kind character varying(30) CONSTRAINT "attachment_RecordKind_not_null" NOT NULL,
                record_id uuid CONSTRAINT "attachment_RecordId_not_null" NOT NULL,
                file_name character varying(255) CONSTRAINT "attachment_FileName_not_null" NOT NULL,
                content_type character varying(100) CONSTRAINT "attachment_ContentType_not_null" NOT NULL,
                sha256 character varying(64) CONSTRAINT "attachment_Sha256_not_null" NOT NULL,
                size_bytes bigint CONSTRAINT "attachment_SizeBytes_not_null" NOT NULL,
                storage_path character varying(200) CONSTRAINT "attachment_StoragePath_not_null" NOT NULL,
                caption character varying(500),
                created_at timestamp with time zone CONSTRAINT "attachment_AddedAt_not_null" NOT NULL,
                added_by character varying(400) CONSTRAINT "attachment_AddedBy_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_attachment_record_kind CHECK ((record_kind IN ('call_recording', 'profile', 'health_record', 'pet', 'visit', 'vaccination', 'medication', 'condition', 'measurement')))
            );

            CREATE TABLE core.attachment_audit (
                id uuid CONSTRAINT "attachment_audit_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "attachment_audit_At_not_null" NOT NULL,
                attachment_id uuid CONSTRAINT "attachment_audit_AttachmentId_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "attachment_audit_SubjectId_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "attachment_audit_Action_not_null" NOT NULL,
                sha256 character varying(64) CONSTRAINT "attachment_audit_Sha256_not_null" NOT NULL,
                caller_person_id uuid,
                actor character varying(400) CONSTRAINT "attachment_audit_Actor_not_null" NOT NULL,
                origin character varying(20) CONSTRAINT "attachment_audit_Origin_not_null" NOT NULL,
                request_id character varying(100) CONSTRAINT "attachment_audit_RequestId_not_null" NOT NULL
            );

            CREATE TABLE core.care_reminder (
                id uuid CONSTRAINT "care_reminder_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "care_reminder_SubjectId_not_null" NOT NULL,
                domain character varying(30) CONSTRAINT "care_reminder_Domain_not_null" NOT NULL,
                event_key character varying(500) CONSTRAINT "care_reminder_EventKey_not_null" NOT NULL,
                item_kind character varying(40) CONSTRAINT "care_reminder_ItemKind_not_null" NOT NULL,
                item_display character varying(500) CONSTRAINT "care_reminder_ItemDisplay_not_null" NOT NULL,
                due_on date,
                due_date_is_manual boolean DEFAULT false CONSTRAINT "care_reminder_DueDateIsManual_not_null" NOT NULL,
                opted_in boolean CONSTRAINT "care_reminder_OptedIn_not_null" NOT NULL,
                status character varying(20) DEFAULT 'active'::character varying CONSTRAINT "care_reminder_Status_not_null" NOT NULL,
                updated_at timestamp with time zone CONSTRAINT "care_reminder_UpdatedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_care_reminder_item_kind CHECK ((item_kind IN ('vaccination', 'medication', 'lab-order', 'stale-sync', 'share-expiring'))),
                CONSTRAINT ck_care_reminder_status CHECK ((status IN ('active', 'completed', 'dismissed')))
            );

            CREATE TABLE core.data_subject (
                id uuid CONSTRAINT "data_subject_Id_not_null" NOT NULL,
                kind character varying(20) CONSTRAINT "data_subject_Kind_not_null" NOT NULL,
                display_name character varying(200) CONSTRAINT "data_subject_DisplayName_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "data_subject_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_data_subject_kind CHECK ((kind IN ('Person', 'Pet', 'Household')))
            );

            CREATE TABLE core.fact_claim (
                id uuid CONSTRAINT "fact_claim_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "fact_claim_SubjectId_not_null" NOT NULL,
                lens character varying(50) CONSTRAINT "fact_claim_Lens_not_null" NOT NULL,
                fact_key character varying(500) CONSTRAINT "fact_claim_FactKey_not_null" NOT NULL,
                value jsonb CONSTRAINT "fact_claim_Value_not_null" NOT NULL,
                source_kind character varying(30) CONSTRAINT "fact_claim_SourceKind_not_null" NOT NULL,
                claim_type character varying(30) CONSTRAINT "fact_claim_ClaimType_not_null" NOT NULL,
                claim_status character varying(20) CONSTRAINT "fact_claim_ClaimStatus_not_null" NOT NULL,
                source character varying(500) CONSTRAINT "fact_claim_Source_not_null" NOT NULL,
                asserted_at timestamp with time zone CONSTRAINT "fact_claim_AssertedAt_not_null" NOT NULL,
                actor_subject_id uuid,
                source_document_id uuid,
                is_effective boolean CONSTRAINT "fact_claim_IsEffective_not_null" NOT NULL,
                supersedes_id uuid,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_fact_claim_claim_status CHECK ((claim_status IN ('active', 'stopped', 'superseded'))),
                CONSTRAINT ck_fact_claim_source_kind CHECK ((source_kind IN ('portal', 'document', 'user')))
            );

            CREATE TABLE core.fact_conflict (
                id uuid CONSTRAINT "fact_conflict_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "fact_conflict_SubjectId_not_null" NOT NULL,
                lens character varying(50) CONSTRAINT "fact_conflict_Lens_not_null" NOT NULL,
                fact_key character varying(500) CONSTRAINT "fact_conflict_FactKey_not_null" NOT NULL,
                existing_claim_id uuid CONSTRAINT "fact_conflict_ExistingClaimId_not_null" NOT NULL,
                incoming_claim_id uuid CONSTRAINT "fact_conflict_IncomingClaimId_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "fact_conflict_OpenedAt_not_null" NOT NULL,
                resolved_at timestamp with time zone,
                resolution character varying(30),
                resolved_claim_id uuid,
                resolved_by uuid,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE core.grant_event (
                id uuid CONSTRAINT "grant_event_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "grant_event_At_not_null" NOT NULL,
                grant_id uuid CONSTRAINT "grant_event_GrantId_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "grant_event_Action_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "grant_event_SubjectId_not_null" NOT NULL,
                grantee_id uuid CONSTRAINT "grant_event_GranteeId_not_null" NOT NULL,
                domain character varying(50) CONSTRAINT "grant_event_Domain_not_null" NOT NULL,
                includes_sensitive boolean CONSTRAINT "grant_event_IncludesSensitive_not_null" NOT NULL,
                actor_person_id uuid,
                actor character varying(400) CONSTRAINT "grant_event_Actor_not_null" NOT NULL,
                origin character varying(20) CONSTRAINT "grant_event_Origin_not_null" NOT NULL,
                request_id character varying(100) CONSTRAINT "grant_event_RequestId_not_null" NOT NULL,
                note character varying(1000)
            );

            CREATE TABLE core.guardianship (
                id uuid CONSTRAINT "guardianship_Id_not_null" NOT NULL,
                guardian_id uuid CONSTRAINT "guardianship_GuardianId_not_null" NOT NULL,
                child_id uuid CONSTRAINT "guardianship_ChildId_not_null" NOT NULL,
                starts_on date CONSTRAINT "guardianship_StartsOn_not_null" NOT NULL,
                ends_on date,
                created_at timestamp with time zone CONSTRAINT "guardianship_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE core.household (
                id uuid CONSTRAINT "household_Id_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "household_Name_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "household_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE core.person_account (
                id uuid CONSTRAINT "person_account_Id_not_null" NOT NULL,
                login character varying(400) CONSTRAINT "person_account_Login_not_null" NOT NULL,
                person_id uuid CONSTRAINT "person_account_PersonId_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "person_account_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE core.source_document (
                id uuid CONSTRAINT "source_document_Id_not_null" NOT NULL,
                subject_id uuid,
                domain character varying(50) CONSTRAINT "source_document_Domain_not_null" NOT NULL,
                file_name character varying(500) CONSTRAINT "source_document_FileName_not_null" NOT NULL,
                content_type character varying(100) CONSTRAINT "source_document_ContentType_not_null" NOT NULL,
                sha256 character varying(64) CONSTRAINT "source_document_Sha256_not_null" NOT NULL,
                size_bytes bigint CONSTRAINT "source_document_SizeBytes_not_null" NOT NULL,
                storage_path character varying(1000) CONSTRAINT "source_document_StoragePath_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "source_document_ImportedAt_not_null" NOT NULL,
                notes text,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE goals.check_in (
                id uuid CONSTRAINT "goal_check_in_Id_not_null" NOT NULL,
                goal_id uuid CONSTRAINT "goal_check_in_GoalId_not_null" NOT NULL,
                date date CONSTRAINT "goal_check_in_Date_not_null" NOT NULL,
                amount numeric(18,4) CONSTRAINT "goal_check_in_Amount_not_null" NOT NULL,
                note character varying(1000),
                created_at timestamp with time zone CONSTRAINT "goal_check_in_RecordedAt_not_null" NOT NULL,
                recorded_by character varying(400) CONSTRAINT "goal_check_in_RecordedBy_not_null" NOT NULL,
                supersedes_id uuid,
                is_superseded boolean CONSTRAINT "goal_check_in_IsSuperseded_not_null" NOT NULL,
                is_removal boolean CONSTRAINT "goal_check_in_IsRemoval_not_null" NOT NULL,
                evidence character varying(300),
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT goal_check_in_updated_at_not_null NOT NULL
            );

            CREATE TABLE goals.goal (
                id uuid CONSTRAINT "goal_Id_not_null" NOT NULL,
                owner_person_id uuid CONSTRAINT "goal_OwnerPersonId_not_null" NOT NULL,
                title character varying(200) CONSTRAINT "goal_Title_not_null" NOT NULL,
                title_key character varying(200) CONSTRAINT "goal_TitleKey_not_null" NOT NULL,
                target numeric(18,4) CONSTRAINT "goal_Target_not_null" NOT NULL,
                unit character varying(40) CONSTRAINT "goal_Unit_not_null" NOT NULL,
                period character varying(10) CONSTRAINT "goal_Period_not_null" NOT NULL,
                weekdays integer CONSTRAINT "goal_Weekdays_not_null" NOT NULL,
                time_zone character varying(100) CONSTRAINT "goal_TimeZone_not_null" NOT NULL,
                starts_on date CONSTRAINT "goal_StartsOn_not_null" NOT NULL,
                ends_on date,
                archived_on date,
                created_at timestamp with time zone CONSTRAINT "goal_CreatedAt_not_null" NOT NULL,
                created_by character varying(400) CONSTRAINT "goal_CreatedBy_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE goals.pause (
                id uuid CONSTRAINT "goal_pause_Id_not_null" NOT NULL,
                goal_id uuid CONSTRAINT "goal_pause_GoalId_not_null" NOT NULL,
                starts_on date CONSTRAINT "goal_pause_StartsOn_not_null" NOT NULL,
                ends_on date,
                created_at timestamp with time zone DEFAULT now() CONSTRAINT goal_pause_created_at_not_null NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT goal_pause_updated_at_not_null NOT NULL
            );

            CREATE TABLE goals.share (
                id uuid CONSTRAINT "goal_share_Id_not_null" NOT NULL,
                goal_id uuid CONSTRAINT "goal_share_GoalId_not_null" NOT NULL,
                grantee_person_id uuid CONSTRAINT "goal_share_GranteePersonId_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "goal_share_CreatedAt_not_null" NOT NULL,
                created_by uuid CONSTRAINT "goal_share_CreatedBy_not_null" NOT NULL,
                revoked_at timestamp with time zone,
                revoked_by uuid,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT goal_share_updated_at_not_null NOT NULL
            );

            CREATE TABLE integrations.connected_service (
                id uuid CONSTRAINT "connected_service_Id_not_null" NOT NULL,
                name character varying(60) CONSTRAINT "connected_service_Name_not_null" NOT NULL,
                name_key character varying(60) CONSTRAINT "connected_service_NameKey_not_null" NOT NULL,
                subtitle character varying(120),
                url character varying(500),
                icon_key character varying(30) CONSTRAINT "connected_service_IconKey_not_null" NOT NULL,
                sort_order integer CONSTRAINT "connected_service_SortOrder_not_null" NOT NULL,
                is_enabled boolean CONSTRAINT "connected_service_IsEnabled_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE integrations.inbound_event (
                id uuid CONSTRAINT "inbound_event_Id_not_null" NOT NULL,
                delivery_id character varying(200) CONSTRAINT "inbound_event_DeliveryId_not_null" NOT NULL,
                type character varying(40) CONSTRAINT "inbound_event_Type_not_null" NOT NULL,
                title character varying(200) CONSTRAINT "inbound_event_Title_not_null" NOT NULL,
                detail character varying(1000),
                url character varying(500),
                occurred_at timestamp with time zone CONSTRAINT "inbound_event_OccurredAt_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "inbound_event_ReceivedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE integrations.inbound_webhook (
                id uuid CONSTRAINT "inbound_webhook_Id_not_null" NOT NULL,
                token_hash bytea CONSTRAINT "inbound_webhook_TokenHash_not_null" NOT NULL,
                secret_hash bytea CONSTRAINT "inbound_webhook_SecretHash_not_null" NOT NULL,
                sealed_signing_key bytea,
                issued_at timestamp with time zone CONSTRAINT "inbound_webhook_IssuedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE mail.mailbox (
                id uuid CONSTRAINT "connected_mailbox_Id_not_null" NOT NULL,
                owner_person_id uuid CONSTRAINT "connected_mailbox_OwnerPersonId_not_null" NOT NULL,
                alias character varying(40) CONSTRAINT "connected_mailbox_Alias_not_null" NOT NULL,
                is_shared boolean CONSTRAINT "connected_mailbox_IsShared_not_null" NOT NULL,
                token_secret_id character varying(100) CONSTRAINT "connected_mailbox_TokenSecretId_not_null" NOT NULL,
                connected_at timestamp with time zone CONSTRAINT "connected_mailbox_ConnectedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() CONSTRAINT connected_mailbox_created_at_not_null NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT connected_mailbox_updated_at_not_null NOT NULL
            );

            CREATE TABLE media.watch_list_entry (
                id uuid CONSTRAINT "watch_list_entry_Id_not_null" NOT NULL,
                title character varying(200) CONSTRAINT "watch_list_entry_Title_not_null" NOT NULL,
                title_key character varying(200) CONSTRAINT "watch_list_entry_TitleKey_not_null" NOT NULL,
                kind character varying(10) CONSTRAINT "watch_list_entry_Kind_not_null" NOT NULL,
                year integer,
                added_by_person_id uuid CONSTRAINT "watch_list_entry_AddedByPersonId_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "watch_list_entry_AddedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_watch_list_entry_kind CHECK ((kind IN ('movie', 'show')))
            );

            CREATE TABLE mobile.confirmed_action_proposal (
                id uuid CONSTRAINT "confirmed_action_proposal_Id_not_null" NOT NULL,
                account_id uuid CONSTRAINT "confirmed_action_proposal_AccountId_not_null" NOT NULL,
                person_id uuid CONSTRAINT "confirmed_action_proposal_PersonId_not_null" NOT NULL,
                session_id uuid CONSTRAINT "confirmed_action_proposal_SessionId_not_null" NOT NULL,
                action character varying(80) CONSTRAINT "confirmed_action_proposal_Action_not_null" NOT NULL,
                resource_version uuid CONSTRAINT "confirmed_action_proposal_ResourceVersion_not_null" NOT NULL,
                hash character varying(64) CONSTRAINT "confirmed_action_proposal_Hash_not_null" NOT NULL,
                idempotency_key uuid CONSTRAINT "confirmed_action_proposal_IdempotencyKey_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "confirmed_action_proposal_PreparedAt_not_null" NOT NULL,
                expires_at timestamp with time zone CONSTRAINT "confirmed_action_proposal_ExpiresAt_not_null" NOT NULL,
                receipt_id uuid,
                completed_at timestamp with time zone,
                outcome character varying(32),
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_confirmed_action_proposal_outcome CHECK ((outcome IN ('applied', 'denied', 'expired', 'resource-changed', 'provider-failed', 'disconnect-pending', 'cleanup-pending', 'sync-running')))
            );

            CREATE TABLE mobile.monitor_event (
                sequence bigint CONSTRAINT "monitor_event_Sequence_not_null" NOT NULL,
                version uuid CONSTRAINT "monitor_event_Version_not_null" NOT NULL,
                person_id uuid CONSTRAINT "monitor_event_PersonId_not_null" NOT NULL,
                account_id uuid CONSTRAINT "monitor_event_AccountId_not_null" NOT NULL,
                session_id uuid CONSTRAINT "monitor_event_SessionId_not_null" NOT NULL,
                state text CONSTRAINT "monitor_event_State_not_null" NOT NULL,
                operation text CONSTRAINT "monitor_event_Operation_not_null" NOT NULL,
                interval_days integer CONSTRAINT "monitor_event_IntervalDays_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "monitor_event_At_not_null" NOT NULL,
                last_check timestamp with time zone,
                CONSTRAINT "monitor_event_IntervalDays_check" CHECK ((interval_days = ANY (ARRAY[1, 7]))),
                CONSTRAINT "monitor_event_State_check" CHECK ((state = ANY (ARRAY['pending'::text, 'active'::text, 'paused'::text, 'revoked'::text, 'emergency'::text])))
            );

            ALTER TABLE mobile.monitor_event ALTER COLUMN sequence ADD GENERATED ALWAYS AS IDENTITY (
                SEQUENCE NAME mobile."monitor_event_Sequence_seq"
                START WITH 1
                INCREMENT BY 1
                NO MINVALUE
                NO MAXVALUE
                CACHE 1
            );

            CREATE TABLE mobile.session (
                id uuid CONSTRAINT "mobile_session_Id_not_null" NOT NULL,
                person_id uuid CONSTRAINT "mobile_session_PersonId_not_null" NOT NULL,
                account_id uuid,
                session_hash text CONSTRAINT "mobile_session_SessionHash_not_null" NOT NULL,
                platform text CONSTRAINT "mobile_session_Platform_not_null" NOT NULL,
                label character varying(48) CONSTRAINT "mobile_session_Label_not_null" NOT NULL,
                last_seen timestamp with time zone CONSTRAINT "mobile_session_LastSeen_not_null" NOT NULL,
                revoked_at timestamp with time zone,
                login_hash bytea CONSTRAINT "mobile_session_LoginHash_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() CONSTRAINT mobile_session_created_at_not_null NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT mobile_session_updated_at_not_null NOT NULL
            );

            CREATE TABLE notifications.activity_preference (
                account_id uuid CONSTRAINT "activity_notification_preference_AccountId_not_null" NOT NULL,
                person_id uuid CONSTRAINT "activity_notification_preference_PersonId_not_null" NOT NULL,
                care_reminders boolean DEFAULT false CONSTRAINT "activity_notification_preference_CareReminders_not_null" NOT NULL,
                quiet_start integer,
                quiet_end integer,
                time_zone character varying(100) CONSTRAINT "activity_notification_preference_TimeZone_not_null" NOT NULL,
                daily_limit integer,
                created_at timestamp with time zone DEFAULT now() CONSTRAINT activity_notification_preference_created_at_not_null NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT activity_notification_preference_updated_at_not_null NOT NULL,
                CONSTRAINT "activity_notification_preference_DailyLimit_check" CHECK (((daily_limit >= 1) AND (daily_limit <= 100))),
                CONSTRAINT activity_notification_preference_check CHECK ((((quiet_start IS NULL) AND (quiet_end IS NULL)) OR ((quiet_start IS NOT NULL) AND (quiet_end IS NOT NULL) AND ((quiet_start >= 0) AND (quiet_start <= 1439)) AND ((quiet_end >= 0) AND (quiet_end <= 1439)) AND (quiet_start <> quiet_end))))
            );

            CREATE TABLE notifications.activity_read_receipt (
                account_id uuid CONSTRAINT "activity_read_receipt_AccountId_not_null" NOT NULL,
                person_id uuid CONSTRAINT "activity_read_receipt_PersonId_not_null" NOT NULL,
                event_id uuid CONSTRAINT "activity_read_receipt_EventId_not_null" NOT NULL,
                revision timestamp with time zone CONSTRAINT "activity_read_receipt_Revision_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE notifications.activity_snooze (
                account_id uuid CONSTRAINT "activity_snooze_AccountId_not_null" NOT NULL,
                person_id uuid CONSTRAINT "activity_snooze_PersonId_not_null" NOT NULL,
                event_id uuid CONSTRAINT "activity_snooze_EventId_not_null" NOT NULL,
                until timestamp with time zone CONSTRAINT "activity_snooze_Until_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE notifications.host_alert (
                id uuid CONSTRAINT "host_alert_Id_not_null" NOT NULL,
                key character varying(100) CONSTRAINT "host_alert_Key_not_null" NOT NULL,
                active boolean CONSTRAINT "host_alert_Active_not_null" NOT NULL,
                body character varying(200) CONSTRAINT "host_alert_Body_not_null" NOT NULL,
                changed_at timestamp with time zone CONSTRAINT "host_alert_ChangedAt_not_null" NOT NULL,
                raised_at timestamp with time zone CONSTRAINT "host_alert_RaisedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE notifications.host_alert_delivery (
                registration_id uuid CONSTRAINT "host_alert_delivery_RegistrationId_not_null" NOT NULL,
                alert_id uuid CONSTRAINT "host_alert_delivery_AlertId_not_null" NOT NULL,
                revision timestamp with time zone CONSTRAINT "host_alert_delivery_Revision_not_null" NOT NULL,
                person_id uuid CONSTRAINT "host_alert_delivery_PersonId_not_null" NOT NULL,
                sent_at timestamp with time zone CONSTRAINT "host_alert_delivery_SentAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE notifications.push_delivery (
                registration_id uuid CONSTRAINT "push_delivery_RegistrationId_not_null" NOT NULL,
                event_id uuid CONSTRAINT "push_delivery_EventId_not_null" NOT NULL,
                revision timestamp with time zone CONSTRAINT "push_delivery_Revision_not_null" NOT NULL,
                person_id uuid CONSTRAINT "push_delivery_PersonId_not_null" NOT NULL,
                sent_at timestamp with time zone DEFAULT now() CONSTRAINT "push_delivery_SentAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE notifications.push_registration (
                id uuid CONSTRAINT "push_registration_Id_not_null" NOT NULL,
                person_id uuid CONSTRAINT "push_registration_PersonId_not_null" NOT NULL,
                account_id uuid CONSTRAINT "push_registration_AccountId_not_null" NOT NULL,
                session_id uuid,
                provider character varying(10) CONSTRAINT "push_registration_Provider_not_null" NOT NULL,
                token character varying(4096),
                permission_granted boolean CONSTRAINT "push_registration_PermissionGranted_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT "push_registration_UpdatedAt_not_null" NOT NULL,
                p256dh character varying(100),
                auth character varying(50),
                web_session_id uuid,
                signed_in_at timestamp with time zone,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT "push_registration_Provider_check" CHECK ((provider IN ('fcm', 'apns', 'webpush'))),
                CONSTRAINT push_registration_check CHECK (((permission_granted = false) OR (token IS NOT NULL))),
                CONSTRAINT push_registration_kind_check CHECK (
            CASE
                WHEN ((provider)::text = 'webpush'::text) THEN ((session_id IS NULL) AND (token IS NOT NULL) AND (p256dh IS NOT NULL) AND (auth IS NOT NULL) AND (signed_in_at IS NOT NULL))
                ELSE (session_id IS NOT NULL)
            END)
            );

            CREATE TABLE weather.location (
                id uuid CONSTRAINT "named_location_Id_not_null" NOT NULL,
                owner_person_id uuid CONSTRAINT "named_location_OwnerPersonId_not_null" NOT NULL,
                name character varying(40) CONSTRAINT "named_location_Name_not_null" NOT NULL,
                latitude double precision CONSTRAINT "named_location_Latitude_not_null" NOT NULL,
                longitude double precision CONSTRAINT "named_location_Longitude_not_null" NOT NULL,
                is_shared boolean CONSTRAINT "named_location_IsShared_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "named_location_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() CONSTRAINT named_location_updated_at_not_null NOT NULL
            );

            ALTER TABLE ONLY core.household
                ADD CONSTRAINT "PK_household" PRIMARY KEY (id);

            ALTER TABLE ONLY core.data_subject
                ADD CONSTRAINT "PK_data_subject" PRIMARY KEY (id);

            ALTER TABLE ONLY core.source_document
                ADD CONSTRAINT "PK_source_document" PRIMARY KEY (id);

            CREATE INDEX "IX_source_document_subject_id" ON core.source_document USING btree (subject_id);

            ALTER TABLE ONLY core.access_grant
                ADD CONSTRAINT "PK_access_grant" PRIMARY KEY (id);

            ALTER TABLE ONLY core.access_log
                ADD CONSTRAINT "PK_access_log" PRIMARY KEY (id);

            ALTER TABLE ONLY core.grant_event
                ADD CONSTRAINT "PK_grant_event" PRIMARY KEY (id);

            ALTER TABLE ONLY core.guardianship
                ADD CONSTRAINT "PK_guardianship" PRIMARY KEY (id);

            ALTER TABLE ONLY core.person_account
                ADD CONSTRAINT "PK_person_account" PRIMARY KEY (id);

            CREATE INDEX "IX_access_grant_grantee_id_domain" ON core.access_grant USING btree (grantee_id, domain);

            CREATE INDEX "IX_access_grant_subject_id" ON core.access_grant USING btree (subject_id);

            CREATE INDEX "IX_access_log_subject_id_created_at" ON core.access_log USING btree (subject_id, created_at);

            CREATE INDEX "IX_grant_event_subject_id" ON core.grant_event USING btree (subject_id);

            CREATE INDEX "IX_guardianship_child_id" ON core.guardianship USING btree (child_id);

            CREATE INDEX "IX_guardianship_guardian_id" ON core.guardianship USING btree (guardian_id);

            CREATE INDEX "IX_person_account_person_id" ON core.person_account USING btree (person_id);

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT "PK_fact_claim" PRIMARY KEY (id);

            CREATE INDEX "IX_fact_claim_subject_id_lens_fact_key_asserted_at" ON core.fact_claim USING btree (subject_id, lens, fact_key, asserted_at);

            CREATE INDEX "IX_fact_claim_source_document_id" ON core.fact_claim USING btree (source_document_id);

            CREATE INDEX "IX_fact_claim_actor_subject_id" ON core.fact_claim USING btree (actor_subject_id);

            CREATE INDEX "IX_fact_claim_supersedes_id" ON core.fact_claim USING btree (supersedes_id);

            CREATE UNIQUE INDEX "IX_fact_claim_subject_id_lens_fact_key" ON core.fact_claim USING btree (subject_id, lens, fact_key) WHERE is_effective;

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT "PK_fact_conflict" PRIMARY KEY (id);

            CREATE INDEX "IX_fact_conflict_subject_id_lens_fact_key_resolved_at" ON core.fact_conflict USING btree (subject_id, lens, fact_key, resolved_at);

            CREATE INDEX "IX_fact_conflict_existing_claim_id" ON core.fact_conflict USING btree (existing_claim_id);

            CREATE INDEX "IX_fact_conflict_incoming_claim_id" ON core.fact_conflict USING btree (incoming_claim_id);

            CREATE INDEX "IX_fact_conflict_resolved_claim_id" ON core.fact_conflict USING btree (resolved_claim_id);

            ALTER TABLE ONLY core.care_reminder
                ADD CONSTRAINT "PK_care_reminder" PRIMARY KEY (id);

            CREATE INDEX "IX_care_reminder_domain_subject_id_due_on" ON core.care_reminder USING btree (domain, subject_id, due_on);

            CREATE INDEX "IX_care_reminder_subject_id" ON core.care_reminder USING btree (subject_id);

            CREATE INDEX "IX_fact_conflict_resolved_by" ON core.fact_conflict USING btree (resolved_by);

            ALTER TABLE ONLY mobile.session
                ADD CONSTRAINT mobile_session_pkey PRIMARY KEY (id);

            ALTER TABLE ONLY mobile.session
                ADD CONSTRAINT "mobile_session_AccountId_SessionHash_key" UNIQUE (account_id, session_hash);

            ALTER TABLE ONLY mobile.monitor_event
                ADD CONSTRAINT monitor_event_pkey PRIMARY KEY (sequence);

            ALTER TABLE ONLY mobile.monitor_event
                ADD CONSTRAINT "monitor_event_Version_key" UNIQUE (version);

            CREATE INDEX monitor_history ON mobile.monitor_event USING btree (account_id, person_id, sequence DESC);

            ALTER TABLE ONLY mobile.session
                ADD CONSTRAINT "mobile_session_LoginHash_SessionHash_key" UNIQUE (login_hash, session_hash);

            CREATE INDEX "IX_recording_subject_id_called_at" ON calls.recording USING btree (subject_id, called_at);

            CREATE INDEX "IX_audit_recording_id" ON calls.audit USING btree (recording_id);

            CREATE INDEX "IX_audit_subject_id" ON calls.audit USING btree (subject_id);

            ALTER TABLE ONLY mobile.confirmed_action_proposal
                ADD CONSTRAINT "PK_confirmed_action_proposal" PRIMARY KEY (id);

            ALTER TABLE ONLY notifications.activity_read_receipt
                ADD CONSTRAINT activity_read_receipt_pkey PRIMARY KEY (account_id, event_id);

            ALTER TABLE ONLY notifications.activity_preference
                ADD CONSTRAINT activity_notification_preference_pkey PRIMARY KEY (account_id);

            ALTER TABLE ONLY notifications.push_registration
                ADD CONSTRAINT push_registration_pkey PRIMARY KEY (id);

            ALTER TABLE ONLY notifications.push_registration
                ADD CONSTRAINT "push_registration_SessionId_key" UNIQUE (session_id);

            CREATE INDEX ix_push_registration_account ON notifications.push_registration USING btree (account_id);

            ALTER TABLE ONLY notifications.push_delivery
                ADD CONSTRAINT push_delivery_pkey PRIMARY KEY (registration_id, event_id, revision);

            ALTER TABLE ONLY notifications.activity_snooze
                ADD CONSTRAINT activity_snooze_pkey PRIMARY KEY (account_id, event_id);

            ALTER TABLE ONLY goals.goal
                ADD CONSTRAINT "PK_goal" PRIMARY KEY (id);

            CREATE INDEX "IX_goal_owner_person_id" ON goals.goal USING btree (owner_person_id);

            CREATE INDEX "IX_check_in_goal_id_date" ON goals.check_in USING btree (goal_id, date);

            CREATE UNIQUE INDEX "IX_check_in_supersedes_id" ON goals.check_in USING btree (supersedes_id);

            CREATE INDEX "IX_pause_goal_id" ON goals.pause USING btree (goal_id);

            CREATE UNIQUE INDEX "IX_share_goal_id_grantee_person_id" ON goals.share USING btree (goal_id, grantee_person_id) WHERE (revoked_at IS NULL);

            CREATE INDEX "IX_share_grantee_person_id" ON goals.share USING btree (grantee_person_id);

            ALTER TABLE ONLY commitments.commitment
                ADD CONSTRAINT "PK_commitment" PRIMARY KEY (id);

            CREATE INDEX "IX_commitment_owner_person_id" ON commitments.commitment USING btree (owner_person_id);

            CREATE INDEX "IX_event_actor_person_id" ON commitments.event USING btree (actor_person_id);

            CREATE INDEX "IX_event_commitment_id_created_at" ON commitments.event USING btree (commitment_id, created_at);

            CREATE UNIQUE INDEX "IX_check_in_goal_id_date_evidence" ON goals.check_in USING btree (goal_id, date, evidence) WHERE ((evidence IS NOT NULL) AND (NOT is_superseded) AND (NOT is_removal));

            CREATE UNIQUE INDEX ux_push_registration_webpush ON notifications.push_registration USING btree (token) WHERE ((provider)::text = 'webpush'::text);

            ALTER TABLE ONLY core.attachment
                ADD CONSTRAINT "PK_attachment" PRIMARY KEY (id);

            ALTER TABLE ONLY core.attachment_audit
                ADD CONSTRAINT "PK_attachment_audit" PRIMARY KEY (id);

            CREATE INDEX "IX_attachment_sha256" ON core.attachment USING btree (sha256);

            CREATE INDEX "IX_attachment_subject_id" ON core.attachment USING btree (subject_id);

            CREATE INDEX "IX_attachment_audit_attachment_id" ON core.attachment_audit USING btree (attachment_id);

            CREATE INDEX "IX_attachment_audit_subject_id" ON core.attachment_audit USING btree (subject_id);

            ALTER TABLE ONLY media.watch_list_entry
                ADD CONSTRAINT "PK_watch_list_entry" PRIMARY KEY (id);

            CREATE INDEX "IX_watch_list_entry_added_by_person_id" ON media.watch_list_entry USING btree (added_by_person_id);

            ALTER TABLE ONLY notifications.host_alert
                ADD CONSTRAINT host_alert_pkey PRIMARY KEY (id);

            ALTER TABLE ONLY notifications.host_alert_delivery
                ADD CONSTRAINT host_alert_delivery_pkey PRIMARY KEY (registration_id, alert_id, revision);

            ALTER TABLE ONLY integrations.connected_service
                ADD CONSTRAINT "PK_connected_service" PRIMARY KEY (id);

            ALTER TABLE ONLY integrations.inbound_event
                ADD CONSTRAINT "PK_inbound_event" PRIMARY KEY (id);

            ALTER TABLE ONLY integrations.inbound_webhook
                ADD CONSTRAINT "PK_inbound_webhook" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_inbound_webhook_token_hash" ON integrations.inbound_webhook USING btree (token_hash);

            ALTER TABLE ONLY notifications.host_alert
                ADD CONSTRAINT "host_alert_Key_key" UNIQUE (key);

            CREATE UNIQUE INDEX "IX_watch_list_entry_title_key_kind_year" ON media.watch_list_entry USING btree (title_key, kind, year) NULLS NOT DISTINCT;

            CREATE UNIQUE INDEX "IX_source_document_sha256" ON core.source_document USING btree (sha256);

            CREATE UNIQUE INDEX "IX_person_account_login" ON core.person_account USING btree (login);

            CREATE UNIQUE INDEX "IX_location_name" ON weather.location USING btree (name) WHERE is_shared;

            CREATE UNIQUE INDEX "IX_location_owner_person_id_name" ON weather.location USING btree (owner_person_id, name);

            CREATE UNIQUE INDEX "IX_inbound_event_delivery_id" ON integrations.inbound_event USING btree (delivery_id);

            CREATE INDEX "IX_inbound_event_created_at" ON integrations.inbound_event USING btree (created_at);

            CREATE UNIQUE INDEX "IX_goal_owner_person_id_title_key" ON goals.goal USING btree (owner_person_id, title_key) WHERE (archived_on IS NULL);

            CREATE UNIQUE INDEX "IX_data_subject_kind_display_name" ON core.data_subject USING btree (kind, display_name);

            CREATE UNIQUE INDEX "IX_connected_service_name_key" ON integrations.connected_service USING btree (name_key);

            CREATE UNIQUE INDEX "IX_mailbox_alias" ON mail.mailbox USING btree (alias) WHERE is_shared;

            CREATE UNIQUE INDEX "IX_mailbox_owner_person_id_alias" ON mail.mailbox USING btree (owner_person_id, alias);

            CREATE UNIQUE INDEX "IX_commitment_owner_person_id_title_key_due_on" ON commitments.commitment USING btree (owner_person_id, title_key, due_on) NULLS NOT DISTINCT WHERE ((status)::text = 'open'::text);

            CREATE UNIQUE INDEX "IX_care_reminder_domain_event_key" ON core.care_reminder USING btree (domain, event_key);

            CREATE UNIQUE INDEX "IX_recording_sha256" ON calls.recording USING btree (sha256);

            CREATE UNIQUE INDEX "IX_attachment_record_kind_record_id_sha256" ON core.attachment USING btree (record_kind, record_id, sha256);

            CREATE UNIQUE INDEX ux_household_single_row ON core.household USING btree ((true));

            CREATE UNIQUE INDEX ux_inbound_webhook_single_row ON integrations.inbound_webhook USING btree ((true));

            ALTER TABLE ONLY weather.location
                ADD CONSTRAINT "PK_location" PRIMARY KEY (id);

            ALTER TABLE ONLY goals.share
                ADD CONSTRAINT "PK_share" PRIMARY KEY (id);

            ALTER TABLE ONLY goals.pause
                ADD CONSTRAINT "PK_pause" PRIMARY KEY (id);

            ALTER TABLE ONLY goals.check_in
                ADD CONSTRAINT "PK_check_in" PRIMARY KEY (id);

            ALTER TABLE ONLY mail.mailbox
                ADD CONSTRAINT "PK_mailbox" PRIMARY KEY (id);

            ALTER TABLE ONLY commitments.event
                ADD CONSTRAINT "PK_event" PRIMARY KEY (id);

            ALTER TABLE ONLY calls.transcript
                ADD CONSTRAINT "PK_transcript" PRIMARY KEY (recording_id);

            ALTER TABLE ONLY calls.audit
                ADD CONSTRAINT "PK_audit" PRIMARY KEY (id);

            ALTER TABLE ONLY calls.recording
                ADD CONSTRAINT "PK_recording" PRIMARY KEY (id);

            CREATE UNIQUE INDEX ux_data_subject_kind_name ON core.data_subject USING btree (kind, lower(btrim((display_name)::text)));

            CREATE UNIQUE INDEX ux_location_owner_name ON weather.location USING btree (owner_person_id, lower(btrim((name)::text)));

            CREATE UNIQUE INDEX ux_location_shared_name ON weather.location USING btree (lower(btrim((name)::text))) WHERE is_shared;

            CREATE UNIQUE INDEX ux_mailbox_owner_alias ON mail.mailbox USING btree (owner_person_id, lower(btrim((alias)::text)));

            CREATE UNIQUE INDEX ux_mailbox_shared_alias ON mail.mailbox USING btree (lower(btrim((alias)::text))) WHERE is_shared;

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT ux_fact_claim_id_subject UNIQUE (id, subject_id);

            ALTER TABLE ONLY core.guardianship
                ADD CONSTRAINT ex_guardianship_overlap EXCLUDE USING gist (guardian_id WITH =, child_id WITH =, daterange(starts_on, ends_on, '[]'::text) WITH &&) WHERE (((ends_on IS NULL) OR (ends_on >= starts_on)));

            ALTER TABLE ONLY goals.pause
                ADD CONSTRAINT ex_pause_overlap EXCLUDE USING gist (goal_id WITH =, daterange(starts_on, ends_on, '[]'::text) WITH &&) WHERE (((ends_on IS NULL) OR (ends_on >= starts_on)));

            CREATE TRIGGER call_recording_audit_no_truncate BEFORE TRUNCATE ON calls.audit FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER call_recording_audit_no_update_or_delete BEFORE DELETE OR UPDATE ON calls.audit FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON calls.recording FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON calls.transcript FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER commitment_event_no_truncate BEFORE TRUNCATE ON commitments.event FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER commitment_event_no_update_or_delete BEFORE DELETE OR UPDATE ON commitments.event FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER commitment_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON commitments.commitment FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON commitments.commitment FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER access_log_no_truncate BEFORE TRUNCATE ON core.access_log FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER access_log_no_update_or_delete BEFORE DELETE OR UPDATE ON core.access_log FOR EACH ROW EXECUTE FUNCTION core.guard_prunable_log_mutation();

            CREATE TRIGGER attachment_audit_no_truncate BEFORE TRUNCATE ON core.attachment_audit FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER attachment_audit_no_update_or_delete BEFORE DELETE OR UPDATE ON core.attachment_audit FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER data_subject_kind_is_fixed BEFORE UPDATE OF kind ON core.data_subject FOR EACH ROW EXECUTE FUNCTION core.keep_subject_kind();

            CREATE TRIGGER grant_event_no_truncate BEFORE TRUNCATE ON core.grant_event FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER grant_event_no_update_or_delete BEFORE DELETE OR UPDATE ON core.grant_event FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.access_grant FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.attachment FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.data_subject FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.fact_claim FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.fact_conflict FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.guardianship FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.household FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.person_account FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.source_document FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER goal_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON goals.goal FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON goals.check_in FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON goals.goal FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON goals.pause FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON goals.share FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON integrations.connected_service FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON integrations.inbound_event FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON integrations.inbound_webhook FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER mailbox_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON mail.mailbox FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON mail.mailbox FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON media.watch_list_entry FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER monitor_event_no_truncate BEFORE TRUNCATE ON mobile.monitor_event FOR EACH STATEMENT EXECUTE FUNCTION core.reject_audit_mutation();

            CREATE TRIGGER monitor_event_no_update_or_delete BEFORE DELETE OR UPDATE ON mobile.monitor_event FOR EACH ROW EXECUTE FUNCTION core.guard_prunable_log_mutation();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON mobile.confirmed_action_proposal FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON mobile.session FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON notifications.activity_preference FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON notifications.activity_read_receipt FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON notifications.activity_snooze FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON notifications.host_alert FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON notifications.host_alert_delivery FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON notifications.push_delivery FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER location_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON weather.location FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON weather.location FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            ALTER TABLE ONLY core.source_document
                ADD CONSTRAINT "FK_source_document_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.access_grant
                ADD CONSTRAINT "FK_access_grant_data_subject_grantee_id" FOREIGN KEY (grantee_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.access_grant
                ADD CONSTRAINT "FK_access_grant_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.guardianship
                ADD CONSTRAINT "FK_guardianship_data_subject_child_id" FOREIGN KEY (child_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.guardianship
                ADD CONSTRAINT "FK_guardianship_data_subject_guardian_id" FOREIGN KEY (guardian_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.person_account
                ADD CONSTRAINT "FK_person_account_data_subject_person_id" FOREIGN KEY (person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT "FK_fact_claim_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT "FK_fact_claim_data_subject_actor_subject_id" FOREIGN KEY (actor_subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT "FK_fact_claim_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT "FK_fact_claim_fact_claim_supersedes_id" FOREIGN KEY (supersedes_id) REFERENCES core.fact_claim(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT "FK_fact_conflict_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT "FK_fact_conflict_fact_claim_existing_claim_id" FOREIGN KEY (existing_claim_id) REFERENCES core.fact_claim(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT "FK_fact_conflict_fact_claim_incoming_claim_id" FOREIGN KEY (incoming_claim_id) REFERENCES core.fact_claim(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT "FK_fact_conflict_fact_claim_resolved_claim_id" FOREIGN KEY (resolved_claim_id) REFERENCES core.fact_claim(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT "FK_fact_conflict_data_subject_resolved_by" FOREIGN KEY (resolved_by) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.care_reminder
                ADD CONSTRAINT "FK_care_reminder_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY mobile.session
                ADD CONSTRAINT "mobile_session_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY mobile.monitor_event
                ADD CONSTRAINT "monitor_event_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY mobile.session
                ADD CONSTRAINT "mobile_session_AccountId_fkey" FOREIGN KEY (account_id) REFERENCES core.person_account(id) ON DELETE SET NULL;

            ALTER TABLE ONLY notifications.activity_read_receipt
                ADD CONSTRAINT "activity_read_receipt_AccountId_fkey" FOREIGN KEY (account_id) REFERENCES core.person_account(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.activity_read_receipt
                ADD CONSTRAINT "activity_read_receipt_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY notifications.activity_read_receipt
                ADD CONSTRAINT "activity_read_receipt_EventId_fkey" FOREIGN KEY (event_id) REFERENCES core.care_reminder(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.activity_preference
                ADD CONSTRAINT "activity_notification_preference_AccountId_fkey" FOREIGN KEY (account_id) REFERENCES core.person_account(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.activity_preference
                ADD CONSTRAINT "activity_notification_preference_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY notifications.push_registration
                ADD CONSTRAINT "push_registration_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY notifications.push_registration
                ADD CONSTRAINT "push_registration_AccountId_fkey" FOREIGN KEY (account_id) REFERENCES core.person_account(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.push_registration
                ADD CONSTRAINT "push_registration_SessionId_fkey" FOREIGN KEY (session_id) REFERENCES mobile.session(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.push_delivery
                ADD CONSTRAINT "push_delivery_RegistrationId_fkey" FOREIGN KEY (registration_id) REFERENCES notifications.push_registration(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.push_delivery
                ADD CONSTRAINT "push_delivery_EventId_fkey" FOREIGN KEY (event_id) REFERENCES core.care_reminder(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.push_delivery
                ADD CONSTRAINT "push_delivery_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY notifications.activity_snooze
                ADD CONSTRAINT "activity_snooze_AccountId_fkey" FOREIGN KEY (account_id) REFERENCES core.person_account(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.activity_snooze
                ADD CONSTRAINT "activity_snooze_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY notifications.activity_snooze
                ADD CONSTRAINT "activity_snooze_EventId_fkey" FOREIGN KEY (event_id) REFERENCES core.care_reminder(id) ON DELETE CASCADE;

            ALTER TABLE ONLY goals.goal
                ADD CONSTRAINT "FK_goal_data_subject_owner_person_id" FOREIGN KEY (owner_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY commitments.commitment
                ADD CONSTRAINT "FK_commitment_data_subject_owner_person_id" FOREIGN KEY (owner_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY core.attachment
                ADD CONSTRAINT "FK_attachment_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY media.watch_list_entry
                ADD CONSTRAINT "FK_watch_list_entry_data_subject_added_by_person_id" FOREIGN KEY (added_by_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY notifications.host_alert_delivery
                ADD CONSTRAINT "host_alert_delivery_RegistrationId_fkey" FOREIGN KEY (registration_id) REFERENCES notifications.push_registration(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.host_alert_delivery
                ADD CONSTRAINT "host_alert_delivery_AlertId_fkey" FOREIGN KEY (alert_id) REFERENCES notifications.host_alert(id) ON DELETE CASCADE;

            ALTER TABLE ONLY notifications.host_alert_delivery
                ADD CONSTRAINT "host_alert_delivery_PersonId_fkey" FOREIGN KEY (person_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY goals.check_in
                ADD CONSTRAINT "FK_check_in_check_in_supersedes_id" FOREIGN KEY (supersedes_id) REFERENCES goals.check_in(id) ON DELETE CASCADE;

            ALTER TABLE ONLY goals.check_in
                ADD CONSTRAINT "FK_check_in_goal_goal_id" FOREIGN KEY (goal_id) REFERENCES goals.goal(id) ON DELETE CASCADE;

            ALTER TABLE ONLY commitments.event
                ADD CONSTRAINT "FK_event_commitment_commitment_id" FOREIGN KEY (commitment_id) REFERENCES commitments.commitment(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY commitments.event
                ADD CONSTRAINT "FK_event_data_subject_actor_person_id" FOREIGN KEY (actor_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY weather.location
                ADD CONSTRAINT "FK_location_data_subject_owner_person_id" FOREIGN KEY (owner_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY mail.mailbox
                ADD CONSTRAINT "FK_mailbox_data_subject_owner_person_id" FOREIGN KEY (owner_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY goals.pause
                ADD CONSTRAINT "FK_pause_goal_goal_id" FOREIGN KEY (goal_id) REFERENCES goals.goal(id) ON DELETE CASCADE;

            ALTER TABLE ONLY calls.recording
                ADD CONSTRAINT "FK_recording_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY goals.share
                ADD CONSTRAINT "FK_share_data_subject_grantee_person_id" FOREIGN KEY (grantee_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY goals.share
                ADD CONSTRAINT "FK_share_goal_goal_id" FOREIGN KEY (goal_id) REFERENCES goals.goal(id) ON DELETE CASCADE;

            ALTER TABLE ONLY calls.transcript
                ADD CONSTRAINT "FK_transcript_recording_recording_id" FOREIGN KEY (recording_id) REFERENCES calls.recording(id) ON DELETE CASCADE;

            ALTER TABLE ONLY core.fact_claim
                ADD CONSTRAINT fk_fact_claim_superseded_subject FOREIGN KEY (supersedes_id, subject_id) REFERENCES core.fact_claim(id, subject_id);

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT fk_fact_conflict_existing_subject FOREIGN KEY (existing_claim_id, subject_id) REFERENCES core.fact_claim(id, subject_id);

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT fk_fact_conflict_incoming_subject FOREIGN KEY (incoming_claim_id, subject_id) REFERENCES core.fact_claim(id, subject_id);

            ALTER TABLE ONLY core.fact_conflict
                ADD CONSTRAINT fk_fact_conflict_resolved_subject FOREIGN KEY (resolved_claim_id, subject_id) REFERENCES core.fact_claim(id, subject_id);

            REVOKE ALL ON FUNCTION core.prune_old_records(target text) FROM PUBLIC;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialCore cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
