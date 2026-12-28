using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Renames the <c>core</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
public partial class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        Before(migrationBuilder);
        migrationBuilder.RenameColumn(
            name: "Year",
            schema: "core",
            table: "watch_list_entry",
            newName: "year");

        migrationBuilder.RenameColumn(
            name: "Title",
            schema: "core",
            table: "watch_list_entry",
            newName: "title");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "core",
            table: "watch_list_entry",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "watch_list_entry",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TitleKey",
            schema: "core",
            table: "watch_list_entry",
            newName: "title_key");

        migrationBuilder.RenameColumn(
            name: "AddedByPersonId",
            schema: "core",
            table: "watch_list_entry",
            newName: "added_by_person_id");

        migrationBuilder.RenameColumn(
            name: "AddedAt",
            schema: "core",
            table: "watch_list_entry",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_watch_list_entry_TitleKey_Kind_Year",
            schema: "core",
            table: "watch_list_entry",
            newName: "IX_watch_list_entry_title_key_kind_year");

        migrationBuilder.RenameIndex(
            name: "IX_watch_list_entry_AddedByPersonId",
            schema: "core",
            table: "watch_list_entry",
            newName: "IX_watch_list_entry_added_by_person_id");

        migrationBuilder.RenameColumn(
            name: "Sha256",
            schema: "core",
            table: "source_document",
            newName: "sha256");

        migrationBuilder.RenameColumn(
            name: "Notes",
            schema: "core",
            table: "source_document",
            newName: "notes");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "core",
            table: "source_document",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "source_document",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "source_document",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "StoragePath",
            schema: "core",
            table: "source_document",
            newName: "storage_path");

        migrationBuilder.RenameColumn(
            name: "SizeBytes",
            schema: "core",
            table: "source_document",
            newName: "size_bytes");

        migrationBuilder.RenameColumn(
            name: "ImportedAt",
            schema: "core",
            table: "source_document",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "FileName",
            schema: "core",
            table: "source_document",
            newName: "file_name");

        migrationBuilder.RenameColumn(
            name: "ContentType",
            schema: "core",
            table: "source_document",
            newName: "content_type");

        migrationBuilder.RenameIndex(
            name: "IX_source_document_Sha256",
            schema: "core",
            table: "source_document",
            newName: "IX_source_document_sha256");

        migrationBuilder.RenameIndex(
            name: "IX_source_document_SubjectId",
            schema: "core",
            table: "source_document",
            newName: "IX_source_document_subject_id");

        migrationBuilder.RenameColumn(
            name: "Login",
            schema: "core",
            table: "person_account",
            newName: "login");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "person_account",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "PersonId",
            schema: "core",
            table: "person_account",
            newName: "person_id");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "person_account",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_person_account_Login",
            schema: "core",
            table: "person_account",
            newName: "IX_person_account_login");

        migrationBuilder.RenameIndex(
            name: "IX_person_account_PersonId",
            schema: "core",
            table: "person_account",
            newName: "IX_person_account_person_id");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "core",
            table: "named_location",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Longitude",
            schema: "core",
            table: "named_location",
            newName: "longitude");

        migrationBuilder.RenameColumn(
            name: "Latitude",
            schema: "core",
            table: "named_location",
            newName: "latitude");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "named_location",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "OwnerPersonId",
            schema: "core",
            table: "named_location",
            newName: "owner_person_id");

        migrationBuilder.RenameColumn(
            name: "IsShared",
            schema: "core",
            table: "named_location",
            newName: "is_shared");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "named_location",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_named_location_OwnerPersonId_Name",
            schema: "core",
            table: "named_location",
            newName: "IX_named_location_owner_person_id_name");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "inbound_webhook",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TokenHash",
            schema: "core",
            table: "inbound_webhook",
            newName: "token_hash");

        migrationBuilder.RenameColumn(
            name: "SecretHash",
            schema: "core",
            table: "inbound_webhook",
            newName: "secret_hash");

        migrationBuilder.RenameColumn(
            name: "SealedSigningKey",
            schema: "core",
            table: "inbound_webhook",
            newName: "sealed_signing_key");

        migrationBuilder.RenameColumn(
            name: "IssuedAt",
            schema: "core",
            table: "inbound_webhook",
            newName: "issued_at");

        migrationBuilder.RenameIndex(
            name: "IX_inbound_webhook_TokenHash",
            schema: "core",
            table: "inbound_webhook",
            newName: "IX_inbound_webhook_token_hash");

        migrationBuilder.RenameColumn(
            name: "Url",
            schema: "core",
            table: "inbound_event",
            newName: "url");

        migrationBuilder.RenameColumn(
            name: "Type",
            schema: "core",
            table: "inbound_event",
            newName: "type");

        migrationBuilder.RenameColumn(
            name: "Title",
            schema: "core",
            table: "inbound_event",
            newName: "title");

        migrationBuilder.RenameColumn(
            name: "Detail",
            schema: "core",
            table: "inbound_event",
            newName: "detail");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "inbound_event",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "ReceivedAt",
            schema: "core",
            table: "inbound_event",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "OccurredAt",
            schema: "core",
            table: "inbound_event",
            newName: "occurred_at");

        migrationBuilder.RenameColumn(
            name: "DeliveryId",
            schema: "core",
            table: "inbound_event",
            newName: "delivery_id");

        migrationBuilder.RenameIndex(
            name: "IX_inbound_event_ReceivedAt",
            schema: "core",
            table: "inbound_event",
            newName: "IX_inbound_event_created_at");

        migrationBuilder.RenameIndex(
            name: "IX_inbound_event_DeliveryId",
            schema: "core",
            table: "inbound_event",
            newName: "IX_inbound_event_delivery_id");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "core",
            table: "household",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "household",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "household",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "guardianship",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "StartsOn",
            schema: "core",
            table: "guardianship",
            newName: "starts_on");

        migrationBuilder.RenameColumn(
            name: "GuardianId",
            schema: "core",
            table: "guardianship",
            newName: "guardian_id");

        migrationBuilder.RenameColumn(
            name: "EndsOn",
            schema: "core",
            table: "guardianship",
            newName: "ends_on");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "guardianship",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "ChildId",
            schema: "core",
            table: "guardianship",
            newName: "child_id");

        migrationBuilder.RenameIndex(
            name: "IX_guardianship_GuardianId",
            schema: "core",
            table: "guardianship",
            newName: "IX_guardianship_guardian_id");

        migrationBuilder.RenameIndex(
            name: "IX_guardianship_ChildId",
            schema: "core",
            table: "guardianship",
            newName: "IX_guardianship_child_id");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "core",
            table: "grant_event",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Note",
            schema: "core",
            table: "grant_event",
            newName: "note");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "core",
            table: "grant_event",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "core",
            table: "grant_event",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "core",
            table: "grant_event",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "grant_event",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "grant_event",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "core",
            table: "grant_event",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "IncludesSensitive",
            schema: "core",
            table: "grant_event",
            newName: "includes_sensitive");

        migrationBuilder.RenameColumn(
            name: "GranteeId",
            schema: "core",
            table: "grant_event",
            newName: "grantee_id");

        migrationBuilder.RenameColumn(
            name: "GrantId",
            schema: "core",
            table: "grant_event",
            newName: "grant_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "core",
            table: "grant_event",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "ActorPersonId",
            schema: "core",
            table: "grant_event",
            newName: "actor_person_id");

        migrationBuilder.RenameIndex(
            name: "IX_grant_event_SubjectId",
            schema: "core",
            table: "grant_event",
            newName: "IX_grant_event_subject_id");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "goal_share",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "RevokedBy",
            schema: "core",
            table: "goal_share",
            newName: "revoked_by");

        migrationBuilder.RenameColumn(
            name: "RevokedAt",
            schema: "core",
            table: "goal_share",
            newName: "revoked_at");

        migrationBuilder.RenameColumn(
            name: "GranteePersonId",
            schema: "core",
            table: "goal_share",
            newName: "grantee_person_id");

        migrationBuilder.RenameColumn(
            name: "GoalId",
            schema: "core",
            table: "goal_share",
            newName: "goal_id");

        migrationBuilder.RenameColumn(
            name: "CreatedBy",
            schema: "core",
            table: "goal_share",
            newName: "created_by");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "goal_share",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_goal_share_GranteePersonId",
            schema: "core",
            table: "goal_share",
            newName: "IX_goal_share_grantee_person_id");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "goal_pause",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "StartsOn",
            schema: "core",
            table: "goal_pause",
            newName: "starts_on");

        migrationBuilder.RenameColumn(
            name: "GoalId",
            schema: "core",
            table: "goal_pause",
            newName: "goal_id");

        migrationBuilder.RenameColumn(
            name: "EndsOn",
            schema: "core",
            table: "goal_pause",
            newName: "ends_on");

        migrationBuilder.RenameIndex(
            name: "IX_goal_pause_GoalId",
            schema: "core",
            table: "goal_pause",
            newName: "IX_goal_pause_goal_id");

        migrationBuilder.RenameColumn(
            name: "Note",
            schema: "core",
            table: "goal_check_in",
            newName: "note");

        migrationBuilder.RenameColumn(
            name: "Evidence",
            schema: "core",
            table: "goal_check_in",
            newName: "evidence");

        migrationBuilder.RenameColumn(
            name: "Date",
            schema: "core",
            table: "goal_check_in",
            newName: "date");

        migrationBuilder.RenameColumn(
            name: "Amount",
            schema: "core",
            table: "goal_check_in",
            newName: "amount");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "goal_check_in",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SupersedesId",
            schema: "core",
            table: "goal_check_in",
            newName: "supersedes_id");

        migrationBuilder.RenameColumn(
            name: "RecordedBy",
            schema: "core",
            table: "goal_check_in",
            newName: "recorded_by");

        migrationBuilder.RenameColumn(
            name: "RecordedAt",
            schema: "core",
            table: "goal_check_in",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "IsSuperseded",
            schema: "core",
            table: "goal_check_in",
            newName: "is_superseded");

        migrationBuilder.RenameColumn(
            name: "IsRemoval",
            schema: "core",
            table: "goal_check_in",
            newName: "is_removal");

        migrationBuilder.RenameColumn(
            name: "GoalId",
            schema: "core",
            table: "goal_check_in",
            newName: "goal_id");

        migrationBuilder.RenameIndex(
            name: "IX_goal_check_in_SupersedesId",
            schema: "core",
            table: "goal_check_in",
            newName: "IX_goal_check_in_supersedes_id");

        migrationBuilder.RenameIndex(
            name: "IX_goal_check_in_GoalId_Date",
            schema: "core",
            table: "goal_check_in",
            newName: "IX_goal_check_in_goal_id_date");

        migrationBuilder.RenameColumn(
            name: "Weekdays",
            schema: "core",
            table: "goal",
            newName: "weekdays");

        migrationBuilder.RenameColumn(
            name: "Unit",
            schema: "core",
            table: "goal",
            newName: "unit");

        migrationBuilder.RenameColumn(
            name: "Title",
            schema: "core",
            table: "goal",
            newName: "title");

        migrationBuilder.RenameColumn(
            name: "Target",
            schema: "core",
            table: "goal",
            newName: "target");

        migrationBuilder.RenameColumn(
            name: "Period",
            schema: "core",
            table: "goal",
            newName: "period");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "goal",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TitleKey",
            schema: "core",
            table: "goal",
            newName: "title_key");

        migrationBuilder.RenameColumn(
            name: "TimeZone",
            schema: "core",
            table: "goal",
            newName: "time_zone");

        migrationBuilder.RenameColumn(
            name: "StartsOn",
            schema: "core",
            table: "goal",
            newName: "starts_on");

        migrationBuilder.RenameColumn(
            name: "OwnerPersonId",
            schema: "core",
            table: "goal",
            newName: "owner_person_id");

        migrationBuilder.RenameColumn(
            name: "EndsOn",
            schema: "core",
            table: "goal",
            newName: "ends_on");

        migrationBuilder.RenameColumn(
            name: "CreatedBy",
            schema: "core",
            table: "goal",
            newName: "created_by");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "goal",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "ArchivedOn",
            schema: "core",
            table: "goal",
            newName: "archived_on");

        migrationBuilder.RenameIndex(
            name: "IX_goal_OwnerPersonId",
            schema: "core",
            table: "goal",
            newName: "IX_goal_owner_person_id");

        migrationBuilder.RenameColumn(
            name: "Resolution",
            schema: "core",
            table: "fact_conflict",
            newName: "resolution");

        migrationBuilder.RenameColumn(
            name: "Lens",
            schema: "core",
            table: "fact_conflict",
            newName: "lens");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "fact_conflict",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "fact_conflict",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "ResolvedClaimId",
            schema: "core",
            table: "fact_conflict",
            newName: "resolved_claim_id");

        migrationBuilder.RenameColumn(
            name: "ResolvedBy",
            schema: "core",
            table: "fact_conflict",
            newName: "resolved_by");

        migrationBuilder.RenameColumn(
            name: "ResolvedAt",
            schema: "core",
            table: "fact_conflict",
            newName: "resolved_at");

        migrationBuilder.RenameColumn(
            name: "OpenedAt",
            schema: "core",
            table: "fact_conflict",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "IncomingClaimId",
            schema: "core",
            table: "fact_conflict",
            newName: "incoming_claim_id");

        migrationBuilder.RenameColumn(
            name: "FactKey",
            schema: "core",
            table: "fact_conflict",
            newName: "fact_key");

        migrationBuilder.RenameColumn(
            name: "ExistingClaimId",
            schema: "core",
            table: "fact_conflict",
            newName: "existing_claim_id");

        migrationBuilder.RenameIndex(
            name: "ix_fact_conflict_subject_lens_fact_resolved",
            schema: "core",
            table: "fact_conflict",
            newName: "IX_fact_conflict_subject_id_lens_fact_key_resolved_at");

        migrationBuilder.RenameIndex(
            name: "ix_fact_conflict_resolved_claim",
            schema: "core",
            table: "fact_conflict",
            newName: "IX_fact_conflict_resolved_claim_id");

        migrationBuilder.RenameIndex(
            name: "IX_fact_conflict_ResolvedBy",
            schema: "core",
            table: "fact_conflict",
            newName: "IX_fact_conflict_resolved_by");

        migrationBuilder.RenameIndex(
            name: "ix_fact_conflict_incoming_claim",
            schema: "core",
            table: "fact_conflict",
            newName: "IX_fact_conflict_incoming_claim_id");

        migrationBuilder.RenameIndex(
            name: "ix_fact_conflict_existing_claim",
            schema: "core",
            table: "fact_conflict",
            newName: "IX_fact_conflict_existing_claim_id");

        migrationBuilder.RenameColumn(
            name: "Value",
            schema: "core",
            table: "fact_claim",
            newName: "value");

        migrationBuilder.RenameColumn(
            name: "Source",
            schema: "core",
            table: "fact_claim",
            newName: "source");

        migrationBuilder.RenameColumn(
            name: "Lens",
            schema: "core",
            table: "fact_claim",
            newName: "lens");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "fact_claim",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SupersedesId",
            schema: "core",
            table: "fact_claim",
            newName: "supersedes_id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "fact_claim",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SourceKind",
            schema: "core",
            table: "fact_claim",
            newName: "source_kind");

        migrationBuilder.RenameColumn(
            name: "SourceDocumentId",
            schema: "core",
            table: "fact_claim",
            newName: "source_document_id");

        migrationBuilder.RenameColumn(
            name: "IsEffective",
            schema: "core",
            table: "fact_claim",
            newName: "is_effective");

        migrationBuilder.RenameColumn(
            name: "FactKey",
            schema: "core",
            table: "fact_claim",
            newName: "fact_key");

        migrationBuilder.RenameColumn(
            name: "ClaimType",
            schema: "core",
            table: "fact_claim",
            newName: "claim_type");

        migrationBuilder.RenameColumn(
            name: "ClaimStatus",
            schema: "core",
            table: "fact_claim",
            newName: "claim_status");

        migrationBuilder.RenameColumn(
            name: "AssertedAt",
            schema: "core",
            table: "fact_claim",
            newName: "asserted_at");

        migrationBuilder.RenameColumn(
            name: "ActorSubjectId",
            schema: "core",
            table: "fact_claim",
            newName: "actor_subject_id");

        migrationBuilder.RenameIndex(
            name: "ix_fact_claim_supersedes",
            schema: "core",
            table: "fact_claim",
            newName: "IX_fact_claim_supersedes_id");

        migrationBuilder.RenameIndex(
            name: "ix_fact_claim_subject_lens_fact_asserted",
            schema: "core",
            table: "fact_claim",
            newName: "IX_fact_claim_subject_id_lens_fact_key_asserted_at");

        migrationBuilder.RenameIndex(
            name: "ix_fact_claim_source_document",
            schema: "core",
            table: "fact_claim",
            newName: "IX_fact_claim_source_document_id");

        migrationBuilder.RenameIndex(
            name: "ix_fact_claim_actor",
            schema: "core",
            table: "fact_claim",
            newName: "IX_fact_claim_actor_subject_id");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "core",
            table: "data_subject",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "data_subject",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "DisplayName",
            schema: "core",
            table: "data_subject",
            newName: "display_name");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "data_subject",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_data_subject_Kind_DisplayName",
            schema: "core",
            table: "data_subject",
            newName: "IX_data_subject_kind_display_name");

        migrationBuilder.RenameColumn(
            name: "Url",
            schema: "core",
            table: "connected_service",
            newName: "url");

        migrationBuilder.RenameColumn(
            name: "Subtitle",
            schema: "core",
            table: "connected_service",
            newName: "subtitle");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "core",
            table: "connected_service",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "connected_service",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SortOrder",
            schema: "core",
            table: "connected_service",
            newName: "sort_order");

        migrationBuilder.RenameColumn(
            name: "NameKey",
            schema: "core",
            table: "connected_service",
            newName: "name_key");

        migrationBuilder.RenameColumn(
            name: "IsEnabled",
            schema: "core",
            table: "connected_service",
            newName: "is_enabled");

        migrationBuilder.RenameColumn(
            name: "IconKey",
            schema: "core",
            table: "connected_service",
            newName: "icon_key");

        migrationBuilder.RenameIndex(
            name: "IX_connected_service_NameKey",
            schema: "core",
            table: "connected_service",
            newName: "IX_connected_service_name_key");

        migrationBuilder.RenameColumn(
            name: "Alias",
            schema: "core",
            table: "connected_mailbox",
            newName: "alias");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "connected_mailbox",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TokenSecretId",
            schema: "core",
            table: "connected_mailbox",
            newName: "token_secret_id");

        migrationBuilder.RenameColumn(
            name: "OwnerPersonId",
            schema: "core",
            table: "connected_mailbox",
            newName: "owner_person_id");

        migrationBuilder.RenameColumn(
            name: "IsShared",
            schema: "core",
            table: "connected_mailbox",
            newName: "is_shared");

        migrationBuilder.RenameColumn(
            name: "ConnectedAt",
            schema: "core",
            table: "connected_mailbox",
            newName: "connected_at");

        migrationBuilder.RenameIndex(
            name: "IX_connected_mailbox_OwnerPersonId_Alias",
            schema: "core",
            table: "connected_mailbox",
            newName: "IX_connected_mailbox_owner_person_id_alias");

        migrationBuilder.RenameColumn(
            name: "Outcome",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "outcome");

        migrationBuilder.RenameColumn(
            name: "Hash",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "hash");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SessionId",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "session_id");

        migrationBuilder.RenameColumn(
            name: "ResourceVersion",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "resource_version");

        migrationBuilder.RenameColumn(
            name: "ReceiptId",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "receipt_id");

        migrationBuilder.RenameColumn(
            name: "PreparedAt",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "PersonId",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "person_id");

        migrationBuilder.RenameColumn(
            name: "IdempotencyKey",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "idempotency_key");

        migrationBuilder.RenameColumn(
            name: "ExpiresAt",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "expires_at");

        migrationBuilder.RenameColumn(
            name: "CompletedAt",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "completed_at");

        migrationBuilder.RenameColumn(
            name: "AccountId",
            schema: "core",
            table: "confirmed_action_proposal",
            newName: "account_id");

        migrationBuilder.RenameColumn(
            name: "Visibility",
            schema: "core",
            table: "commitment_event",
            newName: "visibility");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "core",
            table: "commitment_event",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "commitment_event",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "DueOn",
            schema: "core",
            table: "commitment_event",
            newName: "due_on");

        migrationBuilder.RenameColumn(
            name: "CommitmentId",
            schema: "core",
            table: "commitment_event",
            newName: "commitment_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "core",
            table: "commitment_event",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "ActorPersonId",
            schema: "core",
            table: "commitment_event",
            newName: "actor_person_id");

        migrationBuilder.RenameIndex(
            name: "IX_commitment_event_CommitmentId_At",
            schema: "core",
            table: "commitment_event",
            newName: "IX_commitment_event_commitment_id_created_at");

        migrationBuilder.RenameIndex(
            name: "IX_commitment_event_ActorPersonId",
            schema: "core",
            table: "commitment_event",
            newName: "IX_commitment_event_actor_person_id");

        migrationBuilder.RenameColumn(
            name: "Visibility",
            schema: "core",
            table: "commitment",
            newName: "visibility");

        migrationBuilder.RenameColumn(
            name: "Title",
            schema: "core",
            table: "commitment",
            newName: "title");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "core",
            table: "commitment",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "commitment",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "TitleKey",
            schema: "core",
            table: "commitment",
            newName: "title_key");

        migrationBuilder.RenameColumn(
            name: "SharedWith",
            schema: "core",
            table: "commitment",
            newName: "shared_with");

        migrationBuilder.RenameColumn(
            name: "OwnerPersonId",
            schema: "core",
            table: "commitment",
            newName: "owner_person_id");

        migrationBuilder.RenameColumn(
            name: "DueOn",
            schema: "core",
            table: "commitment",
            newName: "due_on");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "commitment",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_commitment_OwnerPersonId",
            schema: "core",
            table: "commitment",
            newName: "IX_commitment_owner_person_id");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "core",
            table: "care_reminder",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "core",
            table: "care_reminder",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "care_reminder",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "UpdatedAt",
            schema: "core",
            table: "care_reminder",
            newName: "updated_at");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "care_reminder",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "OptedIn",
            schema: "core",
            table: "care_reminder",
            newName: "opted_in");

        migrationBuilder.RenameColumn(
            name: "ItemKind",
            schema: "core",
            table: "care_reminder",
            newName: "item_kind");

        migrationBuilder.RenameColumn(
            name: "ItemDisplay",
            schema: "core",
            table: "care_reminder",
            newName: "item_display");

        migrationBuilder.RenameColumn(
            name: "EventKey",
            schema: "core",
            table: "care_reminder",
            newName: "event_key");

        migrationBuilder.RenameColumn(
            name: "DueOn",
            schema: "core",
            table: "care_reminder",
            newName: "due_on");

        migrationBuilder.RenameColumn(
            name: "DueDateIsManual",
            schema: "core",
            table: "care_reminder",
            newName: "due_date_is_manual");

        migrationBuilder.RenameIndex(
            name: "IX_care_reminder_SubjectId",
            schema: "core",
            table: "care_reminder",
            newName: "IX_care_reminder_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_care_reminder_Domain_SubjectId_DueOn",
            schema: "core",
            table: "care_reminder",
            newName: "IX_care_reminder_domain_subject_id_due_on");

        migrationBuilder.RenameIndex(
            name: "IX_care_reminder_Domain_EventKey",
            schema: "core",
            table: "care_reminder",
            newName: "IX_care_reminder_domain_event_key");

        migrationBuilder.RenameColumn(
            name: "Text",
            schema: "core",
            table: "call_recording_transcript",
            newName: "text");

        migrationBuilder.RenameColumn(
            name: "Model",
            schema: "core",
            table: "call_recording_transcript",
            newName: "model");

        migrationBuilder.RenameColumn(
            name: "Language",
            schema: "core",
            table: "call_recording_transcript",
            newName: "language");

        migrationBuilder.RenameColumn(
            name: "GeneratedAt",
            schema: "core",
            table: "call_recording_transcript",
            newName: "generated_at");

        migrationBuilder.RenameColumn(
            name: "EngineVersion",
            schema: "core",
            table: "call_recording_transcript",
            newName: "engine_version");

        migrationBuilder.RenameColumn(
            name: "RecordingId",
            schema: "core",
            table: "call_recording_transcript",
            newName: "recording_id");

        migrationBuilder.RenameColumn(
            name: "Sha256",
            schema: "core",
            table: "call_recording_audit",
            newName: "sha256");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "core",
            table: "call_recording_audit",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "core",
            table: "call_recording_audit",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "core",
            table: "call_recording_audit",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "call_recording_audit",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "call_recording_audit",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SizeBytes",
            schema: "core",
            table: "call_recording_audit",
            newName: "size_bytes");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "core",
            table: "call_recording_audit",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "RecordingId",
            schema: "core",
            table: "call_recording_audit",
            newName: "recording_id");

        migrationBuilder.RenameColumn(
            name: "CallerPersonId",
            schema: "core",
            table: "call_recording_audit",
            newName: "caller_person_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "core",
            table: "call_recording_audit",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_audit_SubjectId",
            schema: "core",
            table: "call_recording_audit",
            newName: "IX_call_recording_audit_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_audit_RecordingId",
            schema: "core",
            table: "call_recording_audit",
            newName: "IX_call_recording_audit_recording_id");

        migrationBuilder.RenameColumn(
            name: "Source",
            schema: "core",
            table: "call_recording",
            newName: "source");

        migrationBuilder.RenameColumn(
            name: "Sha256",
            schema: "core",
            table: "call_recording",
            newName: "sha256");

        migrationBuilder.RenameColumn(
            name: "Notes",
            schema: "core",
            table: "call_recording",
            newName: "notes");

        migrationBuilder.RenameColumn(
            name: "Direction",
            schema: "core",
            table: "call_recording",
            newName: "direction");

        migrationBuilder.RenameColumn(
            name: "Counterparty",
            schema: "core",
            table: "call_recording",
            newName: "counterparty");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "call_recording",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "call_recording",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "StoragePath",
            schema: "core",
            table: "call_recording",
            newName: "storage_path");

        migrationBuilder.RenameColumn(
            name: "SizeBytes",
            schema: "core",
            table: "call_recording",
            newName: "size_bytes");

        migrationBuilder.RenameColumn(
            name: "ImportedBy",
            schema: "core",
            table: "call_recording",
            newName: "imported_by");

        migrationBuilder.RenameColumn(
            name: "ImportedAt",
            schema: "core",
            table: "call_recording",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "FileName",
            schema: "core",
            table: "call_recording",
            newName: "file_name");

        migrationBuilder.RenameColumn(
            name: "ExpiresOn",
            schema: "core",
            table: "call_recording",
            newName: "expires_on");

        migrationBuilder.RenameColumn(
            name: "DurationSeconds",
            schema: "core",
            table: "call_recording",
            newName: "duration_seconds");

        migrationBuilder.RenameColumn(
            name: "ContentType",
            schema: "core",
            table: "call_recording",
            newName: "content_type");

        migrationBuilder.RenameColumn(
            name: "ConsentNote",
            schema: "core",
            table: "call_recording",
            newName: "consent_note");

        migrationBuilder.RenameColumn(
            name: "CapturedHow",
            schema: "core",
            table: "call_recording",
            newName: "captured_how");

        migrationBuilder.RenameColumn(
            name: "CalledAt",
            schema: "core",
            table: "call_recording",
            newName: "called_at");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_Sha256",
            schema: "core",
            table: "call_recording",
            newName: "IX_call_recording_sha256");

        migrationBuilder.RenameIndex(
            name: "IX_call_recording_SubjectId_CalledAt",
            schema: "core",
            table: "call_recording",
            newName: "IX_call_recording_subject_id_called_at");

        migrationBuilder.RenameColumn(
            name: "Sha256",
            schema: "core",
            table: "attachment_audit",
            newName: "sha256");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "core",
            table: "attachment_audit",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "core",
            table: "attachment_audit",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "core",
            table: "attachment_audit",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "attachment_audit",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "attachment_audit",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "core",
            table: "attachment_audit",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "CallerPersonId",
            schema: "core",
            table: "attachment_audit",
            newName: "caller_person_id");

        migrationBuilder.RenameColumn(
            name: "AttachmentId",
            schema: "core",
            table: "attachment_audit",
            newName: "attachment_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "core",
            table: "attachment_audit",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_attachment_audit_SubjectId",
            schema: "core",
            table: "attachment_audit",
            newName: "IX_attachment_audit_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_attachment_audit_AttachmentId",
            schema: "core",
            table: "attachment_audit",
            newName: "IX_attachment_audit_attachment_id");

        migrationBuilder.RenameColumn(
            name: "Sha256",
            schema: "core",
            table: "attachment",
            newName: "sha256");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "core",
            table: "attachment",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Caption",
            schema: "core",
            table: "attachment",
            newName: "caption");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "attachment",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "attachment",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "StoragePath",
            schema: "core",
            table: "attachment",
            newName: "storage_path");

        migrationBuilder.RenameColumn(
            name: "SizeBytes",
            schema: "core",
            table: "attachment",
            newName: "size_bytes");

        migrationBuilder.RenameColumn(
            name: "RecordKind",
            schema: "core",
            table: "attachment",
            newName: "record_kind");

        migrationBuilder.RenameColumn(
            name: "RecordId",
            schema: "core",
            table: "attachment",
            newName: "record_id");

        migrationBuilder.RenameColumn(
            name: "FileName",
            schema: "core",
            table: "attachment",
            newName: "file_name");

        migrationBuilder.RenameColumn(
            name: "ContentType",
            schema: "core",
            table: "attachment",
            newName: "content_type");

        migrationBuilder.RenameColumn(
            name: "AddedBy",
            schema: "core",
            table: "attachment",
            newName: "added_by");

        migrationBuilder.RenameColumn(
            name: "AddedAt",
            schema: "core",
            table: "attachment",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_attachment_Sha256",
            schema: "core",
            table: "attachment",
            newName: "IX_attachment_sha256");

        migrationBuilder.RenameIndex(
            name: "IX_attachment_SubjectId",
            schema: "core",
            table: "attachment",
            newName: "IX_attachment_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_attachment_RecordKind_RecordId_Sha256",
            schema: "core",
            table: "attachment",
            newName: "IX_attachment_record_kind_record_id_sha256");

        migrationBuilder.RenameColumn(
            name: "Tool",
            schema: "core",
            table: "access_log",
            newName: "tool");

        migrationBuilder.RenameColumn(
            name: "Outcome",
            schema: "core",
            table: "access_log",
            newName: "outcome");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "core",
            table: "access_log",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "core",
            table: "access_log",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Count",
            schema: "core",
            table: "access_log",
            newName: "count");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "core",
            table: "access_log",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "access_log",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "access_log",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "core",
            table: "access_log",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "CallerPersonId",
            schema: "core",
            table: "access_log",
            newName: "caller_person_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "core",
            table: "access_log",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_access_log_SubjectId_At",
            schema: "core",
            table: "access_log",
            newName: "IX_access_log_subject_id_created_at");

        migrationBuilder.RenameColumn(
            name: "Note",
            schema: "core",
            table: "access_grant",
            newName: "note");

        migrationBuilder.RenameColumn(
            name: "Level",
            schema: "core",
            table: "access_grant",
            newName: "level");

        migrationBuilder.RenameColumn(
            name: "Domain",
            schema: "core",
            table: "access_grant",
            newName: "domain");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "core",
            table: "access_grant",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "core",
            table: "access_grant",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RevokedBy",
            schema: "core",
            table: "access_grant",
            newName: "revoked_by");

        migrationBuilder.RenameColumn(
            name: "RevokedAt",
            schema: "core",
            table: "access_grant",
            newName: "revoked_at");

        migrationBuilder.RenameColumn(
            name: "IncludesSensitive",
            schema: "core",
            table: "access_grant",
            newName: "includes_sensitive");

        migrationBuilder.RenameColumn(
            name: "GranteeId",
            schema: "core",
            table: "access_grant",
            newName: "grantee_id");

        migrationBuilder.RenameColumn(
            name: "ExpiresAt",
            schema: "core",
            table: "access_grant",
            newName: "expires_at");

        migrationBuilder.RenameColumn(
            name: "CreatedBy",
            schema: "core",
            table: "access_grant",
            newName: "created_by");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "core",
            table: "access_grant",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_access_grant_SubjectId",
            schema: "core",
            table: "access_grant",
            newName: "IX_access_grant_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_access_grant_GranteeId_Domain",
            schema: "core",
            table: "access_grant",
            newName: "IX_access_grant_grantee_id_domain");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "watch_list_entry",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "source_document",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "person_account",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "named_location",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "inbound_webhook",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "inbound_webhook",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "inbound_event",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "household",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "guardianship",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "goal_share",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "goal_pause",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "goal_pause",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "goal_check_in",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "goal",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "fact_conflict",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "fact_claim",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "fact_claim",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "data_subject",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "connected_service",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "connected_service",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "connected_mailbox",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "connected_mailbox",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "confirmed_action_proposal",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "commitment",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "care_reminder",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "core",
            table: "call_recording_transcript",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "call_recording_transcript",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "call_recording",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "attachment",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "core",
            table: "access_grant",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        // Renaming keeps each constraint and index in place; PostgreSQL rewrites index predicates, checks and generated columns itself.
        NamingMigration.RenameConstraint(migrationBuilder, "core.access_grant", "FK_access_grant_data_subject_GranteeId", "FK_access_grant_data_subject_grantee_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.access_grant", "FK_access_grant_data_subject_SubjectId", "FK_access_grant_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.attachment", "FK_attachment_data_subject_SubjectId", "FK_attachment_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.call_recording", "FK_call_recording_data_subject_SubjectId", "FK_call_recording_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.call_recording_transcript", "FK_call_recording_transcript_call_recording_RecordingId", "FK_call_recording_transcript_call_recording_recording_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.care_reminder", "FK_care_reminder_data_subject_SubjectId", "FK_care_reminder_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.commitment", "FK_commitment_data_subject_OwnerPersonId", "FK_commitment_data_subject_owner_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.commitment_event", "FK_commitment_event_commitment_CommitmentId", "FK_commitment_event_commitment_commitment_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.commitment_event", "FK_commitment_event_data_subject_ActorPersonId", "FK_commitment_event_data_subject_actor_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.connected_mailbox", "FK_connected_mailbox_data_subject_OwnerPersonId", "FK_connected_mailbox_data_subject_owner_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_claim", "fact_claim_ActorSubjectId_fkey", "FK_fact_claim_data_subject_actor_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_claim", "fact_claim_SubjectId_fkey", "FK_fact_claim_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_claim", "fact_claim_SupersedesId_fkey", "FK_fact_claim_fact_claim_supersedes_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_claim", "fact_claim_SourceDocumentId_fkey", "FK_fact_claim_source_document_source_document_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_conflict", "fact_conflict_ResolvedBy_fkey", "FK_fact_conflict_data_subject_resolved_by");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_conflict", "fact_conflict_SubjectId_fkey", "FK_fact_conflict_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_conflict", "fact_conflict_ExistingClaimId_fkey", "FK_fact_conflict_fact_claim_existing_claim_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_conflict", "fact_conflict_IncomingClaimId_fkey", "FK_fact_conflict_fact_claim_incoming_claim_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_conflict", "fact_conflict_ResolvedClaimId_fkey", "FK_fact_conflict_fact_claim_resolved_claim_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.goal", "FK_goal_data_subject_OwnerPersonId", "FK_goal_data_subject_owner_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.goal_check_in", "FK_goal_check_in_goal_GoalId", "FK_goal_check_in_goal_goal_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.goal_check_in", "FK_goal_check_in_goal_check_in_SupersedesId", "FK_goal_check_in_goal_check_in_supersedes_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.goal_pause", "FK_goal_pause_goal_GoalId", "FK_goal_pause_goal_goal_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.goal_share", "FK_goal_share_data_subject_GranteePersonId", "FK_goal_share_data_subject_grantee_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.goal_share", "FK_goal_share_goal_GoalId", "FK_goal_share_goal_goal_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.guardianship", "FK_guardianship_data_subject_ChildId", "FK_guardianship_data_subject_child_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.guardianship", "FK_guardianship_data_subject_GuardianId", "FK_guardianship_data_subject_guardian_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.named_location", "FK_named_location_data_subject_OwnerPersonId", "FK_named_location_data_subject_owner_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.person_account", "FK_person_account_data_subject_PersonId", "FK_person_account_data_subject_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.source_document", "FK_source_document_data_subject_SubjectId", "FK_source_document_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "core.watch_list_entry", "FK_watch_list_entry_data_subject_AddedByPersonId", "FK_watch_list_entry_data_subject_added_by_person_id");
        migrationBuilder.RenameIndex(name: "IX_named_location_Name", schema: "core", table: "named_location", newName: "IX_named_location_name");
        migrationBuilder.RenameIndex(name: "IX_goal_share_GoalId_GranteePersonId", schema: "core", table: "goal_share", newName: "IX_goal_share_goal_id_grantee_person_id");
        migrationBuilder.RenameIndex(name: "IX_goal_check_in_GoalId_Date_Evidence", schema: "core", table: "goal_check_in", newName: "IX_goal_check_in_goal_id_date_evidence");
        migrationBuilder.RenameIndex(name: "IX_goal_OwnerPersonId_TitleKey", schema: "core", table: "goal", newName: "IX_goal_owner_person_id_title_key");
        migrationBuilder.RenameIndex(name: "ix_fact_claim_effective", schema: "core", table: "fact_claim", newName: "IX_fact_claim_subject_id_lens_fact_key");
        migrationBuilder.RenameIndex(name: "IX_connected_mailbox_Alias", schema: "core", table: "connected_mailbox", newName: "IX_connected_mailbox_alias");
        migrationBuilder.RenameIndex(name: "IX_commitment_OwnerPersonId_TitleKey_DueOn", schema: "core", table: "commitment", newName: "IX_commitment_owner_person_id_title_key_due_on");
        // The fact tables were first written by hand, so their primary keys carry PostgreSQL's names.
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_claim", "fact_claim_pkey", "PK_fact_claim");
        NamingMigration.RenameConstraint(migrationBuilder, "core.fact_conflict", "fact_conflict_pkey", "PK_fact_conflict");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.call_recording_transcript", "generated_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.care_reminder", "updated_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.connected_mailbox", "connected_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.fact_claim", "asserted_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.inbound_webhook", "issued_at");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "core.access_grant",
            "core.attachment",
            "core.call_recording",
            "core.call_recording_transcript",
            "core.commitment",
            "core.confirmed_action_proposal",
            "core.connected_mailbox",
            "core.connected_service",
            "core.data_subject",
            "core.fact_claim",
            "core.fact_conflict",
            "core.goal",
            "core.goal_check_in",
            "core.goal_pause",
            "core.goal_share",
            "core.guardianship",
            "core.household",
            "core.inbound_event",
            "core.inbound_webhook",
            "core.named_location",
            "core.person_account",
            "core.source_document",
            "core.watch_list_entry");
        After(migrationBuilder);
    }

    // The tables that earlier migrations wrote by hand, which EF Core does not model.
    private static void Before(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(NamingMigration.CreateTouchFunction);
        migrationBuilder.Sql(
            """
            ALTER TABLE core.mobile_session RENAME COLUMN "Id" TO id;
            ALTER TABLE core.mobile_session RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.mobile_session RENAME COLUMN "AccountId" TO account_id;
            ALTER TABLE core.mobile_session RENAME COLUMN "SessionHash" TO session_hash;
            ALTER TABLE core.mobile_session RENAME COLUMN "Platform" TO platform;
            ALTER TABLE core.mobile_session RENAME COLUMN "Label" TO label;
            ALTER TABLE core.mobile_session RENAME COLUMN "LastSeen" TO last_seen;
            ALTER TABLE core.mobile_session RENAME COLUMN "RevokedAt" TO revoked_at;
            ALTER TABLE core.mobile_session RENAME COLUMN "LoginHash" TO login_hash;
            ALTER TABLE core.mobile_session ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.monitor_event RENAME COLUMN "Sequence" TO sequence;
            ALTER TABLE core.monitor_event RENAME COLUMN "Version" TO version;
            ALTER TABLE core.monitor_event RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.monitor_event RENAME COLUMN "AccountId" TO account_id;
            ALTER TABLE core.monitor_event RENAME COLUMN "SessionId" TO session_id;
            ALTER TABLE core.monitor_event RENAME COLUMN "State" TO state;
            ALTER TABLE core.monitor_event RENAME COLUMN "Operation" TO operation;
            ALTER TABLE core.monitor_event RENAME COLUMN "IntervalDays" TO interval_days;
            ALTER TABLE core.monitor_event RENAME COLUMN "LastCheck" TO last_check;
            ALTER TABLE core.monitor_event RENAME COLUMN "At" TO created_at;
            ALTER TABLE core.activity_read_receipt RENAME COLUMN "AccountId" TO account_id;
            ALTER TABLE core.activity_read_receipt RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.activity_read_receipt RENAME COLUMN "EventId" TO event_id;
            ALTER TABLE core.activity_read_receipt RENAME COLUMN "Revision" TO revision;
            ALTER TABLE core.activity_read_receipt ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "AccountId" TO account_id;
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "CareReminders" TO care_reminders;
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "QuietStart" TO quiet_start;
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "QuietEnd" TO quiet_end;
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "TimeZone" TO time_zone;
            ALTER TABLE core.activity_notification_preference RENAME COLUMN "DailyLimit" TO daily_limit;
            ALTER TABLE core.activity_notification_preference ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.activity_snooze RENAME COLUMN "AccountId" TO account_id;
            ALTER TABLE core.activity_snooze RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.activity_snooze RENAME COLUMN "EventId" TO event_id;
            ALTER TABLE core.activity_snooze RENAME COLUMN "Until" TO until;
            ALTER TABLE core.activity_snooze ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.push_registration RENAME COLUMN "Id" TO id;
            ALTER TABLE core.push_registration RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.push_registration RENAME COLUMN "AccountId" TO account_id;
            ALTER TABLE core.push_registration RENAME COLUMN "SessionId" TO session_id;
            ALTER TABLE core.push_registration RENAME COLUMN "Provider" TO provider;
            ALTER TABLE core.push_registration RENAME COLUMN "Token" TO token;
            ALTER TABLE core.push_registration RENAME COLUMN "PermissionGranted" TO permission_granted;
            ALTER TABLE core.push_registration RENAME COLUMN "UpdatedAt" TO updated_at;
            ALTER TABLE core.push_registration RENAME COLUMN "P256dh" TO p256dh;
            ALTER TABLE core.push_registration RENAME COLUMN "Auth" TO auth;
            ALTER TABLE core.push_registration RENAME COLUMN "WebSessionId" TO web_session_id;
            ALTER TABLE core.push_registration RENAME COLUMN "SignedInAt" TO signed_in_at;
            ALTER TABLE core.push_registration ADD COLUMN created_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.push_delivery RENAME COLUMN "RegistrationId" TO registration_id;
            ALTER TABLE core.push_delivery RENAME COLUMN "EventId" TO event_id;
            ALTER TABLE core.push_delivery RENAME COLUMN "Revision" TO revision;
            ALTER TABLE core.push_delivery RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.push_delivery RENAME COLUMN "SentAt" TO sent_at;
            ALTER TABLE core.push_delivery ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.host_alert RENAME COLUMN "Id" TO id;
            ALTER TABLE core.host_alert RENAME COLUMN "Key" TO key;
            ALTER TABLE core.host_alert RENAME COLUMN "Active" TO active;
            ALTER TABLE core.host_alert RENAME COLUMN "Body" TO body;
            ALTER TABLE core.host_alert RENAME COLUMN "ChangedAt" TO changed_at;
            ALTER TABLE core.host_alert RENAME COLUMN "RaisedAt" TO raised_at;
            ALTER TABLE core.host_alert ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE core.host_alert_delivery RENAME COLUMN "RegistrationId" TO registration_id;
            ALTER TABLE core.host_alert_delivery RENAME COLUMN "AlertId" TO alert_id;
            ALTER TABLE core.host_alert_delivery RENAME COLUMN "Revision" TO revision;
            ALTER TABLE core.host_alert_delivery RENAME COLUMN "PersonId" TO person_id;
            ALTER TABLE core.host_alert_delivery RENAME COLUMN "SentAt" TO sent_at;
            ALTER TABLE core.host_alert_delivery ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            """
        );
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.mobile_session", "last_seen");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.push_registration", "updated_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.push_delivery", "sent_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.host_alert", "raised_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "core.host_alert_delivery", "sent_at");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "core.mobile_session",
            "core.activity_read_receipt",
            "core.activity_notification_preference",
            "core.activity_snooze",
            "core.push_delivery",
            "core.host_alert",
            "core.host_alert_delivery");
    }

    // A rename does not rewrite the body of a function, so the ones that name a renamed table or column are replaced.
    private static void After(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION core.guard_prunable_log_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'DELETE' AND current_setting('guardianeye.log_pruning', true) = 'on' THEN
                    IF OLD.created_at < core.log_retention_cutoff() THEN
                        RETURN OLD;
                    END IF;
                END IF;
                RAISE EXCEPTION 'core.% is append-only; % is not permitted', TG_TABLE_NAME, TG_OP;
            END;
            $$;

            CREATE OR REPLACE FUNCTION core.prune_old_records(target text)
            RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp SET timezone = 'UTC' AS $$
            DECLARE
                removed bigint;
                run_cutoff timestamptz := now() - interval '90 days';
            BEGIN
                IF target = 'finance.ingest_run' THEN
                    DELETE FROM finance.ingest_run r WHERE r.started_at < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM finance.transaction t WHERE t.ingest_run_id = r.id);
                ELSIF target = 'health.ingest_run' THEN
                    -- The newest run of a stored document names its provider, which re-importing the document needs.
                    DELETE FROM health.ingest_run r WHERE r.started_at < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM health.resource x WHERE x.ingest_run_id = r.id)
                        AND r.id NOT IN (
                            SELECT DISTINCT ON (k.source_document_id) k.id FROM health.ingest_run k
                            WHERE k.source_document_id IS NOT NULL AND k.provider_id IS NOT NULL
                            ORDER BY k.source_document_id, k.started_at DESC, k.id);
                ELSIF target = 'smarthome.sync_run' THEN
                    DELETE FROM smarthome.sync_run r WHERE r.started_at < run_cutoff
                        AND NOT EXISTS (SELECT 1 FROM smarthome.state_change s WHERE s.sync_run_id = r.id);
                ELSIF target = 'core.inbound_event' THEN
                    DELETE FROM core.inbound_event WHERE created_at < run_cutoff;
                ELSIF target = 'core.access_log' THEN
                    PERFORM set_config('guardianeye.log_pruning', 'on', true);
                    DELETE FROM core.access_log WHERE created_at < core.log_retention_cutoff();
                ELSIF target = 'core.monitor_event' THEN
                    PERFORM set_config('guardianeye.log_pruning', 'on', true);
                    -- The newest event of each account and person is their current consent, so it stays at any age.
                    DELETE FROM core.monitor_event e WHERE e.created_at < core.log_retention_cutoff()
                        AND EXISTS (SELECT 1 FROM core.monitor_event newer WHERE newer.account_id = e.account_id
                            AND newer.person_id = e.person_id AND newer.sequence > e.sequence);
                ELSE
                    RAISE EXCEPTION 'prune_old_records has no retention period for %', coalesce(target, '(null)');
                END IF;
                GET DIAGNOSTICS removed = ROW_COUNT;
                PERFORM set_config('guardianeye.log_pruning', '', true);
                RETURN removed;
            END;
            $$;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("CoreDbContext");
}
