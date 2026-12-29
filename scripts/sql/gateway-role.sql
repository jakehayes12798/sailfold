-- Least-privilege grants for the installed gateway's PostgreSQL role (Issue #146). Used by scripts/install-gateway-service.ps1 and
-- scripts/linux/install-gateway-service.ps1, which replace __ROLE__, __PASSWORD__ and __DB__. Run as a PostgreSQL superuser; safe to re-run.
DO $$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '__ROLE__') THEN
    CREATE ROLE __ROLE__ LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
  END IF;
END $$;
ALTER ROLE __ROLE__ LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '__PASSWORD__';
GRANT CONNECT ON DATABASE "__DB__" TO __ROLE__;
GRANT USAGE ON SCHEMA core, goals, commitments, calls, notifications, mobile, integrations, mail, media, weather, pets, health, finance,
    smarthome, vehicles, wellness TO __ROLE__;
DO $$ DECLARE t record; BEGIN
  FOR t IN SELECT schemaname, tablename FROM pg_tables WHERE schemaname IN ('core', 'goals', 'commitments', 'calls', 'notifications', 'mobile', 'integrations', 'mail', 'media',
      'weather', 'pets', 'health', 'finance', 'smarthome', 'vehicles', 'wellness') LOOP
    EXECUTE format('REVOKE ALL ON %I.%I FROM __ROLE__', t.schemaname, t.tablename);
    IF t.tablename LIKE '\_\_ef\_migrations%' THEN
      EXECUTE format('GRANT SELECT ON %I.%I TO __ROLE__', t.schemaname, t.tablename);
      CONTINUE;
    END IF;
    -- The append-only logs, matched by schema and table, so a same-named table in another schema is not treated as one.
    IF t.schemaname || '.' || t.tablename IN ('core.access_log', 'core.attachment_audit', 'calls.audit',
        'commitments.event', 'core.grant_event', 'mobile.monitor_event', 'finance.change_log', 'health.change_log', 'pets.change_log') THEN
      EXECUTE format('GRANT SELECT, INSERT ON %I.%I TO __ROLE__', t.schemaname, t.tablename);
    -- Who the household's people are, how they sign in and who their guardians are is set only from the host CLI.
    ELSIF t.schemaname || '.' || t.tablename IN ('core.guardianship', 'core.household', 'core.person_account') THEN
      EXECUTE format('GRANT SELECT ON %I.%I TO __ROLE__', t.schemaname, t.tablename);
    ELSE
      EXECUTE format('GRANT SELECT, INSERT, UPDATE ON %I.%I TO __ROLE__', t.schemaname, t.tablename);
    END IF;
  END LOOP;
END $$;
-- Bill history is read-only for the gateway: list_bill_history reads it, and only the host's Bills Lens writes it. The schema
-- exists only once the gateway or the Bills Lens has run --migrate, so this is skipped until then.
DO $$ DECLARE t record; BEGIN
  IF EXISTS (SELECT FROM pg_namespace WHERE nspname = 'bills') THEN
    GRANT USAGE ON SCHEMA bills TO __ROLE__;
    FOR t IN SELECT schemaname, tablename FROM pg_tables WHERE schemaname = 'bills' LOOP
      EXECUTE format('REVOKE ALL ON %I.%I FROM __ROLE__', t.schemaname, t.tablename);
      EXECUTE format('GRANT SELECT ON %I.%I TO __ROLE__', t.schemaname, t.tablename);
    END LOOP;
  END IF;
END $$;
-- The gateway locks a sign-in link while it changes that member's reminder monitor (SELECT ... FOR UPDATE), which needs UPDATE
-- on one column. The timestamp changes neither who signs in nor who they are.
GRANT UPDATE (updated_at) ON core.person_account TO __ROLE__;
GRANT DELETE ON pets.pet_alias TO __ROLE__;
GRANT DELETE ON finance.credit_report TO __ROLE__;
GRANT DELETE ON finance.liability TO __ROLE__;
GRANT DELETE ON vehicles.vehicle_driver TO __ROLE__;
GRANT DELETE ON calls.recording TO __ROLE__;
-- Removing an attached photo (ADR-0012).
GRANT DELETE ON core.attachment TO __ROLE__;
GRANT DELETE ON mail.mailbox TO __ROLE__;
GRANT DELETE ON media.watch_list_entry TO __ROLE__;
GRANT DELETE ON weather.location TO __ROLE__;
GRANT DELETE ON notifications.push_registration TO __ROLE__;
GRANT DELETE ON notifications.push_delivery TO __ROLE__;
-- Releasing a host alert's claim when the provider could not take it.
GRANT DELETE ON notifications.host_alert_delivery TO __ROLE__;
-- Deleting one phone's app usage (ADR-0021).
GRANT DELETE ON wellness.usage_day, wellness.usage_app TO __ROLE__;
-- Only the roles granted below run these two. A restore without privileges needs this set again.
REVOKE ALL ON FUNCTION core.prune_old_records(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION health.blank_deleted_person_log_content(uuid) FROM PUBLIC;
-- Removing old operational records (ADR-0024); the function is the only way the append-only logs lose rows.
GRANT EXECUTE ON FUNCTION core.prune_old_records(text) TO __ROLE__;
-- Deleting a person's Health Lens data (ADR-0011).
GRANT DELETE ON health.resource, health.ingest_run, health.connection, health.provider TO __ROLE__;
GRANT DELETE ON core.source_document, core.care_reminder, core.fact_claim, core.fact_conflict, core.access_grant TO __ROLE__;
GRANT EXECUTE ON FUNCTION health.blank_deleted_person_log_content(uuid) TO __ROLE__;
