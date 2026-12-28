using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Health.Migrations;

/// <summary>Renames the <c>health</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
public partial class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(
            name: "health_connection",
            schema: "health",
            newName: "connection",
            newSchema: "health");

        migrationBuilder.RenameColumn(
            name: "Version",
            schema: "health",
            table: "resource",
            newName: "version");

        migrationBuilder.RenameColumn(
            name: "Sensitivity",
            schema: "health",
            table: "resource",
            newName: "sensitivity");

        migrationBuilder.RenameColumn(
            name: "Resource",
            schema: "health",
            table: "resource",
            newName: "resource");

        migrationBuilder.RenameColumn(
            name: "Display",
            schema: "health",
            table: "resource",
            newName: "display");

        migrationBuilder.RenameColumn(
            name: "Code",
            schema: "health",
            table: "resource",
            newName: "code");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "health",
            table: "resource",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SupersededAt",
            schema: "health",
            table: "resource",
            newName: "superseded_at");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "health",
            table: "resource",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SourceType",
            schema: "health",
            table: "resource",
            newName: "source_type");

        migrationBuilder.RenameColumn(
            name: "SourceRecordId",
            schema: "health",
            table: "resource",
            newName: "source_record_id");

        migrationBuilder.RenameColumn(
            name: "SourceKind",
            schema: "health",
            table: "resource",
            newName: "source_kind");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "health",
            table: "resource",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "ResourceType",
            schema: "health",
            table: "resource",
            newName: "resource_type");

        migrationBuilder.RenameColumn(
            name: "ReporterId",
            schema: "health",
            table: "resource",
            newName: "reporter_id");

        migrationBuilder.RenameColumn(
            name: "ProviderId",
            schema: "health",
            table: "resource",
            newName: "provider_id");

        migrationBuilder.RenameColumn(
            name: "MappingVersion",
            schema: "health",
            table: "resource",
            newName: "mapping_version");

        migrationBuilder.RenameColumn(
            name: "IsCurrent",
            schema: "health",
            table: "resource",
            newName: "is_current");

        migrationBuilder.RenameColumn(
            name: "IngestedAt",
            schema: "health",
            table: "resource",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "IngestRunId",
            schema: "health",
            table: "resource",
            newName: "ingest_run_id");

        migrationBuilder.RenameColumn(
            name: "FhirId",
            schema: "health",
            table: "resource",
            newName: "fhir_id");

        migrationBuilder.RenameColumn(
            name: "FactClaimId",
            schema: "health",
            table: "resource",
            newName: "fact_claim_id");

        migrationBuilder.RenameColumn(
            name: "EffectiveAt",
            schema: "health",
            table: "resource",
            newName: "effective_at");

        migrationBuilder.RenameColumn(
            name: "ContentHash",
            schema: "health",
            table: "resource",
            newName: "content_hash");

        migrationBuilder.RenameColumn(
            name: "CodeSystem",
            schema: "health",
            table: "resource",
            newName: "code_system");

        migrationBuilder.RenameColumn(
            name: "ClaimStatus",
            schema: "health",
            table: "resource",
            newName: "claim_status");

        migrationBuilder.RenameColumn(
            name: "AssertedAt",
            schema: "health",
            table: "resource",
            newName: "asserted_at");

        migrationBuilder.RenameIndex(
            name: "ix_health_resource_subject_source_asserted",
            schema: "health",
            table: "resource",
            newName: "IX_resource_subject_id_source_kind_asserted_at");

        migrationBuilder.RenameIndex(
            name: "IX_resource_SubjectId_ResourceType_EffectiveAt",
            schema: "health",
            table: "resource",
            newName: "IX_resource_subject_id_resource_type_effective_at");

        migrationBuilder.RenameIndex(
            name: "IX_resource_SubjectId_ProviderId_FhirId_Version",
            schema: "health",
            table: "resource",
            newName: "IX_resource_subject_id_provider_id_fhir_id_version");

        migrationBuilder.RenameIndex(
            name: "IX_resource_SubjectId_ContentHash",
            schema: "health",
            table: "resource",
            newName: "IX_resource_subject_id_content_hash");

        migrationBuilder.RenameIndex(
            name: "IX_resource_SourceDocumentId",
            schema: "health",
            table: "resource",
            newName: "IX_resource_source_document_id");

        // The column was added by hand, so the index the model has always described was never built.
        migrationBuilder.CreateIndex(name: "IX_resource_reporter_id", schema: "health", table: "resource", column: "reporter_id");

        migrationBuilder.RenameIndex(
            name: "IX_resource_ProviderId",
            schema: "health",
            table: "resource",
            newName: "IX_resource_provider_id");

        migrationBuilder.RenameIndex(
            name: "IX_resource_IngestRunId",
            schema: "health",
            table: "resource",
            newName: "IX_resource_ingest_run_id");

        migrationBuilder.RenameIndex(
            name: "ix_health_resource_fact_claim",
            schema: "health",
            table: "resource",
            newName: "IX_resource_fact_claim_id");

        migrationBuilder.RenameColumn(
            name: "Notes",
            schema: "health",
            table: "provider",
            newName: "notes");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "health",
            table: "provider",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "health",
            table: "provider",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "health",
            table: "provider",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "DefaultSensitivity",
            schema: "health",
            table: "provider",
            newName: "default_sensitivity");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "health",
            table: "provider",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_provider_Name",
            schema: "health",
            table: "provider",
            newName: "IX_provider_name");

        migrationBuilder.RenameColumn(
            name: "Warnings",
            schema: "health",
            table: "ingest_run",
            newName: "warnings");

        migrationBuilder.RenameColumn(
            name: "Updated",
            schema: "health",
            table: "ingest_run",
            newName: "updated");

        migrationBuilder.RenameColumn(
            name: "Unsupported",
            schema: "health",
            table: "ingest_run",
            newName: "unsupported");

        migrationBuilder.RenameColumn(
            name: "Skipped",
            schema: "health",
            table: "ingest_run",
            newName: "skipped");

        migrationBuilder.RenameColumn(
            name: "Outcome",
            schema: "health",
            table: "ingest_run",
            newName: "outcome");

        migrationBuilder.RenameColumn(
            name: "Added",
            schema: "health",
            table: "ingest_run",
            newName: "added");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "health",
            table: "ingest_run",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "health",
            table: "ingest_run",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "health",
            table: "ingest_run",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "StartedAt",
            schema: "health",
            table: "ingest_run",
            newName: "started_at");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "health",
            table: "ingest_run",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "ProviderId",
            schema: "health",
            table: "ingest_run",
            newName: "provider_id");

        migrationBuilder.RenameColumn(
            name: "MapperVersion",
            schema: "health",
            table: "ingest_run",
            newName: "mapper_version");

        migrationBuilder.RenameColumn(
            name: "FinishedAt",
            schema: "health",
            table: "ingest_run",
            newName: "finished_at");

        migrationBuilder.RenameIndex(
            name: "IX_ingest_run_SubjectId_StartedAt",
            schema: "health",
            table: "ingest_run",
            newName: "IX_ingest_run_subject_id_started_at");

        migrationBuilder.RenameColumn(
            name: "Pending",
            schema: "health",
            table: "data_deletion",
            newName: "pending");

        migrationBuilder.RenameColumn(
            name: "Counts",
            schema: "health",
            table: "data_deletion",
            newName: "counts");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "health",
            table: "data_deletion",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "health",
            table: "data_deletion",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RequestedBy",
            schema: "health",
            table: "data_deletion",
            newName: "requested_by");

        migrationBuilder.RenameColumn(
            name: "CompletedAt",
            schema: "health",
            table: "data_deletion",
            newName: "completed_at");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "health",
            table: "data_deletion",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_data_deletion_SubjectId",
            schema: "health",
            table: "data_deletion",
            newName: "IX_data_deletion_subject_id");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "health",
            table: "change_log",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "health",
            table: "change_log",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Before",
            schema: "health",
            table: "change_log",
            newName: "before");

        migrationBuilder.RenameColumn(
            name: "After",
            schema: "health",
            table: "change_log",
            newName: "after");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "health",
            table: "change_log",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "health",
            table: "change_log",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "health",
            table: "change_log",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "health",
            table: "change_log",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "health",
            table: "change_log",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "RecordId",
            schema: "health",
            table: "change_log",
            newName: "record_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "health",
            table: "change_log",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_change_log_At",
            schema: "health",
            table: "change_log",
            newName: "IX_change_log_created_at");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "health",
            table: "connection",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "health",
            table: "connection",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TrustedAuthorizationHost",
            schema: "health",
            table: "connection",
            newName: "trusted_authorization_host");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "health",
            table: "connection",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RefreshTokenSecretId",
            schema: "health",
            table: "connection",
            newName: "refresh_token_secret_id");

        migrationBuilder.RenameColumn(
            name: "PublicClient",
            schema: "health",
            table: "connection",
            newName: "public_client");

        migrationBuilder.RenameColumn(
            name: "ProviderId",
            schema: "health",
            table: "connection",
            newName: "provider_id");

        migrationBuilder.RenameColumn(
            name: "PatientFhirId",
            schema: "health",
            table: "connection",
            newName: "patient_fhir_id");

        migrationBuilder.RenameColumn(
            name: "LastSyncedAt",
            schema: "health",
            table: "connection",
            newName: "last_synced_at");

        migrationBuilder.RenameColumn(
            name: "LastError",
            schema: "health",
            table: "connection",
            newName: "last_error");

        migrationBuilder.RenameColumn(
            name: "FhirBase",
            schema: "health",
            table: "connection",
            newName: "fhir_base");

        migrationBuilder.RenameColumn(
            name: "ConnectedAt",
            schema: "health",
            table: "connection",
            newName: "connected_at");

        migrationBuilder.RenameColumn(
            name: "ClientSecretId",
            schema: "health",
            table: "connection",
            newName: "client_secret_id");

        migrationBuilder.RenameColumn(
            name: "ClientId",
            schema: "health",
            table: "connection",
            newName: "client_id");

        migrationBuilder.RenameIndex(
            name: "IX_health_connection_SubjectId_ProviderId",
            schema: "health",
            table: "connection",
            newName: "IX_connection_subject_id_provider_id");

        migrationBuilder.RenameIndex(
            name: "IX_health_connection_ProviderId",
            schema: "health",
            table: "connection",
            newName: "IX_connection_provider_id");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "health",
            table: "resource",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "health",
            table: "provider",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "health",
            table: "ingest_run",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "health",
            table: "ingest_run",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "health",
            table: "data_deletion",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "health",
            table: "connection",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "health",
            table: "connection",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        // Renaming keeps each constraint and index in place; PostgreSQL rewrites index predicates, checks and generated columns itself.
        NamingMigration.RenameConstraint(migrationBuilder, "health.connection", "FK_health_connection_data_subject_SubjectId", "FK_connection_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.connection", "FK_health_connection_provider_ProviderId", "FK_connection_provider_provider_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.ingest_run", "FK_ingest_run_data_subject_SubjectId", "FK_ingest_run_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.resource", "resource_ReporterId_fkey", "FK_resource_data_subject_reporter_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.resource", "FK_resource_data_subject_SubjectId", "FK_resource_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.resource", "FK_resource_ingest_run_IngestRunId", "FK_resource_ingest_run_ingest_run_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.resource", "FK_resource_provider_ProviderId", "FK_resource_provider_provider_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.resource", "FK_resource_source_document_SourceDocumentId", "FK_resource_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "health.connection", "PK_health_connection", "PK_connection");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "health.connection", "connected_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "health.ingest_run", "started_at");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "health.connection",
            "health.data_deletion",
            "health.ingest_run",
            "health.provider",
            "health.resource");
        After(migrationBuilder);
    }

    // A rename does not rewrite the body of a function, so the ones that name a renamed column are replaced.
    private static void After(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION health.reject_change_log_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' AND current_setting('guardianeye.log_blanking', true) = 'on' THEN
                    IF NEW.before IS NULL AND NEW.after IS NULL
                        AND (to_jsonb(NEW) - 'before' - 'after') = (to_jsonb(OLD) - 'before' - 'after') THEN
                        RETURN NEW;
                    END IF;
                END IF;
                RAISE EXCEPTION 'health.change_log is append-only; % is not permitted', TG_OP;
            END;
            $$;

            CREATE OR REPLACE FUNCTION health.guard_grant_event_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' AND current_setting('guardianeye.log_blanking', true) = 'on' THEN
                    IF NEW.note IS NULL AND (to_jsonb(NEW) - 'note') = (to_jsonb(OLD) - 'note') THEN
                        RETURN NEW;
                    END IF;
                END IF;
                RAISE EXCEPTION 'core.grant_event is append-only; % is not permitted', TG_OP;
            END;
            $$;

            CREATE OR REPLACE FUNCTION health.blank_deleted_person_log_content(person uuid)
            RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
            DECLARE
                entries integer;
                notes integer;
            BEGIN
                IF person IS NULL THEN
                    RAISE EXCEPTION 'blank_deleted_person_log_content needs a person id';
                END IF;
                PERFORM set_config('guardianeye.log_blanking', 'on', true);
                UPDATE health.change_log SET before = NULL, after = NULL
                    WHERE subject_id = person AND kind <> 'health_data'
                    AND (before IS NOT NULL OR after IS NOT NULL);
                GET DIAGNOSTICS entries = ROW_COUNT;
                UPDATE core.grant_event SET note = NULL
                    WHERE subject_id = person AND domain = 'health' AND note IS NOT NULL;
                GET DIAGNOSTICS notes = ROW_COUNT;
                PERFORM set_config('guardianeye.log_blanking', '', true);
                RETURN entries + notes;
            END;
            $$;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("HealthDbContext");
}
