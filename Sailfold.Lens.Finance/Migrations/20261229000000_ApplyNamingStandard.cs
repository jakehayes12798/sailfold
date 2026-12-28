using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Finance.Migrations;

/// <summary>Renames the <c>finance</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
public partial class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(
            name: "finance_transaction",
            schema: "finance",
            newName: "transaction",
            newSchema: "finance");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "finance",
            table: "recurring_decision",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Cadence",
            schema: "finance",
            table: "recurring_decision",
            newName: "cadence");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "recurring_decision",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "UpdatedAt",
            schema: "finance",
            table: "recurring_decision",
            newName: "updated_at");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "recurring_decision",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SeriesId",
            schema: "finance",
            table: "recurring_decision",
            newName: "series_id");

        migrationBuilder.RenameColumn(
            name: "MergedIntoSeriesId",
            schema: "finance",
            table: "recurring_decision",
            newName: "merged_into_series_id");

        migrationBuilder.RenameColumn(
            name: "DisplayName",
            schema: "finance",
            table: "recurring_decision",
            newName: "display_name");

        migrationBuilder.RenameColumn(
            name: "CancelledOn",
            schema: "finance",
            table: "recurring_decision",
            newName: "cancelled_on");

        migrationBuilder.RenameIndex(
            name: "IX_recurring_decision_SubjectId_SeriesId",
            schema: "finance",
            table: "recurring_decision",
            newName: "IX_recurring_decision_subject_id_series_id");

        migrationBuilder.RenameColumn(
            name: "Status",
            schema: "finance",
            table: "plaid_item",
            newName: "status");

        migrationBuilder.RenameColumn(
            name: "Investments",
            schema: "finance",
            table: "plaid_item",
            newName: "investments");

        migrationBuilder.RenameColumn(
            name: "Cursor",
            schema: "finance",
            table: "plaid_item",
            newName: "cursor");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "plaid_item",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "plaid_item",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "LastSyncedAt",
            schema: "finance",
            table: "plaid_item",
            newName: "last_synced_at");

        migrationBuilder.RenameColumn(
            name: "LastError",
            schema: "finance",
            table: "plaid_item",
            newName: "last_error");

        migrationBuilder.RenameColumn(
            name: "ItemId",
            schema: "finance",
            table: "plaid_item",
            newName: "item_id");

        migrationBuilder.RenameColumn(
            name: "InstitutionName",
            schema: "finance",
            table: "plaid_item",
            newName: "institution_name");

        migrationBuilder.RenameColumn(
            name: "ConnectedAt",
            schema: "finance",
            table: "plaid_item",
            newName: "connected_at");

        migrationBuilder.RenameColumn(
            name: "AccessTokenSecretId",
            schema: "finance",
            table: "plaid_item",
            newName: "access_token_secret_id");

        migrationBuilder.RenameIndex(
            name: "IX_plaid_item_SubjectId",
            schema: "finance",
            table: "plaid_item",
            newName: "IX_plaid_item_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_plaid_item_ItemId",
            schema: "finance",
            table: "plaid_item",
            newName: "IX_plaid_item_item_id");

        migrationBuilder.RenameColumn(
            name: "Values",
            schema: "finance",
            table: "liability_observation",
            newName: "values");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "liability_observation",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "liability_observation",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SourcePosition",
            schema: "finance",
            table: "liability_observation",
            newName: "source_position");

        migrationBuilder.RenameColumn(
            name: "LiabilityId",
            schema: "finance",
            table: "liability_observation",
            newName: "liability_id");

        migrationBuilder.RenameColumn(
            name: "CreditorKey",
            schema: "finance",
            table: "liability_observation",
            newName: "creditor_key");

        migrationBuilder.RenameColumn(
            name: "CreditReportId",
            schema: "finance",
            table: "liability_observation",
            newName: "credit_report_id");

        migrationBuilder.RenameIndex(
            name: "IX_liability_observation_SubjectId",
            schema: "finance",
            table: "liability_observation",
            newName: "IX_liability_observation_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_liability_observation_LiabilityId_SubjectId",
            schema: "finance",
            table: "liability_observation",
            newName: "IX_liability_observation_liability_id_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_liability_observation_CreditReportId_SubjectId",
            schema: "finance",
            table: "liability_observation",
            newName: "IX_liability_observation_credit_report_id_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_liability_observation_CreditReportId_SourcePosition",
            schema: "finance",
            table: "liability_observation",
            newName: "IX_liability_observation_credit_report_id_source_position");

        migrationBuilder.RenameIndex(
            name: "IX_liability_observation_CreditReportId_LiabilityId",
            schema: "finance",
            table: "liability_observation",
            newName: "IX_liability_observation_credit_report_id_liability_id");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "liability",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "liability",
            newName: "subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_liability_SubjectId",
            schema: "finance",
            table: "liability",
            newName: "IX_liability_subject_id");

        migrationBuilder.RenameColumn(
            name: "Ticker",
            schema: "finance",
            table: "investment_holding",
            newName: "ticker");

        migrationBuilder.RenameColumn(
            name: "Quantity",
            schema: "finance",
            table: "investment_holding",
            newName: "quantity");

        migrationBuilder.RenameColumn(
            name: "Price",
            schema: "finance",
            table: "investment_holding",
            newName: "price");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "finance",
            table: "investment_holding",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "investment_holding",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "UpdatedAt",
            schema: "finance",
            table: "investment_holding",
            newName: "updated_at");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "investment_holding",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "SecurityType",
            schema: "finance",
            table: "investment_holding",
            newName: "security_type");

        migrationBuilder.RenameColumn(
            name: "RemovedAt",
            schema: "finance",
            table: "investment_holding",
            newName: "removed_at");

        migrationBuilder.RenameColumn(
            name: "PriceAsOf",
            schema: "finance",
            table: "investment_holding",
            newName: "price_as_of");

        migrationBuilder.RenameColumn(
            name: "PlaidSecurityId",
            schema: "finance",
            table: "investment_holding",
            newName: "plaid_security_id");

        migrationBuilder.RenameColumn(
            name: "MarketValue",
            schema: "finance",
            table: "investment_holding",
            newName: "market_value");

        migrationBuilder.RenameColumn(
            name: "IsoCurrencyCode",
            schema: "finance",
            table: "investment_holding",
            newName: "iso_currency_code");

        migrationBuilder.RenameColumn(
            name: "FinanceAccountId",
            schema: "finance",
            table: "investment_holding",
            newName: "finance_account_id");

        migrationBuilder.RenameIndex(
            name: "IX_investment_holding_SubjectId",
            schema: "finance",
            table: "investment_holding",
            newName: "IX_investment_holding_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_investment_holding_FinanceAccountId_PlaidSecurityId",
            schema: "finance",
            table: "investment_holding",
            newName: "IX_investment_holding_finance_account_id_plaid_security_id");

        migrationBuilder.RenameColumn(
            name: "Warnings",
            schema: "finance",
            table: "ingest_run",
            newName: "warnings");

        migrationBuilder.RenameColumn(
            name: "Removed",
            schema: "finance",
            table: "ingest_run",
            newName: "removed");

        migrationBuilder.RenameColumn(
            name: "Outcome",
            schema: "finance",
            table: "ingest_run",
            newName: "outcome");

        migrationBuilder.RenameColumn(
            name: "Modified",
            schema: "finance",
            table: "ingest_run",
            newName: "modified");

        migrationBuilder.RenameColumn(
            name: "Added",
            schema: "finance",
            table: "ingest_run",
            newName: "added");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "finance",
            table: "ingest_run",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "ingest_run",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "ingest_run",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "StartedAt",
            schema: "finance",
            table: "ingest_run",
            newName: "started_at");

        migrationBuilder.RenameColumn(
            name: "PlaidItemId",
            schema: "finance",
            table: "ingest_run",
            newName: "plaid_item_id");

        migrationBuilder.RenameColumn(
            name: "FinishedAt",
            schema: "finance",
            table: "ingest_run",
            newName: "finished_at");

        migrationBuilder.RenameIndex(
            name: "IX_ingest_run_SubjectId",
            schema: "finance",
            table: "ingest_run",
            newName: "IX_ingest_run_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_ingest_run_PlaidItemId_StartedAt",
            schema: "finance",
            table: "ingest_run",
            newName: "IX_ingest_run_plaid_item_id_started_at");

        migrationBuilder.RenameColumn(
            name: "Bureau",
            schema: "finance",
            table: "credit_report",
            newName: "bureau");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "credit_report",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "credit_report",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "StructuredSections",
            schema: "finance",
            table: "credit_report",
            newName: "structured_sections");

        migrationBuilder.RenameColumn(
            name: "SourcePdfSha256",
            schema: "finance",
            table: "credit_report",
            newName: "source_pdf_sha256");

        migrationBuilder.RenameColumn(
            name: "ReportDate",
            schema: "finance",
            table: "credit_report",
            newName: "report_date");

        migrationBuilder.RenameColumn(
            name: "PageCount",
            schema: "finance",
            table: "credit_report",
            newName: "page_count");

        migrationBuilder.RenameColumn(
            name: "LiabilitiesIndexed",
            schema: "finance",
            table: "credit_report",
            newName: "liabilities_indexed");

        migrationBuilder.RenameColumn(
            name: "ImportedAt",
            schema: "finance",
            table: "credit_report",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "ExtractedPages",
            schema: "finance",
            table: "credit_report",
            newName: "extracted_pages");

        migrationBuilder.RenameColumn(
            name: "ContentHash",
            schema: "finance",
            table: "credit_report",
            newName: "content_hash");

        migrationBuilder.RenameIndex(
            name: "IX_credit_report_SubjectId_ReportDate",
            schema: "finance",
            table: "credit_report",
            newName: "IX_credit_report_subject_id_report_date");

        migrationBuilder.RenameIndex(
            name: "IX_credit_report_SubjectId_ContentHash",
            schema: "finance",
            table: "credit_report",
            newName: "IX_credit_report_subject_id_content_hash");

        migrationBuilder.RenameColumn(
            name: "Origin",
            schema: "finance",
            table: "change_log",
            newName: "origin");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "finance",
            table: "change_log",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Before",
            schema: "finance",
            table: "change_log",
            newName: "before");

        migrationBuilder.RenameColumn(
            name: "After",
            schema: "finance",
            table: "change_log",
            newName: "after");

        migrationBuilder.RenameColumn(
            name: "Actor",
            schema: "finance",
            table: "change_log",
            newName: "actor");

        migrationBuilder.RenameColumn(
            name: "Action",
            schema: "finance",
            table: "change_log",
            newName: "action");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "change_log",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "change_log",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "RequestId",
            schema: "finance",
            table: "change_log",
            newName: "request_id");

        migrationBuilder.RenameColumn(
            name: "RecordId",
            schema: "finance",
            table: "change_log",
            newName: "record_id");

        migrationBuilder.RenameColumn(
            name: "At",
            schema: "finance",
            table: "change_log",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_change_log_At",
            schema: "finance",
            table: "change_log",
            newName: "IX_change_log_created_at");

        migrationBuilder.RenameColumn(
            name: "Type",
            schema: "finance",
            table: "account",
            newName: "type");

        migrationBuilder.RenameColumn(
            name: "Subtype",
            schema: "finance",
            table: "account",
            newName: "subtype");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "finance",
            table: "account",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Mask",
            schema: "finance",
            table: "account",
            newName: "mask");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "account",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "UpdatedAt",
            schema: "finance",
            table: "account",
            newName: "updated_at");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "account",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "PlaidItemId",
            schema: "finance",
            table: "account",
            newName: "plaid_item_id");

        migrationBuilder.RenameColumn(
            name: "PlaidAccountId",
            schema: "finance",
            table: "account",
            newName: "plaid_account_id");

        migrationBuilder.RenameColumn(
            name: "OfficialName",
            schema: "finance",
            table: "account",
            newName: "official_name");

        migrationBuilder.RenameColumn(
            name: "IsoCurrencyCode",
            schema: "finance",
            table: "account",
            newName: "iso_currency_code");

        migrationBuilder.RenameColumn(
            name: "CurrentBalance",
            schema: "finance",
            table: "account",
            newName: "current_balance");

        migrationBuilder.RenameColumn(
            name: "AvailableBalance",
            schema: "finance",
            table: "account",
            newName: "available_balance");

        migrationBuilder.RenameIndex(
            name: "IX_account_SubjectId",
            schema: "finance",
            table: "account",
            newName: "IX_account_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_account_PlaidItemId",
            schema: "finance",
            table: "account",
            newName: "IX_account_plaid_item_id");

        migrationBuilder.RenameIndex(
            name: "IX_account_PlaidAccountId",
            schema: "finance",
            table: "account",
            newName: "IX_account_plaid_account_id");

        migrationBuilder.RenameColumn(
            name: "Version",
            schema: "finance",
            table: "transaction",
            newName: "version");

        migrationBuilder.RenameColumn(
            name: "Pending",
            schema: "finance",
            table: "transaction",
            newName: "pending");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "finance",
            table: "transaction",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Date",
            schema: "finance",
            table: "transaction",
            newName: "date");

        migrationBuilder.RenameColumn(
            name: "Amount",
            schema: "finance",
            table: "transaction",
            newName: "amount");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "finance",
            table: "transaction",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "SupersededAt",
            schema: "finance",
            table: "transaction",
            newName: "superseded_at");

        migrationBuilder.RenameColumn(
            name: "SubjectId",
            schema: "finance",
            table: "transaction",
            newName: "subject_id");

        migrationBuilder.RenameColumn(
            name: "PlaidTransactionId",
            schema: "finance",
            table: "transaction",
            newName: "plaid_transaction_id");

        migrationBuilder.RenameColumn(
            name: "MerchantName",
            schema: "finance",
            table: "transaction",
            newName: "merchant_name");

        migrationBuilder.RenameColumn(
            name: "IsoCurrencyCode",
            schema: "finance",
            table: "transaction",
            newName: "iso_currency_code");

        migrationBuilder.RenameColumn(
            name: "IsCurrent",
            schema: "finance",
            table: "transaction",
            newName: "is_current");

        migrationBuilder.RenameColumn(
            name: "IngestedAt",
            schema: "finance",
            table: "transaction",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "IngestRunId",
            schema: "finance",
            table: "transaction",
            newName: "ingest_run_id");

        migrationBuilder.RenameColumn(
            name: "FinanceAccountId",
            schema: "finance",
            table: "transaction",
            newName: "finance_account_id");

        migrationBuilder.RenameColumn(
            name: "CategoryPrimary",
            schema: "finance",
            table: "transaction",
            newName: "category_primary");

        migrationBuilder.RenameColumn(
            name: "CategoryDetailed",
            schema: "finance",
            table: "transaction",
            newName: "category_detailed");

        migrationBuilder.RenameColumn(
            name: "AuthorizedDate",
            schema: "finance",
            table: "transaction",
            newName: "authorized_date");

        migrationBuilder.RenameIndex(
            name: "IX_finance_transaction_SubjectId",
            schema: "finance",
            table: "transaction",
            newName: "IX_transaction_subject_id");

        migrationBuilder.RenameIndex(
            name: "IX_finance_transaction_PlaidTransactionId_Version",
            schema: "finance",
            table: "transaction",
            newName: "IX_transaction_plaid_transaction_id_version");

        migrationBuilder.RenameIndex(
            name: "IX_finance_transaction_IngestRunId",
            schema: "finance",
            table: "transaction",
            newName: "IX_transaction_ingest_run_id");

        migrationBuilder.RenameIndex(
            name: "IX_finance_transaction_FinanceAccountId_IsCurrent_Date",
            schema: "finance",
            table: "transaction",
            newName: "IX_transaction_finance_account_id_is_current_date");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "recurring_decision",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "plaid_item",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "finance",
            table: "plaid_item",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "liability_observation",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "finance",
            table: "liability_observation",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "liability",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "finance",
            table: "liability",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "investment_holding",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "ingest_run",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "finance",
            table: "ingest_run",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "finance",
            table: "credit_report",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "finance",
            table: "account",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "finance",
            table: "transaction",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        // Renaming keeps each constraint and index in place; PostgreSQL rewrites index predicates, checks and generated columns itself.
        NamingMigration.RenameConstraint(migrationBuilder, "finance.account", "FK_account_data_subject_SubjectId", "FK_account_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.account", "FK_account_plaid_item_PlaidItemId", "FK_account_plaid_item_plaid_item_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.credit_report", "FK_credit_report_data_subject_SubjectId", "FK_credit_report_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.transaction", "FK_finance_transaction_account_FinanceAccountId", "FK_transaction_account_finance_account_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.transaction", "FK_finance_transaction_data_subject_SubjectId", "FK_transaction_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.transaction", "FK_finance_transaction_ingest_run_IngestRunId", "FK_transaction_ingest_run_ingest_run_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.ingest_run", "FK_ingest_run_data_subject_SubjectId", "FK_ingest_run_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.ingest_run", "FK_ingest_run_plaid_item_PlaidItemId", "FK_ingest_run_plaid_item_plaid_item_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.investment_holding", "FK_investment_holding_account_FinanceAccountId", "FK_investment_holding_account_finance_account_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.investment_holding", "FK_investment_holding_data_subject_SubjectId", "FK_investment_holding_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.liability", "FK_liability_data_subject_SubjectId", "FK_liability_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.liability_observation", "FK_liability_observation_credit_report_CreditReportId_SubjectId", "FK_liability_observation_credit_report_credit_report_id_subjec~");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.liability_observation", "FK_liability_observation_liability_LiabilityId_SubjectId", "FK_liability_observation_liability_liability_id_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.plaid_item", "FK_plaid_item_data_subject_SubjectId", "FK_plaid_item_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.recurring_decision", "FK_recurring_decision_data_subject_SubjectId", "FK_recurring_decision_data_subject_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.transaction", "PK_finance_transaction", "PK_transaction");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.liability", "AK_liability_Id_SubjectId", "AK_liability_id_subject_id");
        NamingMigration.RenameConstraint(migrationBuilder, "finance.credit_report", "AK_credit_report_Id_SubjectId", "AK_credit_report_id_subject_id");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "finance.account", "updated_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "finance.ingest_run", "started_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "finance.investment_holding", "updated_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "finance.plaid_item", "connected_at");
        NamingMigration.BackfillCreatedAt(migrationBuilder, "finance.recurring_decision", "updated_at");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "finance.credit_report",
            "finance.ingest_run",
            "finance.liability",
            "finance.liability_observation",
            "finance.plaid_item",
            "finance.transaction");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("FinanceDbContext");
}
