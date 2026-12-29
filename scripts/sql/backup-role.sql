-- The read-only role the backup uses (Issue #389). Run as a PostgreSQL superuser, connected to the Sailfold database; safe to re-run.
-- No table has row-level security (ADR-0025), so the role needs no BYPASSRLS, and a re-run takes it away from a role an
-- earlier release made. Run this only once the database is migrated. The password is set separately, never in this file.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'sailfold_backup') THEN
        CREATE ROLE sailfold_backup;
    END IF;
END $$;
ALTER ROLE sailfold_backup LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
GRANT pg_read_all_data TO sailfold_backup;
ALTER ROLE sailfold_backup SET default_transaction_read_only = on;
-- Limit the log maintenance functions to the roles granted them. A restore without privileges needs this set again.
DO $$ BEGIN
    IF to_regprocedure('core.prune_old_records(text)') IS NOT NULL THEN
        REVOKE ALL ON FUNCTION core.prune_old_records(text) FROM PUBLIC;
    END IF;
    IF to_regprocedure('health.blank_deleted_person_log_content(uuid)') IS NOT NULL THEN
        REVOKE ALL ON FUNCTION health.blank_deleted_person_log_content(uuid) FROM PUBLIC;
    END IF;
END $$;
