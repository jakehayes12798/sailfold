using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>
/// The one database function that removes operational records past their retention period (ADR-0024). The access log and the
/// monitor events stay append-only otherwise: their triggers allow a delete only while the function has switched it on, and only
/// of a row older than the period.
/// </summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261228120000_AddRecordPruning")]
public sealed class AddRecordPruning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE FUNCTION core.log_retention_cutoff()
            RETURNS timestamptz LANGUAGE sql STABLE SET timezone = 'UTC' AS $$ SELECT pg_catalog.now() - interval '1 year' $$;

            CREATE FUNCTION core.guard_prunable_log_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'DELETE' AND current_setting('guardianeye.log_pruning', true) = 'on' THEN
                    IF OLD."At" < core.log_retention_cutoff() THEN
                        RETURN OLD;
                    END IF;
                END IF;
                RAISE EXCEPTION 'core.% is append-only; % is not permitted', TG_TABLE_NAME, TG_OP;
            END;
            $$;

            DROP TRIGGER access_log_no_update_or_delete ON core.access_log;
            CREATE TRIGGER access_log_no_update_or_delete BEFORE UPDATE OR DELETE ON core.access_log
            FOR EACH ROW EXECUTE FUNCTION core.guard_prunable_log_mutation();
            DROP TRIGGER monitor_event_no_update_or_delete ON core.monitor_event;
            CREATE TRIGGER monitor_event_no_update_or_delete BEFORE UPDATE OR DELETE ON core.monitor_event
            FOR EACH ROW EXECUTE FUNCTION core.guard_prunable_log_mutation();

            CREATE FUNCTION core.prune_old_records(target text)
            RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp SET timezone = 'UTC' AS $$
            DECLARE
                removed bigint;
                run_cutoff timestamptz := now() - interval '90 days';
            BEGIN
                IF target = 'finance.ingest_run' THEN
                    DELETE FROM finance.ingest_run r WHERE r."StartedAt" < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM finance.finance_transaction t WHERE t."IngestRunId" = r."Id");
                ELSIF target = 'health.ingest_run' THEN
                    -- The newest run of a stored document names its provider, which re-importing the document needs.
                    DELETE FROM health.ingest_run r WHERE r."StartedAt" < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM health.resource x WHERE x."IngestRunId" = r."Id")
                        AND r."Id" NOT IN (
                            SELECT DISTINCT ON (k."SourceDocumentId") k."Id" FROM health.ingest_run k
                            WHERE k."SourceDocumentId" IS NOT NULL AND k."ProviderId" IS NOT NULL
                            ORDER BY k."SourceDocumentId", k."StartedAt" DESC, k."Id");
                ELSIF target = 'smarthome.sync_run' THEN
                    DELETE FROM smarthome.sync_run r WHERE r."StartedAt" < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM smarthome.state_change s WHERE s."SyncRunId" = r."Id");
                ELSIF target = 'core.inbound_event' THEN
                    DELETE FROM core.inbound_event WHERE "ReceivedAt" < run_cutoff;
                ELSIF target = 'core.access_log' THEN
                    PERFORM set_config('guardianeye.log_pruning', 'on', true);
                    DELETE FROM core.access_log WHERE "At" < core.log_retention_cutoff();
                ELSIF target = 'core.monitor_event' THEN
                    PERFORM set_config('guardianeye.log_pruning', 'on', true);
                    -- The newest event of each account and person is their current consent, so it stays at any age.
                    DELETE FROM core.monitor_event e WHERE e."At" < core.log_retention_cutoff()
                        AND EXISTS (SELECT 1 FROM core.monitor_event newer WHERE newer."AccountId" = e."AccountId"
                            AND newer."PersonId" = e."PersonId" AND newer."Sequence" > e."Sequence");
                ELSE
                    RAISE EXCEPTION 'prune_old_records has no retention period for %', coalesce(target, '(null)');
                END IF;
                GET DIAGNOSTICS removed = ROW_COUNT;
                PERFORM set_config('guardianeye.log_pruning', '', true);
                RETURN removed;
            END;
            $$;

            REVOKE ALL ON FUNCTION core.prune_old_records(text) FROM PUBLIC;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP FUNCTION core.prune_old_records(text);
            DROP TRIGGER access_log_no_update_or_delete ON core.access_log;
            CREATE TRIGGER access_log_no_update_or_delete BEFORE UPDATE OR DELETE ON core.access_log
            FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();
            DROP TRIGGER monitor_event_no_update_or_delete ON core.monitor_event;
            CREATE TRIGGER monitor_event_no_update_or_delete BEFORE UPDATE OR DELETE ON core.monitor_event
            FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();
            DROP FUNCTION core.guard_prunable_log_mutation();
            DROP FUNCTION core.log_retention_cutoff();
            """
        );
}
