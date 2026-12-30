using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Health.Migrations;

/// <summary>Creates the health schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialHealth : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS health;

            CREATE FUNCTION health.blank_deleted_person_log_content(person uuid) RETURNS integer
                LANGUAGE plpgsql SECURITY DEFINER
                SET search_path TO 'pg_catalog', 'pg_temp'
                AS $$
            DECLARE
                entries integer;
                notes integer;
            BEGIN
                IF person IS NULL THEN
                    RAISE EXCEPTION 'blank_deleted_person_log_content needs a person id';
                END IF;
                PERFORM set_config('sailfold.log_blanking', 'on', true);
                UPDATE health.change_log SET before = NULL, after = NULL
                    WHERE subject_id = person AND kind <> 'health_data'
                    AND (before IS NOT NULL OR after IS NOT NULL);
                GET DIAGNOSTICS entries = ROW_COUNT;
                UPDATE core.grant_event SET note = NULL
                    WHERE subject_id = person AND domain = 'health' AND note IS NOT NULL;
                GET DIAGNOSTICS notes = ROW_COUNT;
                PERFORM set_config('sailfold.log_blanking', '', true);
                RETURN entries + notes;
            END;
            $$;

            CREATE FUNCTION health.guard_grant_event_mutation() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                IF TG_OP = 'UPDATE' AND current_setting('sailfold.log_blanking', true) = 'on' THEN
                    IF NEW.note IS NULL AND (to_jsonb(NEW) - 'note') = (to_jsonb(OLD) - 'note') THEN
                        RETURN NEW;
                    END IF;
                END IF;
                RAISE EXCEPTION 'core.grant_event is append-only; % is not permitted', TG_OP;
            END;
            $$;

            CREATE FUNCTION health.reject_change_log_mutation() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                IF TG_OP = 'UPDATE' AND current_setting('sailfold.log_blanking', true) = 'on' THEN
                    IF NEW.before IS NULL AND NEW.after IS NULL
                        AND (to_jsonb(NEW) - 'before' - 'after') = (to_jsonb(OLD) - 'before' - 'after') THEN
                        RETURN NEW;
                    END IF;
                END IF;
                RAISE EXCEPTION 'health.change_log is append-only; % is not permitted', TG_OP;
            END;
            $$;

            CREATE TABLE health.change_log (
                id uuid CONSTRAINT "change_log_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "change_log_At_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "change_log_Action_not_null" NOT NULL,
                kind character varying(50) CONSTRAINT "change_log_Kind_not_null" NOT NULL,
                record_id uuid CONSTRAINT "change_log_RecordId_not_null" NOT NULL,
                subject_id uuid,
                before jsonb,
                after jsonb,
                actor character varying(400) CONSTRAINT "change_log_Actor_not_null" NOT NULL,
                origin character varying(20) CONSTRAINT "change_log_Origin_not_null" NOT NULL,
                request_id character varying(100) CONSTRAINT "change_log_RequestId_not_null" NOT NULL
            );

            CREATE TABLE health.connection (
                id uuid CONSTRAINT "epic_connection_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "epic_connection_SubjectId_not_null" NOT NULL,
                provider_id uuid CONSTRAINT "epic_connection_ProviderId_not_null" NOT NULL,
                fhir_base character varying(500) CONSTRAINT "epic_connection_FhirBase_not_null" NOT NULL,
                patient_fhir_id character varying(200) CONSTRAINT "epic_connection_PatientFhirId_not_null" NOT NULL,
                refresh_token_secret_id character varying(100) CONSTRAINT "epic_connection_RefreshTokenSecretId_not_null" NOT NULL,
                status character varying(20) DEFAULT 'active'::character varying CONSTRAINT "epic_connection_Status_not_null" NOT NULL,
                connected_at timestamp with time zone CONSTRAINT "epic_connection_ConnectedAt_not_null" NOT NULL,
                last_synced_at timestamp with time zone,
                last_error character varying(1000),
                client_secret_id character varying(100),
                client_id character varying(200),
                public_client boolean DEFAULT false CONSTRAINT "epic_connection_PublicClient_not_null" NOT NULL,
                trusted_authorization_host character varying(253),
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_connection_status CHECK ((status IN ('active', 'needs-reconnect', 'disconnecting')))
            );

            CREATE TABLE health.data_deletion (
                id uuid CONSTRAINT "data_deletion_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "data_deletion_SubjectId_not_null" NOT NULL,
                requested_by uuid CONSTRAINT "data_deletion_RequestedBy_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "data_deletion_At_not_null" NOT NULL,
                completed_at timestamp with time zone,
                counts jsonb CONSTRAINT "data_deletion_Counts_not_null" NOT NULL,
                pending jsonb CONSTRAINT "data_deletion_Pending_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE health.ingest_run (
                id uuid CONSTRAINT "ingest_run_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "ingest_run_SubjectId_not_null" NOT NULL,
                provider_id uuid,
                source_document_id uuid,
                started_at timestamp with time zone CONSTRAINT "ingest_run_StartedAt_not_null" NOT NULL,
                finished_at timestamp with time zone,
                outcome character varying(20) CONSTRAINT "ingest_run_Outcome_not_null" NOT NULL,
                added integer CONSTRAINT "ingest_run_Added_not_null" NOT NULL,
                updated integer CONSTRAINT "ingest_run_Updated_not_null" NOT NULL,
                skipped integer CONSTRAINT "ingest_run_Skipped_not_null" NOT NULL,
                unsupported integer CONSTRAINT "ingest_run_Unsupported_not_null" NOT NULL,
                warnings jsonb CONSTRAINT "ingest_run_Warnings_not_null" NOT NULL,
                mapper_version character varying(50) CONSTRAINT "ingest_run_MapperVersion_not_null" NOT NULL,
                actor character varying(400) CONSTRAINT "ingest_run_Actor_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_ingest_run_outcome CHECK ((outcome IN ('running', 'completed', 'failed')))
            );

            CREATE TABLE health.provider (
                id uuid CONSTRAINT "provider_Id_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "provider_Name_not_null" NOT NULL,
                kind character varying(50),
                default_sensitivity character varying(20) DEFAULT 'standard'::character varying CONSTRAINT "provider_DefaultSensitivity_not_null" NOT NULL,
                notes character varying(2000),
                created_at timestamp with time zone CONSTRAINT "provider_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE health.resource (
                id uuid CONSTRAINT "resource_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "resource_SubjectId_not_null" NOT NULL,
                resource_type character varying(50) CONSTRAINT "resource_ResourceType_not_null" NOT NULL,
                fhir_id character varying(200) CONSTRAINT "resource_FhirId_not_null" NOT NULL,
                version integer CONSTRAINT "resource_Version_not_null" NOT NULL,
                is_current boolean CONSTRAINT "resource_IsCurrent_not_null" NOT NULL,
                resource jsonb CONSTRAINT "resource_Resource_not_null" NOT NULL,
                effective_at timestamp with time zone,
                code_system character varying(300),
                code character varying(100),
                display character varying(500),
                sensitivity character varying(20) DEFAULT 'standard'::character varying CONSTRAINT "resource_Sensitivity_not_null" NOT NULL,
                provider_id uuid,
                source_document_id uuid,
                ingest_run_id uuid,
                source_record_id character varying(200),
                content_hash character varying(64) CONSTRAINT "resource_ContentHash_not_null" NOT NULL,
                mapping_version character varying(50) CONSTRAINT "resource_MappingVersion_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "resource_IngestedAt_not_null" NOT NULL,
                superseded_at timestamp with time zone,
                source_kind character varying(30) DEFAULT 'provider'::character varying CONSTRAINT "resource_SourceKind_not_null" NOT NULL,
                source_type character varying(30) DEFAULT 'document'::character varying CONSTRAINT "resource_SourceType_not_null" NOT NULL,
                reporter_id uuid,
                asserted_at timestamp with time zone DEFAULT now() CONSTRAINT "resource_AssertedAt_not_null" NOT NULL,
                claim_status character varying(20) DEFAULT 'current'::character varying CONSTRAINT "resource_ClaimStatus_not_null" NOT NULL,
                fact_claim_id uuid,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_resource_claim_status CHECK ((claim_status IN ('current', 'stopped'))),
                CONSTRAINT ck_resource_source_kind CHECK ((source_kind IN ('provider', 'self_reported')))
            );

            ALTER TABLE ONLY health.change_log
                ADD CONSTRAINT "PK_change_log" PRIMARY KEY (id);

            ALTER TABLE ONLY health.ingest_run
                ADD CONSTRAINT "PK_ingest_run" PRIMARY KEY (id);

            ALTER TABLE ONLY health.provider
                ADD CONSTRAINT "PK_provider" PRIMARY KEY (id);

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "PK_resource" PRIMARY KEY (id);

            CREATE INDEX "IX_change_log_created_at" ON health.change_log USING btree (created_at);

            CREATE INDEX "IX_ingest_run_subject_id_started_at" ON health.ingest_run USING btree (subject_id, started_at);

            CREATE INDEX "IX_resource_ingest_run_id" ON health.resource USING btree (ingest_run_id);

            CREATE INDEX "IX_resource_provider_id" ON health.resource USING btree (provider_id);

            CREATE INDEX "IX_resource_source_document_id" ON health.resource USING btree (source_document_id);

            CREATE UNIQUE INDEX "IX_resource_subject_id_content_hash" ON health.resource USING btree (subject_id, content_hash);

            CREATE INDEX "IX_resource_subject_id_provider_id_fhir_id_version" ON health.resource USING btree (subject_id, provider_id, fhir_id, version);

            CREATE INDEX "IX_resource_subject_id_resource_type_effective_at" ON health.resource USING btree (subject_id, resource_type, effective_at);

            ALTER TABLE ONLY health.connection
                ADD CONSTRAINT "PK_connection" PRIMARY KEY (id);

            CREATE INDEX "IX_connection_provider_id" ON health.connection USING btree (provider_id);

            CREATE UNIQUE INDEX "IX_connection_subject_id_provider_id" ON health.connection USING btree (subject_id, provider_id);

            CREATE UNIQUE INDEX "IX_resource_fact_claim_id" ON health.resource USING btree (fact_claim_id) WHERE (fact_claim_id IS NOT NULL);

            CREATE INDEX "IX_resource_subject_id_source_kind_asserted_at" ON health.resource USING btree (subject_id, source_kind, asserted_at);

            ALTER TABLE ONLY health.data_deletion
                ADD CONSTRAINT "PK_data_deletion" PRIMARY KEY (id);

            CREATE INDEX "IX_data_deletion_subject_id" ON health.data_deletion USING btree (subject_id);

            CREATE UNIQUE INDEX "IX_provider_name" ON health.provider USING btree (name);

            CREATE INDEX "IX_resource_reporter_id" ON health.resource USING btree (reporter_id);

            CREATE UNIQUE INDEX ux_provider_name ON health.provider USING btree (lower(btrim((name)::text)));

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT ex_resource_one_current EXCLUDE USING btree (subject_id WITH =, COALESCE(provider_id, '00000000-0000-0000-0000-000000000000'::uuid) WITH =, resource_type WITH =, fhir_id WITH =) WHERE (is_current) DEFERRABLE INITIALLY DEFERRED;

            ALTER TABLE ONLY health.ingest_run
                ADD CONSTRAINT ux_ingest_run_id_subject UNIQUE (id, subject_id);

            CREATE TRIGGER change_log_no_truncate BEFORE TRUNCATE ON health.change_log FOR EACH STATEMENT EXECUTE FUNCTION health.reject_change_log_mutation();

            CREATE TRIGGER change_log_no_update_or_delete BEFORE DELETE OR UPDATE ON health.change_log FOR EACH ROW EXECUTE FUNCTION health.reject_change_log_mutation();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON health.connection FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON health.data_deletion FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON health.ingest_run FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON health.provider FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON health.resource FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            ALTER TABLE ONLY health.ingest_run
                ADD CONSTRAINT "FK_ingest_run_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "FK_resource_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "FK_resource_ingest_run_ingest_run_id" FOREIGN KEY (ingest_run_id) REFERENCES health.ingest_run(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "FK_resource_provider_provider_id" FOREIGN KEY (provider_id) REFERENCES health.provider(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "FK_resource_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.connection
                ADD CONSTRAINT "FK_connection_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.connection
                ADD CONSTRAINT "FK_connection_provider_provider_id" FOREIGN KEY (provider_id) REFERENCES health.provider(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "FK_resource_data_subject_reporter_id" FOREIGN KEY (reporter_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT "resource_FactClaimId_fkey" FOREIGN KEY (fact_claim_id) REFERENCES core.fact_claim(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT fk_resource_ingest_run_subject FOREIGN KEY (ingest_run_id, subject_id) REFERENCES health.ingest_run(id, subject_id);

            ALTER TABLE ONLY health.resource
                ADD CONSTRAINT fk_resource_fact_claim_subject FOREIGN KEY (fact_claim_id, subject_id) REFERENCES core.fact_claim(id, subject_id);

            REVOKE ALL ON FUNCTION health.blank_deleted_person_log_content(person uuid) FROM PUBLIC;

            -- Core creates this trigger before the health schema exists; health replaces it so a person's deletion can blank grant notes.
            DROP TRIGGER grant_event_no_update_or_delete ON core.grant_event;
            CREATE TRIGGER grant_event_no_update_or_delete BEFORE DELETE OR UPDATE ON core.grant_event FOR EACH ROW EXECUTE FUNCTION health.guard_grant_event_mutation();
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialHealth cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
