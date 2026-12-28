using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Data.Migrations;

/// <summary>Removes the household ID columns, household row-level security and what depended on them (ADR-0024).</summary>
public partial class RemoveHouseholdId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdKeyRemoval.DropPolicies(migrationBuilder);

        // Tables written by hand in earlier migrations, which EF Core does not model.
        migrationBuilder.Sql(
            """
            ALTER TABLE core.mobile_session DROP COLUMN "HouseholdId";
            ALTER TABLE core.monitor_event DROP COLUMN "HouseholdId";
            ALTER TABLE core.activity_read_receipt DROP COLUMN "HouseholdId";
            ALTER TABLE core.activity_notification_preference DROP COLUMN "HouseholdId";
            ALTER TABLE core.activity_snooze DROP COLUMN "HouseholdId";
            ALTER TABLE core.push_registration DROP COLUMN "HouseholdId";
            ALTER TABLE core.push_delivery DROP COLUMN "HouseholdId";
            ALTER TABLE core.host_alert DROP COLUMN "HouseholdId";
            ALTER TABLE core.host_alert_delivery DROP COLUMN "HouseholdId";
            ALTER TABLE core.host_alert ADD CONSTRAINT "host_alert_Key_key" UNIQUE ("Key");
            """
        );

        migrationBuilder.DropForeignKey(
            name: "FK_attachment_household_HouseholdId",
            schema: "core",
            table: "attachment");

        migrationBuilder.DropForeignKey(
            name: "FK_attachment_audit_household_HouseholdId",
            schema: "core",
            table: "attachment_audit");

        migrationBuilder.DropForeignKey(
            name: "FK_call_recording_household_HouseholdId",
            schema: "core",
            table: "call_recording");

        migrationBuilder.DropForeignKey(
            name: "FK_call_recording_audit_household_HouseholdId",
            schema: "core",
            table: "call_recording_audit");

        migrationBuilder.DropForeignKey(
            name: "FK_care_reminder_household_HouseholdId",
            schema: "core",
            table: "care_reminder");

        migrationBuilder.DropForeignKey(
            name: "FK_commitment_household_HouseholdId",
            schema: "core",
            table: "commitment");

        migrationBuilder.DropForeignKey(
            name: "FK_commitment_event_household_HouseholdId",
            schema: "core",
            table: "commitment_event");

        migrationBuilder.DropForeignKey(
            name: "FK_connected_mailbox_household_HouseholdId",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropForeignKey(
            name: "FK_connected_service_household_HouseholdId",
            schema: "core",
            table: "connected_service");

        migrationBuilder.DropForeignKey(
            name: "FK_data_subject_household_HouseholdId",
            schema: "core",
            table: "data_subject");

        migrationBuilder.DropForeignKey(
            name: "FK_goal_household_HouseholdId",
            schema: "core",
            table: "goal");

        migrationBuilder.DropForeignKey(
            name: "FK_inbound_event_household_HouseholdId",
            schema: "core",
            table: "inbound_event");

        migrationBuilder.DropForeignKey(
            name: "FK_inbound_webhook_household_HouseholdId",
            schema: "core",
            table: "inbound_webhook");

        migrationBuilder.DropForeignKey(
            name: "FK_named_location_household_HouseholdId",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropForeignKey(
            name: "FK_source_document_household_HouseholdId",
            schema: "core",
            table: "source_document");

        migrationBuilder.DropForeignKey(
            name: "FK_watch_list_entry_household_HouseholdId",
            schema: "core",
            table: "watch_list_entry");

        migrationBuilder.DropIndex(
            name: "IX_watch_list_entry_HouseholdId_TitleKey_Kind_Year",
            schema: "core",
            table: "watch_list_entry");

        migrationBuilder.DropIndex(
            name: "IX_source_document_HouseholdId_Sha256",
            schema: "core",
            table: "source_document");

        migrationBuilder.DropIndex(
            name: "IX_person_account_HouseholdId_Login",
            schema: "core",
            table: "person_account");

        migrationBuilder.DropIndex(
            name: "IX_named_location_HouseholdId_Name",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropIndex(
            name: "IX_named_location_HouseholdId_OwnerPersonId_Name",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropIndex(
            name: "IX_named_location_OwnerPersonId",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropIndex(
            name: "IX_inbound_webhook_HouseholdId",
            schema: "core",
            table: "inbound_webhook");

        migrationBuilder.DropIndex(
            name: "IX_inbound_event_HouseholdId_DeliveryId",
            schema: "core",
            table: "inbound_event");

        migrationBuilder.DropIndex(
            name: "IX_inbound_event_HouseholdId_ReceivedAt",
            schema: "core",
            table: "inbound_event");

        migrationBuilder.DropIndex(
            name: "IX_goal_HouseholdId_OwnerPersonId_TitleKey",
            schema: "core",
            table: "goal");

        migrationBuilder.DropIndex(
            name: "IX_data_subject_HouseholdId_Kind_DisplayName",
            schema: "core",
            table: "data_subject");

        migrationBuilder.DropIndex(
            name: "IX_connected_service_HouseholdId_NameKey",
            schema: "core",
            table: "connected_service");

        migrationBuilder.DropIndex(
            name: "IX_connected_mailbox_HouseholdId_Alias",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropIndex(
            name: "IX_connected_mailbox_HouseholdId_OwnerPersonId_Alias",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropIndex(
            name: "IX_connected_mailbox_OwnerPersonId",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropIndex(
            name: "IX_commitment_event_HouseholdId",
            schema: "core",
            table: "commitment_event");

        migrationBuilder.DropIndex(
            name: "IX_commitment_HouseholdId_OwnerPersonId_TitleKey_DueOn",
            schema: "core",
            table: "commitment");

        migrationBuilder.DropIndex(
            name: "IX_care_reminder_HouseholdId_Domain_EventKey",
            schema: "core",
            table: "care_reminder");

        migrationBuilder.DropIndex(
            name: "IX_call_recording_audit_HouseholdId",
            schema: "core",
            table: "call_recording_audit");

        migrationBuilder.DropIndex(
            name: "IX_call_recording_HouseholdId_Sha256",
            schema: "core",
            table: "call_recording");

        migrationBuilder.DropIndex(
            name: "IX_attachment_audit_HouseholdId",
            schema: "core",
            table: "attachment_audit");

        migrationBuilder.DropIndex(
            name: "IX_attachment_HouseholdId_RecordKind_RecordId_Sha256",
            schema: "core",
            table: "attachment");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "watch_list_entry");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "source_document");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "person_account");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "named_location");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "inbound_webhook");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "inbound_event");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "guardianship");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "goal_share");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "goal_pause");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "goal_check_in");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "goal");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "fact_conflict");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "fact_claim");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "data_subject");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "connected_service");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "connected_mailbox");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "commitment_event");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "commitment");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "care_reminder");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "call_recording_audit");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "call_recording");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "attachment_audit");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "attachment");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "access_log");

        migrationBuilder.DropColumn(
            name: "HouseholdId",
            schema: "core",
            table: "access_grant");

        migrationBuilder.CreateIndex(
            name: "IX_watch_list_entry_TitleKey_Kind_Year",
            schema: "core",
            table: "watch_list_entry",
            columns: new[] { "TitleKey", "Kind", "Year" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_source_document_Sha256",
            schema: "core",
            table: "source_document",
            column: "Sha256",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_person_account_Login",
            schema: "core",
            table: "person_account",
            column: "Login",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_named_location_Name",
            schema: "core",
            table: "named_location",
            column: "Name",
            unique: true,
            filter: "\"IsShared\"");

        migrationBuilder.CreateIndex(
            name: "IX_named_location_OwnerPersonId_Name",
            schema: "core",
            table: "named_location",
            columns: new[] { "OwnerPersonId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_inbound_event_DeliveryId",
            schema: "core",
            table: "inbound_event",
            column: "DeliveryId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_inbound_event_ReceivedAt",
            schema: "core",
            table: "inbound_event",
            column: "ReceivedAt");

        migrationBuilder.CreateIndex(
            name: "IX_goal_OwnerPersonId_TitleKey",
            schema: "core",
            table: "goal",
            columns: new[] { "OwnerPersonId", "TitleKey" },
            unique: true,
            filter: "\"ArchivedOn\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_data_subject_Kind_DisplayName",
            schema: "core",
            table: "data_subject",
            columns: new[] { "Kind", "DisplayName" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_connected_service_NameKey",
            schema: "core",
            table: "connected_service",
            column: "NameKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_connected_mailbox_Alias",
            schema: "core",
            table: "connected_mailbox",
            column: "Alias",
            unique: true,
            filter: "\"IsShared\"");

        migrationBuilder.CreateIndex(
            name: "IX_connected_mailbox_OwnerPersonId_Alias",
            schema: "core",
            table: "connected_mailbox",
            columns: new[] { "OwnerPersonId", "Alias" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_commitment_OwnerPersonId_TitleKey_DueOn",
            schema: "core",
            table: "commitment",
            columns: new[] { "OwnerPersonId", "TitleKey", "DueOn" },
            unique: true,
            filter: "\"Status\" = 'open'")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_care_reminder_Domain_EventKey",
            schema: "core",
            table: "care_reminder",
            columns: new[] { "Domain", "EventKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_call_recording_Sha256",
            schema: "core",
            table: "call_recording",
            column: "Sha256",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_attachment_RecordKind_RecordId_Sha256",
            schema: "core",
            table: "attachment",
            columns: new[] { "RecordKind", "RecordId", "Sha256" },
            unique: true);

        // One household per database (ADR-0002), and so one inbound webhook. EF Core cannot model an index on a constant.
        migrationBuilder.Sql(
            """
            CREATE UNIQUE INDEX ux_household_single_row ON core.household ((true));
            CREATE UNIQUE INDEX ux_inbound_webhook_single_row ON core.inbound_webhook ((true));
            """
        );

        HouseholdKeyRemoval.DropFunctionIfUnused(migrationBuilder);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw HouseholdKeyRemoval.CannotRevert(nameof(RemoveHouseholdId));
}
