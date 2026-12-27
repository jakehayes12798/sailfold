-- Removes leftover test pets, test people and test providers from the household database (issue #323).
--
-- Run inside a transaction that the caller finishes: scripts/cleanup-test-data.ps1 wraps this file in
-- BEGIN ... ROLLBACK for a dry run and BEGIN ... COMMIT to apply it. Nothing here commits.
--
-- Only machine-made names match, so a real pet, person or provider is never touched. Pets go first, then people
-- with everything recorded about them, then providers. Each one is removed in its own savepoint: one that is
-- still referenced (by an append-only audit record, by a record of someone who is kept) is kept and reported with
-- the reason. No audit protection is turned off, with one exception the caller has to ask for (ADR-0011): with
-- guardianeye.cleanup_monitor_events set to 'on' in this transaction, a test person's reminder monitor events are
-- removed with them. The delete trigger on core.monitor_event is disabled for the person removals only, then
-- restored and checked; anything that goes wrong on the way aborts the whole run.

CREATE TEMP TABLE cleanup_result (kind text, name text, outcome text, reason text) ON COMMIT DROP;
CREATE TEMP TABLE cleanup_count (subject_id uuid, name text, seq int, record text, total bigint) ON COMMIT DROP;

-- A port of ProviderNameMatcher.IsTestEntry (Sailfold.Lens.Health/Services/ProviderNameMatcher.cs), the one rule the
-- product uses to tell a machine-made provider from a real one. CleanupTestDataSqlTests checks that this function and the C#
-- rule agree, so the cleanup can never delete a provider the product treats as real (for example "Synthetic Health Partners").
CREATE FUNCTION pg_temp.is_test_provider(provider_name text, provider_kind text)
RETURNS boolean
LANGUAGE sql
IMMUTABLE
AS $function$
    SELECT lower(btrim(coalesce(provider_kind, ''))) = 'test'
        OR (
            btrim(coalesce(provider_kind, '')) = ''
            AND (
                btrim(provider_name) ~* '^((Epic|Provider|Prov)-[0-9a-f]{8}|(Provider|Prov)-[0-9a-f]{10}|CcdaProv-[0-9a-f]{8})$'
                OR btrim(provider_name) ~* '^Synthetic\y.*[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'
                OR btrim(provider_name) ~* '^Synthetic\y.*\y[0-9a-f]{32}$'
            )
        )
$function$;

-- The names the database tests give people: DbFixture.NewPerson's "<prefix>-<8 hex>" for every prefix a test has
-- passed, the household-people tests' New- and Renamed-, "Synthetic dependent <32 hex>" and a bare GUID. The match
-- is case-sensitive and whole-name. CleanupTestDataSqlTests fails when a test introduces a prefix missing here.
CREATE FUNCTION pg_temp.is_test_person(person_name text)
RETURNS boolean
LANGUAGE sql
IMMUTABLE
AS $function$
    SELECT person_name ~ ('^('
            || 'Acc|Adult|C|Cat|CcdaUnits|Child|ClaimBackfillResolution|ClaimConflictReplay|ClaimJsonEquality|'
            || 'ClaimLatestSourceAssertion|ClaimReactivation|ClaimSubject|ClaimValidation|Cleanup|Del|Drv|Due|Est|Former|Friend|'
            || 'Goal|Guardian|HealthClaimMetadata|Investor|Kid|Later|Log|LongReminderIdentity|New|Odo|Oth|Other|Own|Owner|P|Par|Parent|Reader|'
            || 'ReminderAuditGuardian|ReminderAuditOwner|ReminderOwner|ReminderUnknownId|ReminderValidation|'
            || 'ReminderViewer|Renamed|Rls|RlsFacts|Shared|Stranger|SyntheticChild|SyntheticConflictUser|'
            || 'SyntheticDefaultedHealth|SyntheticFinanceClaimSubject|SyntheticFirstGuardian|SyntheticGuardian|'
            || 'SyntheticHealthUser|SyntheticHistoricalClaimUser|SyntheticHistoricalCorrection|'
            || 'SyntheticHistoricalImmunizationCorrection|SyntheticInactiveFacts|SyntheticReportedChild|'
            || 'Str|Svc|SyntheticSecondGuardian|SyntheticSensitiveCorrectionGrantee|SyntheticSensitiveCorrectionOwner|'
            || 'SyntheticSensitiveUser|SyntheticStranger|SyntheticImport|SyntheticLab|SyntheticOrder|SyntheticOther|SyntheticOwner|'
            || 'SyntheticUnchangedCorrection|Usage|UsageChild|UsageGuardian|UsageHttp|UsageOther|UsageOwner|UsageQuery|'
            || 'UsageRevoked|UsageStranger|Viewer|Vin'
            || ')-[0-9a-f]{8}$')
        OR person_name ~ '^Synthetic dependent [0-9a-f]{32}$'
        OR person_name ~ '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'
$function$;

-- The names the tests give the pets this cleanup removes, and the exact name left by the live care share check (issue #62).
CREATE FUNCTION pg_temp.is_test_pet(pet_name text)
RETURNS boolean
LANGUAGE sql
IMMUTABLE
AS $function$
    SELECT pet_name ~ '^((Active|Inactive|Cat|Dog|Ferret|ClaimKinds|ClaimPet|Explicit-Breed|LifecyclePet|Mapped-Cat|Pet|Portal|ReminderPet|ReminderValidationPet|Rls)-[0-9a-f]{8,32}|Synthetic Pet [0-9a-f]{32}|Synthetic Pet Share)$'
$function$;

-- Whether the caller asked for test people's reminder monitor events to be removed too. Off unless set to 'on'.
CREATE FUNCTION pg_temp.include_monitor_history()
RETURNS boolean
LANGUAGE sql
STABLE
AS $function$
    SELECT coalesce(current_setting('guardianeye.cleanup_monitor_events', true), '') = 'on'
$function$;

-- Whether any reminder monitor event ties this person to something that is not their own test data: another
-- household, a session that is not theirs, an account that belongs to someone else, or another person's event that
-- uses their session or account. An account that no longer exists does not count: unlinking a sign-in removes it and
-- keeps the history.
CREATE FUNCTION pg_temp.has_foreign_monitor_link(person uuid)
RETURNS boolean
LANGUAGE sql
STABLE
AS $function$
    SELECT EXISTS (
        SELECT 1
        FROM core.monitor_event AS e
        JOIN core.data_subject AS d ON d."Id" = person
        WHERE (e."PersonId" = person AND (
                  e."HouseholdId" <> d."HouseholdId"
                  OR NOT EXISTS (
                      SELECT 1 FROM core.mobile_session AS s
                      WHERE s."Id" = e."SessionId" AND s."PersonId" = person AND s."HouseholdId" = e."HouseholdId"
                        AND (s."AccountId" IS NULL OR EXISTS (
                            SELECT 1 FROM core.person_account AS a
                            WHERE a."Id" = s."AccountId" AND a."PersonId" = person)))
                  OR EXISTS (SELECT 1 FROM core.person_account AS a
                             WHERE a."Id" = e."AccountId" AND a."PersonId" <> person)))
           OR (e."PersonId" <> person AND (
                  e."SessionId" IN (SELECT s."Id" FROM core.mobile_session AS s WHERE s."PersonId" = person)
                  OR e."AccountId" IN (SELECT a."Id" FROM core.person_account AS a WHERE a."PersonId" = person))))
$function$;

-- Why a test-named person must not be removed because of something of their own, or NULL. A sign-in, bank link,
-- health connection or mailbox counts as a test one only when it has the shape the tests give it.
CREATE FUNCTION pg_temp.own_blocker(person uuid)
RETURNS text
LANGUAGE sql
STABLE
AS $function$
    SELECT CASE
        WHEN EXISTS (SELECT 1 FROM core.person_account AS a
                     WHERE a."PersonId" = person AND NOT starts_with(a."Login", 'https://test.example/|'))
            THEN 'has a sign-in identity that no test created'
        WHEN EXISTS (SELECT 1 FROM finance.plaid_item AS i
                     WHERE i."SubjectId" = person
                       AND i."ItemId" !~ '^(item-[0-9a-f]{10}|synthetic-rls-item-[0-9a-f]{32}|synthetic-denied-item)$')
            THEN 'has a bank link that no test created'
        WHEN EXISTS (SELECT 1 FROM health.health_connection AS c
                     WHERE c."SubjectId" = person
                       AND coalesce(substring(lower(btrim(c."FhirBase")) FROM '^https?://([^/:?#]+)'), '')
                           !~ '(^|\.)(example\.(com|net|org)|test|example|invalid)$')
            THEN 'has a health system connection to a real address'
        WHEN EXISTS (SELECT 1 FROM core.connected_mailbox AS m
                     WHERE m."OwnerPersonId" = person AND m."Alias" !~ '^m-[0-9a-f]{12}$')
            THEN 'has a connected mailbox that no test created'
        WHEN NOT pg_temp.include_monitor_history()
             AND EXISTS (SELECT 1 FROM core.monitor_event AS e WHERE e."PersonId" = person)
            THEN 'has append-only reminder monitor events, which are kept unless -IncludeMonitorHistory is given'
        WHEN pg_temp.include_monitor_history() AND pg_temp.has_foreign_monitor_link(person)
            THEN 'has reminder monitor events linked to data that is not this test person''s'
    END
$function$;

-- Everyone whose records must survive: every subject that is not machine-named, and every machine-named person with
-- a blocker of their own.
CREATE TEMP TABLE cleanup_real ON COMMIT DROP AS
SELECT d."Id" AS id
FROM core.data_subject AS d
WHERE NOT coalesce(
    CASE d."Kind"
        WHEN 'Person' THEN pg_temp.is_test_person(d."DisplayName") AND pg_temp.own_blocker(d."Id") IS NULL
        -- Besides the pets removed below, the subjects tests save without a pet profile are not anyone real either.
        ELSE pg_temp.is_test_pet(d."DisplayName")
            OR d."DisplayName" ~ '^((CascadePet|RenamedCat)-[0-9a-f]{32}|Synthetic (household|receipt|push) pet [0-9a-f]{8})$'
    END, false);

-- Whether this person and someone who is kept are on the same vehicle. PL/pgSQL, so a database without the vehicles
-- migrations can still create it.
CREATE FUNCTION pg_temp.shares_kept_vehicle(person uuid)
RETURNS boolean
LANGUAGE plpgsql
STABLE
AS $function$
BEGIN
    IF to_regclass('vehicles.vehicle') IS NULL THEN
        RETURN false;
    END IF;
    RETURN EXISTS (
        SELECT 1
        FROM vehicles.vehicle AS v
        JOIN (
            SELECT "Id" AS vehicle_id, "OwnerPersonId" AS person_id FROM vehicles.vehicle
            UNION ALL SELECT "VehicleId", "PersonId" FROM vehicles.vehicle_driver
            UNION ALL SELECT "VehicleId", "RecordedByPersonId" FROM vehicles.odometer_reading
            UNION ALL SELECT "VehicleId", "RecordedByPersonId" FROM vehicles.service_record
            UNION ALL SELECT "VehicleId", "RecordedByPersonId" FROM vehicles.renewal
        ) AS mine ON mine.vehicle_id = v."Id" AND mine.person_id = person
        JOIN (
            SELECT "Id" AS vehicle_id, "OwnerPersonId" AS person_id FROM vehicles.vehicle
            UNION ALL SELECT "VehicleId", "PersonId" FROM vehicles.vehicle_driver
            UNION ALL SELECT "VehicleId", "RecordedByPersonId" FROM vehicles.odometer_reading
            UNION ALL SELECT "VehicleId", "RecordedByPersonId" FROM vehicles.service_record
            UNION ALL SELECT "VehicleId", "RecordedByPersonId" FROM vehicles.renewal
        ) AS theirs ON theirs.vehicle_id = v."Id" AND theirs.person_id IN (SELECT id FROM cleanup_real));
END
$function$;

-- Why removing this person would take something from a record of someone who is kept, or NULL.
CREATE FUNCTION pg_temp.shared_blocker(person uuid)
RETURNS text
LANGUAGE sql
STABLE
AS $function$
    SELECT CASE
        WHEN EXISTS (SELECT 1 FROM core.access_grant AS g
                     WHERE (g."SubjectId" = person AND g."GranteeId" IN (SELECT id FROM cleanup_real))
                        OR (g."GranteeId" = person AND g."SubjectId" IN (SELECT id FROM cleanup_real)))
            THEN 'shares a sharing grant with a person or pet that is kept'
        WHEN EXISTS (SELECT 1 FROM core.guardianship AS g
                     WHERE (g."GuardianId" = person AND g."ChildId" IN (SELECT id FROM cleanup_real))
                        OR (g."ChildId" = person AND g."GuardianId" IN (SELECT id FROM cleanup_real)))
            THEN 'is in a guardianship with a person who is kept'
        WHEN EXISTS (SELECT 1 FROM core.fact_claim AS f
                     WHERE f."ActorSubjectId" = person AND f."SubjectId" IN (SELECT id FROM cleanup_real))
          OR EXISTS (SELECT 1 FROM core.fact_conflict AS f
                     WHERE f."ResolvedBy" = person AND f."SubjectId" IN (SELECT id FROM cleanup_real))
          OR EXISTS (SELECT 1 FROM health.resource AS r
                     WHERE r."ReporterId" = person AND r."SubjectId" IN (SELECT id FROM cleanup_real))
            THEN 'reported or resolved a record of a person who is kept'
        WHEN EXISTS (SELECT 1 FROM pets.care_share AS s
                     WHERE s."CreatedBy" = person AND s."PetIds" && ARRAY(SELECT id FROM cleanup_real))
            THEN 'created a care share for a pet that is kept'
        WHEN EXISTS (
            SELECT 1
            FROM core.source_document AS d
            JOIN (
                SELECT "PetId", "SourceDocumentId" FROM pets.condition
                UNION ALL SELECT "PetId", "SourceDocumentId" FROM pets.medication
                UNION ALL SELECT "PetId", "SourceDocumentId" FROM pets.visit
                UNION ALL SELECT "PetId", "SourceDocumentId" FROM pets.measurement
                UNION ALL SELECT "PetId", "SourceDocumentId" FROM pets.vaccination
                UNION ALL SELECT "PetId", "SourceDocumentId" FROM pets.extraction_candidate
            ) AS used ON used."SourceDocumentId" = d."Id"
            WHERE d."SubjectId" = person AND used."PetId" IN (SELECT id FROM cleanup_real))
            THEN 'holds a document that a kept pet''s record uses'
        WHEN pg_temp.shares_kept_vehicle(person)
            THEN 'shares a vehicle with a person who is kept'
    END
$function$;

-- Why removing this person would take something from the goals of someone who is kept, or NULL. PL/pgSQL, so that a
-- database without the goals migration is not asked about tables it does not have.
CREATE FUNCTION pg_temp.goal_blocker(person uuid)
RETURNS text
LANGUAGE plpgsql
STABLE
AS $function$
BEGIN
    IF to_regclass('core.goal_share') IS NULL THEN
        RETURN NULL;
    END IF;
    IF EXISTS (SELECT 1 FROM core.goal_share AS s
               JOIN core.goal AS g ON g."Id" = s."GoalId"
               WHERE (g."OwnerPersonId" = person AND s."GranteePersonId" IN (SELECT id FROM cleanup_real))
                  OR (g."OwnerPersonId" IN (SELECT id FROM cleanup_real)
                      AND person IN (s."GranteePersonId", s."CreatedBy", s."RevokedBy"))) THEN
        RETURN 'is in a goal share with a person who is kept';
    END IF;
    RETURN NULL;
END
$function$;

-- Why removing this person would take smart home history from the household or from someone who is kept, or NULL. A
-- history row keeps the audience it was captured with (NULL is the whole household), so an entity that is now the test
-- person's can still hold other people's history, and the entity cannot go without it. PL/pgSQL, so that a database
-- without the smart home migration is not asked about tables it does not have.
CREATE FUNCTION pg_temp.smart_home_blocker(person uuid)
RETURNS text
LANGUAGE plpgsql
STABLE
AS $function$
BEGIN
    IF to_regclass('smarthome.state_change') IS NULL THEN
        RETURN NULL;
    END IF;
    IF EXISTS (SELECT 1 FROM smarthome.entity AS e
               JOIN smarthome.state_change AS c ON c."EntityId" = e."Id"
               WHERE e."SubjectId" = person
                 AND (c."SubjectId" IS NULL OR c."SubjectId" IN (SELECT id FROM cleanup_real))) THEN
        RETURN 'has a smart home entity with history that the household or a person who is kept can see';
    END IF;
    RETURN NULL;
END
$function$;

-- Every table that holds a person's records, children before parents. $1 is the person. Audit and change-log tables
-- are append-only and are deliberately absent: their rows stay. The one exception is core.monitor_event, added
-- first and only when the caller asked for it.
CREATE TEMP TABLE cleanup_step (seq int GENERATED ALWAYS AS IDENTITY, record text, target text, condition text) ON COMMIT DROP;
INSERT INTO cleanup_step (record, target, condition)
SELECT 'reminder monitor events', 'core.monitor_event', '"PersonId" = $1'
WHERE pg_temp.include_monitor_history();
INSERT INTO cleanup_step (record, target, condition) VALUES
    ('push deliveries', 'core.push_delivery', '"PersonId" = $1'),
    ('host alert deliveries', 'core.host_alert_delivery', '"PersonId" = $1'),
    ('activity read receipts', 'core.activity_read_receipt', '"PersonId" = $1'),
    ('notification preferences', 'core.activity_notification_preference', '"PersonId" = $1'),
    ('activity snoozes', 'core.activity_snooze', '"PersonId" = $1'),
    ('push registrations', 'core.push_registration', '"PersonId" = $1'),
    ('action proposals', 'core.confirmed_action_proposal', '"PersonId" = $1'),
    ('mobile sessions', 'core.mobile_session', '"PersonId" = $1'),
    ('call transcripts', 'core.call_recording_transcript', '"RecordingId" IN (SELECT "Id" FROM core.call_recording WHERE "SubjectId" = $1)'),
    ('call recordings', 'core.call_recording', '"SubjectId" = $1'),
    ('attached photos', 'core.attachment', '"SubjectId" = $1'),
    ('health records', 'health.resource', '"SubjectId" = $1'),
    ('health connections', 'health.health_connection', '"SubjectId" = $1'),
    ('health import runs', 'health.ingest_run', '"SubjectId" = $1'),
    ('health deletion records', 'health.data_deletion', '"SubjectId" = $1'),
    ('fact conflicts', 'core.fact_conflict', '"SubjectId" = $1'),
    ('fact claims', 'core.fact_claim', '"SubjectId" = $1'),
    ('liability observations', 'finance.liability_observation', '"SubjectId" = $1'),
    ('liabilities', 'finance.liability', '"SubjectId" = $1'),
    ('credit reports', 'finance.credit_report', '"SubjectId" = $1'),
    ('recurring charge decisions', 'finance.recurring_decision', '"SubjectId" = $1'),
    ('bank transactions', 'finance.finance_transaction', '"SubjectId" = $1'),
    ('bank import runs', 'finance.ingest_run', '"SubjectId" = $1'),
    ('investment holdings', 'finance.investment_holding', '"SubjectId" = $1'),
    ('bank accounts', 'finance.account', '"SubjectId" = $1'),
    ('bank links', 'finance.plaid_item', '"SubjectId" = $1'),
    ('app usage by app', 'wellness.usage_app', '"SubjectId" = $1'),
    ('app usage days', 'wellness.usage_day', '"SubjectId" = $1'),
    ('usage devices', 'wellness.usage_device', '"SubjectId" = $1'),
    ('reminders', 'core.care_reminder', '"SubjectId" = $1'),
    ('odometer readings', 'vehicles.odometer_reading', '"RecordedByPersonId" = $1 OR "VehicleId" IN (SELECT "Id" FROM vehicles.vehicle WHERE "OwnerPersonId" = $1)'),
    ('vehicle service records', 'vehicles.service_record', '"RecordedByPersonId" = $1 OR "VehicleId" IN (SELECT "Id" FROM vehicles.vehicle WHERE "OwnerPersonId" = $1)'),
    ('vehicle renewals', 'vehicles.renewal', '"RecordedByPersonId" = $1 OR "VehicleId" IN (SELECT "Id" FROM vehicles.vehicle WHERE "OwnerPersonId" = $1)'),
    ('vehicle drivers', 'vehicles.vehicle_driver', '"PersonId" = $1 OR "VehicleId" IN (SELECT "Id" FROM vehicles.vehicle WHERE "OwnerPersonId" = $1)'),
    ('vehicles', 'vehicles.vehicle', '"OwnerPersonId" = $1'),
    ('mailboxes', 'core.connected_mailbox', '"OwnerPersonId" = $1'),
    ('watch list entries', 'core.watch_list_entry', '"AddedByPersonId" = $1'),
    -- Its history is append-only, so a person whose commitment has history is kept and reported.
    ('commitments', 'core.commitment', '"OwnerPersonId" = $1'),
    ('weather locations', 'core.named_location', '"OwnerPersonId" = $1'),
    ('care shares', 'pets.care_share', '"CreatedBy" = $1'),
    ('goal shares', 'core.goal_share', '"GranteePersonId" = $1 OR "GoalId" IN (SELECT "Id" FROM core.goal WHERE "OwnerPersonId" = $1)'),
    ('goal check-ins', 'core.goal_check_in', '"GoalId" IN (SELECT "Id" FROM core.goal WHERE "OwnerPersonId" = $1)'),
    ('goal pauses', 'core.goal_pause', '"GoalId" IN (SELECT "Id" FROM core.goal WHERE "OwnerPersonId" = $1)'),
    ('goals', 'core.goal', '"OwnerPersonId" = $1'),
    ('smart home history', 'smarthome.state_change', '"SubjectId" = $1'),
    ('smart home entities', 'smarthome.entity', '"SubjectId" = $1'),
    ('sharing grants', 'core.access_grant', '"SubjectId" = $1 OR "GranteeId" = $1'),
    ('guardianships', 'core.guardianship', '"GuardianId" = $1 OR "ChildId" = $1'),
    ('pet profiles', 'pets.pet', '"SubjectId" = $1'),
    ('documents', 'core.source_document', '"SubjectId" = $1'),
    ('test sign-ins', 'core.person_account', '"PersonId" = $1'),
    ('person', 'core.data_subject', '"Id" = $1');

DO $cleanup$
DECLARE
    subject_row record;
    provider_row record;
    person_row record;
    step_row record;
    blocker text;
    deleted bigint;
    progressed boolean;
    record_count bigint;
    connection_count bigint;
    run_count bigint;
    lifted boolean := false;
    trigger_modes text;
    failed_history text;
BEGIN
    FOR subject_row IN
        SELECT d."Id" AS id, d."DisplayName" AS name
        FROM core.data_subject AS d
        JOIN pets.pet AS p ON p."SubjectId" = d."Id"
        -- A person who also has a pet profile (the row-level-security test makes one) is handled with the people.
        WHERE pg_temp.is_test_pet(d."DisplayName") AND d."Kind" <> 'Person'
        ORDER BY d."DisplayName"
    LOOP
        BEGIN
            DELETE FROM core.fact_conflict WHERE "SubjectId" = subject_row.id;
            DELETE FROM core.fact_claim WHERE "SubjectId" = subject_row.id;
            DELETE FROM core.care_reminder WHERE "SubjectId" = subject_row.id;
            DELETE FROM core.access_grant WHERE "SubjectId" = subject_row.id OR "GranteeId" = subject_row.id;
            DELETE FROM core.attachment WHERE "SubjectId" = subject_row.id;
            DELETE FROM pets.pet WHERE "SubjectId" = subject_row.id;
            DELETE FROM core.source_document WHERE "SubjectId" = subject_row.id;
            DELETE FROM core.data_subject WHERE "Id" = subject_row.id;
            INSERT INTO cleanup_result VALUES ('pet', subject_row.name, 'removed', NULL);
        EXCEPTION WHEN OTHERS THEN
            INSERT INTO cleanup_result VALUES ('pet', subject_row.name, 'kept', SQLERRM);
        END;
    END LOOP;

    CREATE TEMP TABLE cleanup_person ON COMMIT DROP AS
    SELECT d."Id" AS id, d."DisplayName" AS name, false AS removed, NULL::text AS reason, false AS failed
    FROM core.data_subject AS d
    WHERE d."Kind" = 'Person' AND pg_temp.is_test_person(d."DisplayName");

    -- Lift the delete protection (ADR-0011) only when asked and only when someone qualifies. The change is part of
    -- this transaction: no other session sees it, and a rollback undoes it.
    IF pg_temp.include_monitor_history() THEN
        SELECT string_agg(t.tgname || '=' || t.tgenabled::text, ',' ORDER BY t.tgname) INTO trigger_modes
        FROM pg_trigger AS t
        WHERE t.tgrelid = 'core.monitor_event'::regclass
          AND t.tgname IN ('monitor_event_no_update_or_delete', 'monitor_event_no_truncate');
        IF coalesce(trigger_modes, '') !~ '^monitor_event_no_truncate=[OA],monitor_event_no_update_or_delete=[OA]$' THEN
            RAISE EXCEPTION 'The append-only triggers on core.monitor_event are not both present and enabled (found: %), so the cleanup will not touch them. Nothing was changed. Next step: restore the triggers from the ReminderMonitor migration, then run this again.',
                coalesce(trigger_modes, 'none');
        END IF;
        IF EXISTS (SELECT 1 FROM cleanup_person AS p
                   WHERE pg_temp.own_blocker(p.id) IS NULL
                     AND EXISTS (SELECT 1 FROM core.monitor_event AS e WHERE e."PersonId" = p.id)) THEN
            ALTER TABLE core.monitor_event DISABLE TRIGGER monitor_event_no_update_or_delete;
            lifted := true;
        END IF;
    END IF;

    -- Test people refer to each other (a guardian reported a child's record), so keep passing over those still left
    -- until a pass removes nobody.
    LOOP
        progressed := false;
        FOR person_row IN SELECT id, name FROM cleanup_person WHERE NOT removed ORDER BY name, id LOOP
            blocker := coalesce(pg_temp.own_blocker(person_row.id), pg_temp.shared_blocker(person_row.id),
                                pg_temp.goal_blocker(person_row.id), pg_temp.smart_home_blocker(person_row.id));
            IF blocker IS NOT NULL THEN
                UPDATE cleanup_person SET reason = blocker, failed = false WHERE id = person_row.id;
                CONTINUE;
            END IF;
            BEGIN
                -- A table whose migration this database has not applied yet holds nothing to remove.
                FOR step_row IN SELECT seq, record, target, condition FROM cleanup_step
                                WHERE to_regclass(target) IS NOT NULL ORDER BY seq LOOP
                    EXECUTE format('DELETE FROM %s WHERE %s', step_row.target, step_row.condition) USING person_row.id;
                    GET DIAGNOSTICS deleted = ROW_COUNT;
                    IF deleted > 0 AND step_row.record <> 'person' THEN
                        INSERT INTO cleanup_count VALUES (person_row.id, person_row.name, step_row.seq, step_row.record, deleted);
                    END IF;
                END LOOP;
                UPDATE cleanup_person SET removed = true WHERE id = person_row.id;
                progressed := true;
            EXCEPTION WHEN OTHERS THEN
                UPDATE cleanup_person SET reason = SQLERRM, failed = true WHERE id = person_row.id;
            END;
        END LOOP;
        EXIT WHEN NOT progressed;
    END LOOP;

    IF lifted THEN
        -- With the protection lifted there is no partial result: a person with history who could not be removed
        -- aborts everything.
        SELECT string_agg(p.name || ': ' || p.reason, '; ' ORDER BY p.name) INTO failed_history
        FROM cleanup_person AS p
        WHERE NOT p.removed AND p.failed
          AND EXISTS (SELECT 1 FROM core.monitor_event AS e WHERE e."PersonId" = p.id);
        IF failed_history IS NOT NULL THEN
            RAISE EXCEPTION 'Removing a test person with reminder monitor events failed, so the whole cleanup was aborted and nothing was changed. %. Next step: fix the cause above, or run without -IncludeMonitorHistory.',
                failed_history;
        END IF;

        IF trigger_modes LIKE '%monitor_event_no_update_or_delete=A' THEN
            ALTER TABLE core.monitor_event ENABLE ALWAYS TRIGGER monitor_event_no_update_or_delete;
        ELSE
            ALTER TABLE core.monitor_event ENABLE TRIGGER monitor_event_no_update_or_delete;
        END IF;
        IF trigger_modes IS DISTINCT FROM (
            SELECT string_agg(t.tgname || '=' || t.tgenabled::text, ',' ORDER BY t.tgname)
            FROM pg_trigger AS t
            WHERE t.tgrelid = 'core.monitor_event'::regclass
              AND t.tgname IN ('monitor_event_no_update_or_delete', 'monitor_event_no_truncate')) THEN
            RAISE EXCEPTION 'The append-only triggers on core.monitor_event did not return to their original state (%), so the whole cleanup was aborted and nothing was changed. Next step: report this as a defect in scripts/sql/cleanup-test-data.sql.',
                trigger_modes;
        END IF;
    END IF;

    INSERT INTO cleanup_result
    SELECT 'person', name, CASE WHEN removed THEN 'removed' ELSE 'kept' END, CASE WHEN NOT removed THEN reason END
    FROM cleanup_person;

    FOR provider_row IN
        SELECT pr."Id" AS id, pr."Name" AS name
        FROM health.provider AS pr
        WHERE pg_temp.is_test_provider(pr."Name", pr."Kind")
          OR (
              pr."Kind" IS NULL
              AND right(pr."Name", 9) ~ '^-[0-9a-f]{8}$'
              AND EXISTS (
                  SELECT 1
                  FROM health.provider AS base
                  WHERE base."Id" <> pr."Id"
                    AND base."Name" = left(pr."Name", length(pr."Name") - 9)
              )
          )
        ORDER BY pr."Name"
    LOOP
        SELECT count(*) INTO record_count FROM health.resource WHERE "ProviderId" = provider_row.id;
        SELECT count(*) INTO connection_count FROM health.health_connection WHERE "ProviderId" = provider_row.id;
        SELECT count(*) INTO run_count FROM health.ingest_run WHERE "ProviderId" = provider_row.id;
        IF record_count + connection_count + run_count > 0 THEN
            INSERT INTO cleanup_result VALUES ('provider', provider_row.name, 'kept', format(
                'still used by %s health records, %s health connections and %s import runs of people or pets this cleanup keeps',
                record_count, connection_count, run_count));
            CONTINUE;
        END IF;
        BEGIN
            DELETE FROM health.provider WHERE "Id" = provider_row.id;
            INSERT INTO cleanup_result VALUES ('provider', provider_row.name, 'removed', NULL);
        EXCEPTION WHEN OTHERS THEN
            INSERT INTO cleanup_result VALUES ('provider', provider_row.name, 'kept', SQLERRM);
        END;
    END LOOP;
END
$cleanup$;

SELECT kind, outcome, count(*) AS total
FROM cleanup_result
GROUP BY kind, outcome
ORDER BY kind, outcome;

SELECT kind, name
FROM cleanup_result
WHERE outcome = 'removed' AND kind <> 'person'
ORDER BY kind, name;

-- Each removed person with what goes with them.
SELECT p.name AS person,
       coalesce(string_agg(c.record || ': ' || c.total, ', ' ORDER BY c.seq), 'no other records') AS records_removed
FROM cleanup_person AS p
LEFT JOIN cleanup_count AS c ON c.subject_id = p.id
WHERE p.removed
GROUP BY p.id, p.name
ORDER BY p.name;

SELECT kind, name, reason
FROM cleanup_result
WHERE outcome = 'kept'
ORDER BY kind, name;

-- The protection on the reminder monitor history, as this run leaves it.
SELECT tgname AS monitor_event_trigger, CASE WHEN tgenabled IN ('O', 'A') THEN 'enabled' ELSE 'NOT ENABLED' END AS state
FROM pg_trigger
WHERE tgrelid = 'core.monitor_event'::regclass AND NOT tgisinternal
ORDER BY tgname;
