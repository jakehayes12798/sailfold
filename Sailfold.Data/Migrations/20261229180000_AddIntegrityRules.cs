using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>The integrity rules of the shared and platform schemas: names unique whatever their case, person-only owners, matching copied subjects, known status and kind values, and no overlapping ranges.</summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE UNIQUE INDEX ux_data_subject_kind_name ON core.data_subject (kind, lower(btrim(display_name)));
            CREATE UNIQUE INDEX ux_location_owner_name ON weather.location (owner_person_id, lower(btrim(name)));
            CREATE UNIQUE INDEX ux_location_shared_name ON weather.location (lower(btrim(name))) WHERE is_shared;
            CREATE UNIQUE INDEX ux_mailbox_owner_alias ON mail.mailbox (owner_person_id, lower(btrim(alias)));
            CREATE UNIQUE INDEX ux_mailbox_shared_alias ON mail.mailbox (lower(btrim(alias))) WHERE is_shared;
            CREATE FUNCTION core.require_person_owner() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF EXISTS (SELECT 1 FROM core.data_subject s WHERE s.id = NEW.owner_person_id AND s.kind <> 'Person') THEN
                    RAISE EXCEPTION '%.% needs a person as its owner', TG_TABLE_SCHEMA, TG_TABLE_NAME
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'owner_is_person';
                END IF;
                RETURN NEW;
            END;
            $$;
            -- Without this, changing a subject's kind would leave a pet owning what only a person may own.
            CREATE FUNCTION core.keep_subject_kind() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.kind IS DISTINCT FROM OLD.kind THEN
                    RAISE EXCEPTION 'The kind of a data subject cannot change'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'data_subject_kind_is_fixed';
                END IF;
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER data_subject_kind_is_fixed BEFORE UPDATE OF kind ON core.data_subject
                FOR EACH ROW EXECUTE FUNCTION core.keep_subject_kind();
            CREATE TRIGGER goal_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON goals.goal
                FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();
            CREATE TRIGGER commitment_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON commitments.commitment
                FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();
            CREATE TRIGGER mailbox_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON mail.mailbox
                FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();
            CREATE TRIGGER location_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON weather.location
                FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();
            ALTER TABLE core.fact_claim ADD CONSTRAINT ux_fact_claim_id_subject UNIQUE (id, subject_id);
            ALTER TABLE core.fact_claim ADD CONSTRAINT fk_fact_claim_superseded_subject
                FOREIGN KEY (supersedes_id, subject_id) REFERENCES core.fact_claim (id, subject_id);
            ALTER TABLE core.fact_conflict ADD CONSTRAINT fk_fact_conflict_existing_subject
                FOREIGN KEY (existing_claim_id, subject_id) REFERENCES core.fact_claim (id, subject_id);
            ALTER TABLE core.fact_conflict ADD CONSTRAINT fk_fact_conflict_incoming_subject
                FOREIGN KEY (incoming_claim_id, subject_id) REFERENCES core.fact_claim (id, subject_id);
            ALTER TABLE core.fact_conflict ADD CONSTRAINT fk_fact_conflict_resolved_subject
                FOREIGN KEY (resolved_claim_id, subject_id) REFERENCES core.fact_claim (id, subject_id);
            ALTER TABLE core.data_subject ADD CONSTRAINT ck_data_subject_kind CHECK (kind IN ('Person', 'Pet', 'Household'));
            ALTER TABLE core.care_reminder ADD CONSTRAINT ck_care_reminder_status CHECK (status IN ('active', 'completed', 'dismissed'));
            ALTER TABLE core.care_reminder ADD CONSTRAINT ck_care_reminder_item_kind CHECK (item_kind IN ('vaccination', 'medication', 'lab-order', 'stale-sync', 'share-expiring'));
            ALTER TABLE core.attachment ADD CONSTRAINT ck_attachment_record_kind CHECK (record_kind IN ('call_recording', 'profile', 'health_record', 'pet', 'visit', 'vaccination', 'medication', 'condition', 'measurement'));
            ALTER TABLE core.fact_claim ADD CONSTRAINT ck_fact_claim_source_kind CHECK (source_kind IN ('portal', 'document', 'user'));
            ALTER TABLE core.fact_claim ADD CONSTRAINT ck_fact_claim_claim_status CHECK (claim_status IN ('active', 'stopped', 'superseded'));
            ALTER TABLE commitments.commitment ADD CONSTRAINT ck_commitment_status CHECK (status IN ('open', 'done', 'cancelled'));
            ALTER TABLE media.watch_list_entry ADD CONSTRAINT ck_watch_list_entry_kind CHECK (kind IN ('movie', 'show'));
            ALTER TABLE mobile.confirmed_action_proposal ADD CONSTRAINT ck_confirmed_action_proposal_outcome CHECK (outcome IN ('applied', 'denied', 'expired', 'resource-changed', 'provider-failed', 'disconnect-pending', 'cleanup-pending', 'sync-running'));
            CREATE EXTENSION IF NOT EXISTS btree_gist;
            -- A range that ends before it starts holds no day (a pause resumed before it began), so it is left out.
            ALTER TABLE core.guardianship ADD CONSTRAINT ex_guardianship_overlap
                EXCLUDE USING gist (guardian_id WITH =, child_id WITH =, daterange(starts_on, ends_on, '[]') WITH &&)
                WHERE (ends_on IS NULL OR ends_on >= starts_on);
            ALTER TABLE goals.pause ADD CONSTRAINT ex_pause_overlap
                EXCLUDE USING gist (goal_id WITH =, daterange(starts_on, ends_on, '[]') WITH &&)
                WHERE (ends_on IS NULL OR ends_on >= starts_on);
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE goals.pause DROP CONSTRAINT ex_pause_overlap;
            ALTER TABLE core.guardianship DROP CONSTRAINT ex_guardianship_overlap;
            ALTER TABLE mobile.confirmed_action_proposal DROP CONSTRAINT ck_confirmed_action_proposal_outcome;
            ALTER TABLE media.watch_list_entry DROP CONSTRAINT ck_watch_list_entry_kind;
            ALTER TABLE commitments.commitment DROP CONSTRAINT ck_commitment_status;
            ALTER TABLE core.fact_claim DROP CONSTRAINT ck_fact_claim_claim_status;
            ALTER TABLE core.fact_claim DROP CONSTRAINT ck_fact_claim_source_kind;
            ALTER TABLE core.attachment DROP CONSTRAINT ck_attachment_record_kind;
            ALTER TABLE core.care_reminder DROP CONSTRAINT ck_care_reminder_item_kind;
            ALTER TABLE core.care_reminder DROP CONSTRAINT ck_care_reminder_status;
            ALTER TABLE core.data_subject DROP CONSTRAINT ck_data_subject_kind;
            ALTER TABLE core.fact_conflict DROP CONSTRAINT fk_fact_conflict_resolved_subject;
            ALTER TABLE core.fact_conflict DROP CONSTRAINT fk_fact_conflict_incoming_subject;
            ALTER TABLE core.fact_conflict DROP CONSTRAINT fk_fact_conflict_existing_subject;
            ALTER TABLE core.fact_claim DROP CONSTRAINT fk_fact_claim_superseded_subject;
            ALTER TABLE core.fact_claim DROP CONSTRAINT ux_fact_claim_id_subject;
            DROP TRIGGER location_owner_is_person ON weather.location;
            DROP TRIGGER mailbox_owner_is_person ON mail.mailbox;
            DROP TRIGGER commitment_owner_is_person ON commitments.commitment;
            DROP TRIGGER goal_owner_is_person ON goals.goal;
            DROP TRIGGER data_subject_kind_is_fixed ON core.data_subject;
            DROP FUNCTION core.keep_subject_kind();
            DROP FUNCTION core.require_person_owner();
            DROP INDEX mail.ux_mailbox_shared_alias;
            DROP INDEX mail.ux_mailbox_owner_alias;
            DROP INDEX weather.ux_location_shared_name;
            DROP INDEX weather.ux_location_owner_name;
            DROP INDEX core.ux_data_subject_kind_name;
            """);
}
