using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Pets.Migrations;

/// <summary>Creates the pets schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialPets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS pets;

            CREATE FUNCTION pets.reject_change_log_mutation() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                RAISE EXCEPTION 'pets.change_log is append-only; % is not permitted', TG_OP;
                RETURN NULL;
            END;
            $$;

            CREATE TABLE pets.care_share (
                id uuid CONSTRAINT "care_share_Id_not_null" NOT NULL,
                created_by uuid CONSTRAINT "care_share_CreatedBy_not_null" NOT NULL,
                pet_ids uuid[] CONSTRAINT "care_share_PetIds_not_null" NOT NULL,
                credential_hash character varying(64) CONSTRAINT "care_share_CredentialHash_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "care_share_CreatedAt_not_null" NOT NULL,
                expires_at timestamp with time zone CONSTRAINT "care_share_ExpiresAt_not_null" NOT NULL,
                revoked_at timestamp with time zone,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT "CK_care_share_expiry" CHECK (((expires_at > created_at) AND (expires_at <= (created_at + '168:00:00'::interval))))
            );

            CREATE TABLE pets.change_log (
                id uuid CONSTRAINT "change_log_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "change_log_At_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "change_log_Action_not_null" NOT NULL,
                kind character varying(30) CONSTRAINT "change_log_Kind_not_null" NOT NULL,
                record_id uuid CONSTRAINT "change_log_RecordId_not_null" NOT NULL,
                pet_id uuid,
                before jsonb CONSTRAINT "change_log_Before_not_null" NOT NULL,
                after jsonb,
                actor character varying(300) DEFAULT 'local'::character varying CONSTRAINT "change_log_Actor_not_null" NOT NULL,
                origin character varying(20) DEFAULT 'local'::character varying CONSTRAINT "change_log_Origin_not_null" NOT NULL,
                request_id character varying(100) DEFAULT ''::character varying CONSTRAINT "change_log_RequestId_not_null" NOT NULL
            );

            CREATE TABLE pets.clinic (
                id uuid CONSTRAINT "clinic_Id_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "clinic_Name_not_null" NOT NULL,
                name_key character varying(200) CONSTRAINT "clinic_NameKey_not_null" NOT NULL,
                portal_address character varying(500) CONSTRAINT "clinic_PortalAddress_not_null" NOT NULL,
                portal_kind character varying(50),
                created_at timestamp with time zone CONSTRAINT "clinic_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone CONSTRAINT "clinic_UpdatedAt_not_null" NOT NULL
            );

            CREATE TABLE pets.condition (
                id uuid CONSTRAINT "condition_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "condition_PetId_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "condition_Name_not_null" NOT NULL,
                status character varying(20) CONSTRAINT "condition_Status_not_null" NOT NULL,
                onset_on date,
                resolved_on date,
                notes text,
                source_document_id uuid,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_condition_status CHECK ((status IN ('Active', 'Chronic', 'Resolved')))
            );

            CREATE TABLE pets.extraction_candidate (
                id uuid CONSTRAINT "extraction_candidate_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "extraction_candidate_PetId_not_null" NOT NULL,
                source_document_id uuid CONSTRAINT "extraction_candidate_SourceDocumentId_not_null" NOT NULL,
                kind character varying(20) CONSTRAINT "extraction_candidate_Kind_not_null" NOT NULL,
                candidate_key character varying(64) CONSTRAINT "extraction_candidate_CandidateKey_not_null" NOT NULL,
                page integer CONSTRAINT "extraction_candidate_Page_not_null" NOT NULL,
                sequence integer CONSTRAINT "extraction_candidate_Sequence_not_null" NOT NULL,
                excerpt character varying(600) CONSTRAINT "extraction_candidate_Excerpt_not_null" NOT NULL,
                proposed_json jsonb CONSTRAINT "extraction_candidate_ProposedJson_not_null" NOT NULL,
                reviewed_json jsonb,
                flags_json jsonb CONSTRAINT "extraction_candidate_FlagsJson_not_null" NOT NULL,
                status character varying(20) CONSTRAINT "extraction_candidate_Status_not_null" NOT NULL,
                record_id uuid,
                matched_record_id uuid,
                created_at timestamp with time zone CONSTRAINT "extraction_candidate_ExtractedAt_not_null" NOT NULL,
                decided_at timestamp with time zone,
                decided_by character varying(300),
                decision_note character varying(500),
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_extraction_candidate_kind CHECK ((kind IN ('visit', 'vaccination', 'medication', 'condition', 'measurement'))),
                CONSTRAINT ck_extraction_candidate_status CHECK ((status IN ('Pending', 'Approved', 'Rejected', 'Duplicate')))
            );

            CREATE TABLE pets.measurement (
                id uuid CONSTRAINT "measurement_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "measurement_PetId_not_null" NOT NULL,
                kind character varying(100) CONSTRAINT "measurement_Kind_not_null" NOT NULL,
                value numeric(14,4) CONSTRAINT "measurement_Value_not_null" NOT NULL,
                unit character varying(30),
                observed_on date CONSTRAINT "measurement_ObservedOn_not_null" NOT NULL,
                reference_range text,
                code character varying(50),
                visit_id uuid,
                source_document_id uuid,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE pets.medication (
                id uuid CONSTRAINT "medication_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "medication_PetId_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "medication_Name_not_null" NOT NULL,
                dose text,
                route text,
                frequency text,
                started_on date,
                ended_on date,
                reason text,
                source_document_id uuid,
                next_due_on date,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE pets.pet (
                subject_id uuid CONSTRAINT "pet_SubjectId_not_null" NOT NULL,
                species character varying(50) CONSTRAINT "pet_Species_not_null" NOT NULL,
                species_code character varying(50),
                breed character varying(100),
                breed_code character varying(50),
                reproductive_status character varying(20),
                sex character varying(30),
                color character varying(100),
                birth_date date,
                birth_date_approximate boolean CONSTRAINT "pet_BirthDateApproximate_not_null" NOT NULL,
                acquired_on date,
                status character varying(20) DEFAULT 'Active'::character varying CONSTRAINT "pet_Status_not_null" NOT NULL,
                status_date date,
                microchip character varying(50),
                notes text,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_pet_status CHECK ((status IN ('Active', 'Deceased', 'Missing')))
            );

            CREATE TABLE pets.pet_alias (
                id uuid CONSTRAINT "pet_alias_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "pet_alias_PetId_not_null" NOT NULL,
                alias character varying(200) CONSTRAINT "pet_alias_Alias_not_null" NOT NULL,
                alias_key text GENERATED ALWAYS AS (lower((alias)::text)) STORED CONSTRAINT "pet_alias_AliasKey_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE pets.vaccination (
                id uuid CONSTRAINT "vaccination_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "vaccination_PetId_not_null" NOT NULL,
                vaccine character varying(200) CONSTRAINT "vaccination_Vaccine_not_null" NOT NULL,
                administered_on date CONSTRAINT "vaccination_AdministeredOn_not_null" NOT NULL,
                next_due_on date,
                lot_number text,
                manufacturer text,
                visit_id uuid,
                source_document_id uuid,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE pets.visit (
                id uuid CONSTRAINT "visit_Id_not_null" NOT NULL,
                pet_id uuid CONSTRAINT "visit_PetId_not_null" NOT NULL,
                date date CONSTRAINT "visit_Date_not_null" NOT NULL,
                clinic character varying(200),
                veterinarian character varying(200),
                reason text,
                summary text,
                cost numeric(10,2),
                source_document_id uuid,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            ALTER TABLE ONLY pets.pet
                ADD CONSTRAINT "PK_pet" PRIMARY KEY (subject_id);

            ALTER TABLE ONLY pets.condition
                ADD CONSTRAINT "PK_condition" PRIMARY KEY (id);

            ALTER TABLE ONLY pets.medication
                ADD CONSTRAINT "PK_medication" PRIMARY KEY (id);

            ALTER TABLE ONLY pets.visit
                ADD CONSTRAINT "PK_visit" PRIMARY KEY (id);

            ALTER TABLE ONLY pets.measurement
                ADD CONSTRAINT "PK_measurement" PRIMARY KEY (id);

            ALTER TABLE ONLY pets.vaccination
                ADD CONSTRAINT "PK_vaccination" PRIMARY KEY (id);

            CREATE INDEX "IX_condition_pet_id" ON pets.condition USING btree (pet_id);

            CREATE INDEX "IX_condition_source_document_id" ON pets.condition USING btree (source_document_id);

            CREATE INDEX "IX_measurement_pet_id_kind_observed_on" ON pets.measurement USING btree (pet_id, kind, observed_on);

            CREATE INDEX "IX_measurement_source_document_id" ON pets.measurement USING btree (source_document_id);

            CREATE INDEX "IX_measurement_visit_id" ON pets.measurement USING btree (visit_id);

            CREATE INDEX "IX_medication_source_document_id" ON pets.medication USING btree (source_document_id);

            CREATE INDEX "IX_pet_status" ON pets.pet USING btree (status);

            CREATE INDEX "IX_vaccination_pet_id_administered_on" ON pets.vaccination USING btree (pet_id, administered_on);

            CREATE INDEX "IX_vaccination_source_document_id" ON pets.vaccination USING btree (source_document_id);

            CREATE INDEX "IX_vaccination_visit_id" ON pets.vaccination USING btree (visit_id);

            CREATE INDEX "IX_visit_pet_id_date" ON pets.visit USING btree (pet_id, date);

            CREATE INDEX "IX_visit_source_document_id" ON pets.visit USING btree (source_document_id);

            ALTER TABLE ONLY pets.pet_alias
                ADD CONSTRAINT "PK_pet_alias" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_pet_alias_alias_key" ON pets.pet_alias USING btree (alias_key);

            CREATE INDEX "IX_pet_alias_pet_id" ON pets.pet_alias USING btree (pet_id);

            ALTER TABLE ONLY pets.change_log
                ADD CONSTRAINT "PK_change_log" PRIMARY KEY (id);

            CREATE INDEX "IX_change_log_created_at" ON pets.change_log USING btree (created_at);

            CREATE INDEX "IX_medication_pet_id_next_due_on" ON pets.medication USING btree (pet_id, next_due_on);

            ALTER TABLE ONLY pets.extraction_candidate
                ADD CONSTRAINT "PK_extraction_candidate" PRIMARY KEY (id);

            CREATE INDEX "IX_extraction_candidate_pet_id_status" ON pets.extraction_candidate USING btree (pet_id, status);

            CREATE INDEX "IX_extraction_candidate_record_id" ON pets.extraction_candidate USING btree (record_id);

            CREATE UNIQUE INDEX "IX_extraction_candidate_source_document_id_pet_id_candidate_key" ON pets.extraction_candidate USING btree (source_document_id, pet_id, candidate_key);

            ALTER TABLE ONLY pets.clinic
                ADD CONSTRAINT "PK_clinic" PRIMARY KEY (id);

            ALTER TABLE ONLY pets.care_share
                ADD CONSTRAINT "PK_care_share" PRIMARY KEY (id);

            CREATE INDEX "IX_care_share_created_by" ON pets.care_share USING btree (created_by);

            CREATE UNIQUE INDEX "IX_care_share_credential_hash" ON pets.care_share USING btree (credential_hash);

            CREATE UNIQUE INDEX "IX_clinic_name_key" ON pets.clinic USING btree (name_key);

            CREATE TRIGGER change_log_no_truncate BEFORE TRUNCATE ON pets.change_log FOR EACH STATEMENT EXECUTE FUNCTION pets.reject_change_log_mutation();

            CREATE TRIGGER change_log_no_update_or_delete BEFORE DELETE OR UPDATE ON pets.change_log FOR EACH ROW EXECUTE FUNCTION pets.reject_change_log_mutation();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.care_share FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.condition FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.extraction_candidate FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.measurement FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.medication FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.pet FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.pet_alias FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.vaccination FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON pets.visit FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            ALTER TABLE ONLY pets.pet
                ADD CONSTRAINT "FK_pet_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY pets.condition
                ADD CONSTRAINT "FK_condition_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.condition
                ADD CONSTRAINT "FK_condition_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.medication
                ADD CONSTRAINT "FK_medication_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.medication
                ADD CONSTRAINT "FK_medication_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.visit
                ADD CONSTRAINT "FK_visit_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.visit
                ADD CONSTRAINT "FK_visit_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.measurement
                ADD CONSTRAINT "FK_measurement_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.measurement
                ADD CONSTRAINT "FK_measurement_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.measurement
                ADD CONSTRAINT "FK_measurement_visit_visit_id" FOREIGN KEY (visit_id) REFERENCES pets.visit(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.vaccination
                ADD CONSTRAINT "FK_vaccination_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.vaccination
                ADD CONSTRAINT "FK_vaccination_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.vaccination
                ADD CONSTRAINT "FK_vaccination_visit_visit_id" FOREIGN KEY (visit_id) REFERENCES pets.visit(id) ON DELETE SET NULL;

            ALTER TABLE ONLY pets.pet_alias
                ADD CONSTRAINT "FK_pet_alias_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.extraction_candidate
                ADD CONSTRAINT "FK_extraction_candidate_pet_pet_id" FOREIGN KEY (pet_id) REFERENCES pets.pet(subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY pets.extraction_candidate
                ADD CONSTRAINT "FK_extraction_candidate_source_document_source_document_id" FOREIGN KEY (source_document_id) REFERENCES core.source_document(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY pets.care_share
                ADD CONSTRAINT "FK_care_share_data_subject_created_by" FOREIGN KEY (created_by) REFERENCES core.data_subject(id) ON DELETE RESTRICT;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialPets cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
