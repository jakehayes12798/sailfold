-- The read-only role the backup uses (Issue #389). Run as a PostgreSQL superuser; safe to re-run.
-- Every household table has forced row-level security (ADR-0002), so pg_dump needs a role with BYPASSRLS.
-- The application and gateway roles keep NOBYPASSRLS. The password is set separately, never in this file.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'guardianeye_backup') THEN
        CREATE ROLE guardianeye_backup;
    END IF;
END $$;
ALTER ROLE guardianeye_backup LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION BYPASSRLS;
GRANT pg_read_all_data TO guardianeye_backup;
ALTER ROLE guardianeye_backup SET default_transaction_read_only = on;
