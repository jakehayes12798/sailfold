-- The read-only role the backup uses (Issue #389). Run as a PostgreSQL superuser; safe to re-run.
-- No table has row-level security (ADR-0024), so the role needs no BYPASSRLS, and a re-run takes it away from a role an
-- earlier release made. Run this only once the database is migrated. The password is set separately, never in this file.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'guardianeye_backup') THEN
        CREATE ROLE guardianeye_backup;
    END IF;
END $$;
ALTER ROLE guardianeye_backup LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
GRANT pg_read_all_data TO guardianeye_backup;
ALTER ROLE guardianeye_backup SET default_transaction_read_only = on;
