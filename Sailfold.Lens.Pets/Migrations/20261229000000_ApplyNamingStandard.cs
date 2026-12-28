using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Pets.Migrations;

/// <summary>Renames the <c>pets</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
public partial class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "Veterinarian",
            schema: "pets",
            table: "visit",
            newName: "veterinarian");

        migrationBuilder.RenameColumn(
            name: "Summary",
            schema: "pets",
            table: "visit",
            newName: "summary");

        migrationBuilder.RenameColumn(
            name: "Reason",
            schema: "pets",
            table: "visit",
            newName: "reason");

        migrationBuilder.RenameColumn(
            name: "Date",
            schema: "pets",
            table: "visit",
            newName: "date");

        migrationBuilder.RenameColumn(
            name: "Cost",
            schema: "pets",
            table: "visit",
            newName: "cost");

        migrationBuilder.RenameColumn(
            name: "Clinic",
            schema: "pets",
            table: "visit",
            newName: "clinic");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "visit",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "pets",
            table: "visit",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "visit",
            newName: "pet_id");

        migrationBuilder.RenameIndex(
            name: "IX_visit_SourceDocumentId",
            schema: "pets",
            table: "visit",
            newName: "IX_visit_source_document_id");

        migrationBuilder.RenameIndex(
            name: "IX_visit_PetId_Date",
            schema: "pets",
            table: "visit",
            newName: "IX_visit_pet_id_date");

        migrationBuilder.RenameColumn(
            name: "Vaccine",
            schema: "pets",
            table: "vaccination",
            newName: "vaccine");

        migrationBuilder.RenameColumn(
            name: "Manufacturer",
            schema: "pets",
            table: "vaccination",
            newName: "manufacturer");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "vaccination",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "VisitId",
            schema: "pets",
            table: "vaccination",
            newName: "visit_id");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "pets",
            table: "vaccination",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "vaccination",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "NextDueOn",
            schema: "pets",
            table: "vaccination",
            newName: "next_due_on");

        migrationBuilder.RenameColumn(
            name: "LotNumber",
            schema: "pets",
            table: "vaccination",
            newName: "lot_number");

        migrationBuilder.RenameColumn(
            name: "AdministeredOn",
            schema: "pets",
            table: "vaccination",
            newName: "administered_on");

        migrationBuilder.RenameIndex(
            name: "IX_vaccination_VisitId",
            schema: "pets",
            table: "vaccination",
            newName: "IX_vaccination_visit_id");

        migrationBuilder.RenameIndex(
            name: "IX_vaccination_SourceDocumentId",
            schema: "pets",
            table: "vaccination",
            newName: "IX_vaccination_source_document_id");

        migrationBuilder.RenameIndex(
            name: "IX_vaccination_PetId_AdministeredOn",
            schema: "pets",
            table: "vaccination",
            newName: "IX_vaccination_pet_id_administered_on");

        migrationBuilder.RenameColumn(
            name: "Alias",
            schema: "pets",
            table: "pet_alias",
            newName: "alias");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "pet_alias",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "pet_alias",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "AliasKey",
            schema: "pets",
            table: "pet_alias",
            newName: "alias_key");

        migrationBuilder.RenameIndex(
            name: "IX_pet_alias_PetId",
            schema: "pets",
            table: "pet_alias",
            newName: "IX_pet_alias_pet_id");

        migrationBuilder.RenameIndex(
            name: "IX_pet_alias_AliasKey",
            schema: "pets",
            table: "pet_alias",
            newName: "IX_pet_alias_alias_key");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "pets",
            table: "pet",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Species",
            schema: "pets",
            table: "pet",
            newName: "species");

        migrationBuilder.RenameColumn(
            name: "Sex",
            schema: "pets",
            table: "pet",
            newName: "sex");

        migrationBuilder.RenameColumn(
            name: "Notes",
            schema: "pets",
            table: "pet",
            newName: "notes");

        migrationBuilder.RenameColumn(
            name: "Microchip",
            schema: "pets",
            table: "pet",
            newName: "microchip");

        migrationBuilder.RenameColumn(
            name: "Color",
            schema: "pets",
            table: "pet",
            newName: "color");

        migrationBuilder.RenameColumn(
            name: "Breed",
            schema: "pets",
            table: "pet",
            newName: "breed");

        migrationBuilder.RenameColumn(
            name: "StatusDate",
            schema: "pets",
            table: "pet",
            newName: "status_date");

        migrationBuilder.RenameColumn(
            name: "SpeciesCode",
            schema: "pets",
            table: "pet",
            newName: "species_code");

        migrationBuilder.RenameColumn(
            name: "ReproductiveStatus",
            schema: "pets",
            table: "pet",
            newName: "reproductive_status");

        migrationBuilder.RenameColumn(
            name: "BreedCode",
            schema: "pets",
            table: "pet",
            newName: "breed_code");

        migrationBuilder.RenameColumn(
            name: "BirthDateApproximate",
            schema: "pets",
            table: "pet",
            newName: "birth_date_approximate");

        migrationBuilder.RenameColumn(
            name: "BirthDate",
            schema: "pets",
            table: "pet",
            newName: "birth_date");

        migrationBuilder.RenameColumn(
            name: "AcquiredOn",
            schema: "pets",
            table: "pet",
            newName: "acquired_on");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "pets",
            table: "pet",
            newName: "subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_pet_Status",
            schema: "pets",
            table: "pet",
            newName: "IX_pet_status");

        migrationBuilder.RenameColumn(
            name: "Route",
            schema: "pets",
            table: "medication",
            newName: "route");

        migrationBuilder.RenameColumn(
            name: "Reason",
            schema: "pets",
            table: "medication",
            newName: "reason");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "pets",
            table: "medication",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Frequency",
            schema: "pets",
            table: "medication",
            newName: "frequency");

        migrationBuilder.RenameColumn(
            name: "Dose",
            schema: "pets",
            table: "medication",
            newName: "dose");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "medication",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "StartedOn",
            schema: "pets",
            table: "medication",
            newName: "started_on");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "pets",
            table: "medication",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "medication",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "NextDueOn",
            schema: "pets",
            table: "medication",
            newName: "next_due_on");

        migrationBuilder.RenameColumn(
            name: "EndedOn",
            schema: "pets",
            table: "medication",
            newName: "ended_on");

        migrationBuilder.RenameIndex(
            name: "IX_medication_SourceDocumentId",
            schema: "pets",
            table: "medication",
            newName: "IX_medication_source_document_id");

        migrationBuilder.RenameIndex(
            name: "IX_medication_PetId_NextDueOn",
            schema: "pets",
            table: "medication",
            newName: "IX_medication_pet_id_next_due_on");

        migrationBuilder.RenameColumn(
            name: "Value",
            schema: "pets",
            table: "measurement",
            newName: "value");

        migrationBuilder.RenameColumn(
            name: "Unit",
            schema: "pets",
            table: "measurement",
            newName: "unit");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "pets",
            table: "measurement",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Code",
            schema: "pets",
            table: "measurement",
            newName: "code");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "measurement",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "VisitId",
            schema: "pets",
            table: "measurement",
            newName: "visit_id");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "pets",
            table: "measurement",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "ReferenceRange",
            schema: "pets",
            table: "measurement",
            newName: "reference_range");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "measurement",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "ObservedOn",
            schema: "pets",
            table: "measurement",
            newName: "observed_on");

        migrationBuilder.RenameIndex(
            name: "IX_measurement_VisitId",
            schema: "pets",
            table: "measurement",
            newName: "IX_measurement_visit_id");

        migrationBuilder.RenameIndex(
            name: "IX_measurement_SourceDocumentId",
            schema: "pets",
            table: "measurement",
            newName: "IX_measurement_source_document_id");

        migrationBuilder.RenameIndex(
            name: "IX_measurement_PetId_Kind_ObservedOn",
            schema: "pets",
            table: "measurement",
            newName: "IX_measurement_pet_id_kind_observed_on");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "pets",
            table: "extraction_candidate",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Sequence",
            schema: "pets",
            table: "extraction_candidate",
            newName: "sequence");

        migrationBuilder.RenameColumn(
            name: "Page",
            schema: "pets",
            table: "extraction_candidate",
            newName: "page");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "pets",
            table: "extraction_candidate",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Excerpt",
            schema: "pets",
            table: "extraction_candidate",
            newName: "excerpt");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "extraction_candidate",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "pets",
            table: "extraction_candidate",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "ReviewedJson",
            schema: "pets",
            table: "extraction_candidate",
            newName: "reviewed_json");

        migrationBuilder.RenameColumn(
            name: "RecordId",
            schema: "pets",
            table: "extraction_candidate",
            newName: "record_id");

        migrationBuilder.RenameColumn(
            name: "ProposedJson",
            schema: "pets",
            table: "extraction_candidate",
            newName: "proposed_json");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "extraction_candidate",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "MatchedRecordId",
            schema: "pets",
            table: "extraction_candidate",
            newName: "matched_record_id");

        migrationBuilder.RenameColumn(
            name: "FlagsJson",
            schema: "pets",
            table: "extraction_candidate",
            newName: "flags_json");

        migrationBuilder.RenameColumn(
            name: "ExtractedAt",
            schema: "pets",
            table: "extraction_candidate",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "DecisionNote",
            schema: "pets",
            table: "extraction_candidate",
            newName: "decision_note");

        migrationBuilder.RenameColumn(
            name: "DecidedBy",
            schema: "pets",
            table: "extraction_candidate",
            newName: "decided_by");

        migrationBuilder.RenameColumn(
            name: "DecidedAt",
            schema: "pets",
            table: "extraction_candidate",
            newName: "decided_at");

        migrationBuilder.RenameColumn(
            name: "CandidateKey",
            schema: "pets",
            table: "extraction_candidate",
            newName: "candidate_key");

        migrationBuilder.RenameIndex(
            name: "IX_extraction_candidate_SourceDocumentId_PetId_CandidateKey",
            schema: "pets",
            table: "extraction_candidate",
            newName: "IX_extraction_candidate_source_document_id_pet_id_candidate_key");

        migrationBuilder.RenameIndex(
            name: "IX_extraction_candidate_RecordId",
            schema: "pets",
            table: "extraction_candidate",
            newName: "IX_extraction_candidate_record_id");

        migrationBuilder.RenameIndex(
            name: "IX_extraction_candidate_PetId_Status",
            schema: "pets",
            table: "extraction_candidate",
            newName: "IX_extraction_candidate_pet_id_status");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "pets",
            table: "condition",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Notes",
            schema: "pets",
            table: "condition",
            newName: "notes");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "pets",
            table: "condition",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "condition",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "pets",
            table: "condition",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "ResolvedOn",
            schema: "pets",
            table: "condition",
            newName: "resolved_on");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "condition",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "OnsetOn",
            schema: "pets",
            table: "condition",
            newName: "onset_on");

        migrationBuilder.RenameIndex(
            name: "IX_condition_SourceDocumentId",
            schema: "pets",
            table: "condition",
            newName: "IX_condition_source_document_id");

        migrationBuilder.RenameIndex(
            name: "IX_condition_PetId",
            schema: "pets",
            table: "condition",
            newName: "IX_condition_pet_id");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "pets",
            table: "clinic",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "clinic",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "UpdatedAt",
            schema: "pets",
            table: "clinic",
            newName: "updated_at");

        migrationBuilder.RenameColumn(
            name: "PortalKind",
            schema: "pets",
            table: "clinic",
            newName: "portal_kind");

        migrationBuilder.RenameColumn(
            name: "PortalAddress",
            schema: "pets",
            table: "clinic",
            newName: "portal_address");

        migrationBuilder.RenameColumn(
            name: "NameKey",
            schema: "pets",
            table: "clinic",
            newName: "name_key");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "pets",
            table: "clinic",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_clinic_NameKey",
            schema: "pets",
            table: "clinic",
            newName: "IX_clinic_name_key");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "pets",
            table: "change_log",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "pets",
            table: "change_log",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Before",
            schema: "pets",
            table: "change_log",
            newName: "before");

        migrationBuilder.RenameColumn(
            name: "After",
            schema: "pets",
            table: "change_log",
            newName: "after");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "pets",
            table: "change_log",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "pets",
            table: "change_log",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "change_log",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "pets",
            table: "change_log",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "RecordId",
            schema: "pets",
            table: "change_log",
            newName: "record_id");

        migrationBuilder.RenameColumn(
            name: "PetId",
            schema: "pets",
            table: "change_log",
            newName: "pet_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "pets",
            table: "change_log",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_change_log_At",
            schema: "pets",
            table: "change_log",
            newName: "IX_change_log_created_at");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "pets",
            table: "care_share",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "RevokedAt",
            schema: "pets",
            table: "care_share",
            newName: "revoked_at");

        migrationBuilder.RenameColumn(
            name: "PetIds",
            schema: "pets",
            table: "care_share",
            newName: "pet_ids");

        migrationBuilder.RenameColumn(
            name: "ExpiresAt",
            schema: "pets",
            table: "care_share",
            newName: "expires_at");

        migrationBuilder.RenameColumn(
            name: "CredentialHash",
            schema: "pets",
            table: "care_share",
            newName: "credential_hash");

        migrationBuilder.RenameColumn(
            name: "CreatedBy",
            schema: "pets",
            table: "care_share",
            newName: "created_by");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "pets",
            table: "care_share",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_care_share_CredentialHash",
            schema: "pets",
            table: "care_share",
            newName: "IX_care_share_credential_hash");

        migrationBuilder.RenameIndex(
            name: "IX_care_share_CreatedBy",
            schema: "pets",
            table: "care_share",
            newName: "IX_care_share_created_by");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "visit",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "visit",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "vaccination",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "vaccination",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "pet_alias",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "pet_alias",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "pet",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "pet",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "medication",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "medication",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "measurement",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "measurement",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "extraction_candidate",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "pets",
            table: "condition",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "condition",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "pets",
            table: "care_share",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        // Renaming keeps each constraint and index in place; PostgreSQL rewrites index predicates, checks and generated columns itself.
        NamingMigration.RenameConstraint(migrationBuilder, "pets.care_share", "FK_care_share_data_subject_CreatedBy", "FK_care_share_data_subject_created_by");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.condition", "FK_condition_pet_PetId", "FK_condition_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.condition", "FK_condition_source_document_SourceDocumentId", "FK_condition_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.extraction_candidate", "FK_extraction_candidate_pet_PetId", "FK_extraction_candidate_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.extraction_candidate", "FK_extraction_candidate_source_document_SourceDocumentId", "FK_extraction_candidate_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.measurement", "FK_measurement_pet_PetId", "FK_measurement_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.measurement", "FK_measurement_source_document_SourceDocumentId", "FK_measurement_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.measurement", "FK_measurement_visit_VisitId", "FK_measurement_visit_visit_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.medication", "FK_medication_pet_PetId", "FK_medication_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.medication", "FK_medication_source_document_SourceDocumentId", "FK_medication_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.pet", "FK_pet_data_subject_SubjectId", "FK_pet_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.pet_alias", "FK_pet_alias_pet_PetId", "FK_pet_alias_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.vaccination", "FK_vaccination_pet_PetId", "FK_vaccination_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.vaccination", "FK_vaccination_source_document_SourceDocumentId", "FK_vaccination_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.vaccination", "FK_vaccination_visit_VisitId", "FK_vaccination_visit_visit_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.visit", "FK_visit_pet_PetId", "FK_visit_pet_pet_id");
        NamingMigration.RenameConstraint(migrationBuilder, "pets.visit", "FK_visit_source_document_SourceDocumentId", "FK_visit_source_document_source_document_id");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "pets.care_share",
            "pets.condition",
            "pets.extraction_candidate",
            "pets.measurement",
            "pets.medication",
            "pets.pet",
            "pets.pet_alias",
            "pets.vaccination",
            "pets.visit");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("PetsDbContext");
}
