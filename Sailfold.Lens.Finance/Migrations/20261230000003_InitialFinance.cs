using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Finance.Migrations;

/// <summary>Creates the finance schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialFinance : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS finance;

            CREATE FUNCTION finance.reject_change_log_mutation() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                RAISE EXCEPTION 'finance.change_log is append-only; % is not permitted', TG_OP;
                RETURN NULL;
            END;
            $$;

            CREATE TABLE finance.account (
                id uuid CONSTRAINT "account_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "account_SubjectId_not_null" NOT NULL,
                plaid_item_id uuid CONSTRAINT "account_PlaidItemId_not_null" NOT NULL,
                plaid_account_id character varying(100) CONSTRAINT "account_PlaidAccountId_not_null" NOT NULL,
                name character varying(200) CONSTRAINT "account_Name_not_null" NOT NULL,
                official_name character varying(200),
                mask character varying(20),
                type character varying(50) CONSTRAINT "account_Type_not_null" NOT NULL,
                subtype character varying(50),
                current_balance numeric(18,2),
                available_balance numeric(18,2),
                iso_currency_code character varying(10),
                updated_at timestamp with time zone CONSTRAINT "account_UpdatedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE finance.change_log (
                id uuid CONSTRAINT "change_log_Id_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "change_log_At_not_null" NOT NULL,
                action character varying(20) CONSTRAINT "change_log_Action_not_null" NOT NULL,
                kind character varying(50) CONSTRAINT "change_log_Kind_not_null" NOT NULL,
                record_id uuid CONSTRAINT "change_log_RecordId_not_null" NOT NULL,
                subject_id uuid,
                before jsonb,
                after jsonb,
                actor character varying(400) CONSTRAINT "change_log_Actor_not_null" NOT NULL,
                origin character varying(20) CONSTRAINT "change_log_Origin_not_null" NOT NULL,
                request_id character varying(100) CONSTRAINT "change_log_RequestId_not_null" NOT NULL
            );

            CREATE TABLE finance.credit_report (
                id uuid CONSTRAINT "credit_report_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "credit_report_SubjectId_not_null" NOT NULL,
                bureau character varying(20) CONSTRAINT "credit_report_Bureau_not_null" NOT NULL,
                report_date date CONSTRAINT "credit_report_ReportDate_not_null" NOT NULL,
                page_count integer CONSTRAINT "credit_report_PageCount_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "credit_report_ImportedAt_not_null" NOT NULL,
                content_hash character varying(64) CONSTRAINT "credit_report_ContentHash_not_null" NOT NULL,
                extracted_pages jsonb CONSTRAINT "credit_report_ExtractedPages_not_null" NOT NULL,
                structured_sections jsonb CONSTRAINT "credit_report_StructuredSections_not_null" NOT NULL,
                liabilities_indexed boolean DEFAULT false CONSTRAINT "credit_report_LiabilitiesIndexed_not_null" NOT NULL,
                source_pdf_sha256 character varying(64),
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE finance.ingest_run (
                id uuid CONSTRAINT "ingest_run_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "ingest_run_SubjectId_not_null" NOT NULL,
                plaid_item_id uuid CONSTRAINT "ingest_run_PlaidItemId_not_null" NOT NULL,
                started_at timestamp with time zone CONSTRAINT "ingest_run_StartedAt_not_null" NOT NULL,
                finished_at timestamp with time zone,
                outcome character varying(20) CONSTRAINT "ingest_run_Outcome_not_null" NOT NULL,
                added integer CONSTRAINT "ingest_run_Added_not_null" NOT NULL,
                modified integer CONSTRAINT "ingest_run_Modified_not_null" NOT NULL,
                removed integer CONSTRAINT "ingest_run_Removed_not_null" NOT NULL,
                warnings jsonb CONSTRAINT "ingest_run_Warnings_not_null" NOT NULL,
                actor character varying(400) CONSTRAINT "ingest_run_Actor_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_ingest_run_outcome CHECK ((outcome IN ('running', 'succeeded', 'failed', 'cancelled')))
            );

            CREATE TABLE finance.investment_holding (
                id uuid CONSTRAINT "investment_holding_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "investment_holding_SubjectId_not_null" NOT NULL,
                finance_account_id uuid CONSTRAINT "investment_holding_FinanceAccountId_not_null" NOT NULL,
                plaid_security_id character varying(100) CONSTRAINT "investment_holding_PlaidSecurityId_not_null" NOT NULL,
                name character varying(200),
                ticker character varying(50),
                security_type character varying(50),
                quantity numeric(28,10),
                price numeric(28,10),
                price_as_of date,
                market_value numeric(18,2),
                iso_currency_code character varying(10),
                updated_at timestamp with time zone CONSTRAINT "investment_holding_UpdatedAt_not_null" NOT NULL,
                removed_at timestamp with time zone,
                created_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE finance.liability (
                id uuid CONSTRAINT "liability_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "liability_SubjectId_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE finance.liability_observation (
                id uuid CONSTRAINT "liability_observation_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "liability_observation_SubjectId_not_null" NOT NULL,
                credit_report_id uuid CONSTRAINT "liability_observation_CreditReportId_not_null" NOT NULL,
                source_position integer CONSTRAINT "liability_observation_SourcePosition_not_null" NOT NULL,
                liability_id uuid,
                creditor_key character varying(200) CONSTRAINT "liability_observation_CreditorKey_not_null" NOT NULL,
                "values" jsonb CONSTRAINT "liability_observation_Values_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE finance.plaid_item (
                id uuid CONSTRAINT "plaid_item_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "plaid_item_SubjectId_not_null" NOT NULL,
                item_id character varying(100) CONSTRAINT "plaid_item_ItemId_not_null" NOT NULL,
                access_token_secret_id character varying(100) CONSTRAINT "plaid_item_AccessTokenSecretId_not_null" NOT NULL,
                institution_name character varying(200) CONSTRAINT "plaid_item_InstitutionName_not_null" NOT NULL,
                status character varying(20) DEFAULT 'active'::character varying CONSTRAINT "plaid_item_Status_not_null" NOT NULL,
                cursor character varying(2000),
                connected_at timestamp with time zone CONSTRAINT "plaid_item_ConnectedAt_not_null" NOT NULL,
                last_synced_at timestamp with time zone,
                last_error character varying(1000),
                investments boolean DEFAULT false CONSTRAINT "plaid_item_Investments_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_plaid_item_status CHECK ((status IN ('active', 'needs-reconnect', 'disconnected', 'disconnect-pending')))
            );

            CREATE TABLE finance.recurring_decision (
                id uuid CONSTRAINT "recurring_decision_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "recurring_decision_SubjectId_not_null" NOT NULL,
                series_id character varying(32) CONSTRAINT "recurring_decision_SeriesId_not_null" NOT NULL,
                status character varying(20),
                display_name character varying(100),
                cadence character varying(20),
                cancelled_on date,
                merged_into_series_id character varying(32),
                updated_at timestamp with time zone CONSTRAINT "recurring_decision_UpdatedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_recurring_decision_status CHECK ((status IN ('confirmed', 'dismissed', 'cancelled')))
            );

            CREATE TABLE finance.transaction (
                id uuid CONSTRAINT "finance_transaction_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "finance_transaction_SubjectId_not_null" NOT NULL,
                finance_account_id uuid CONSTRAINT "finance_transaction_FinanceAccountId_not_null" NOT NULL,
                plaid_transaction_id character varying(100) CONSTRAINT "finance_transaction_PlaidTransactionId_not_null" NOT NULL,
                version integer CONSTRAINT "finance_transaction_Version_not_null" NOT NULL,
                is_current boolean CONSTRAINT "finance_transaction_IsCurrent_not_null" NOT NULL,
                amount numeric(18,2) CONSTRAINT "finance_transaction_Amount_not_null" NOT NULL,
                iso_currency_code character varying(10),
                date date CONSTRAINT "finance_transaction_Date_not_null" NOT NULL,
                authorized_date date,
                merchant_name character varying(200),
                name character varying(200) CONSTRAINT "finance_transaction_Name_not_null" NOT NULL,
                category_primary character varying(100),
                category_detailed character varying(100),
                pending boolean CONSTRAINT "finance_transaction_Pending_not_null" NOT NULL,
                ingest_run_id uuid CONSTRAINT "finance_transaction_IngestRunId_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "finance_transaction_IngestedAt_not_null" NOT NULL,
                superseded_at timestamp with time zone,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            ALTER TABLE ONLY finance.change_log
                ADD CONSTRAINT "PK_change_log" PRIMARY KEY (id);

            ALTER TABLE ONLY finance.plaid_item
                ADD CONSTRAINT "PK_plaid_item" PRIMARY KEY (id);

            ALTER TABLE ONLY finance.account
                ADD CONSTRAINT "PK_account" PRIMARY KEY (id);

            ALTER TABLE ONLY finance.ingest_run
                ADD CONSTRAINT "PK_ingest_run" PRIMARY KEY (id);

            ALTER TABLE ONLY finance.transaction
                ADD CONSTRAINT "PK_transaction" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_account_plaid_account_id" ON finance.account USING btree (plaid_account_id);

            CREATE INDEX "IX_account_plaid_item_id" ON finance.account USING btree (plaid_item_id);

            CREATE INDEX "IX_account_subject_id" ON finance.account USING btree (subject_id);

            CREATE INDEX "IX_change_log_created_at" ON finance.change_log USING btree (created_at);

            CREATE INDEX "IX_transaction_finance_account_id_is_current_date" ON finance.transaction USING btree (finance_account_id, is_current, date);

            CREATE INDEX "IX_transaction_ingest_run_id" ON finance.transaction USING btree (ingest_run_id);

            CREATE UNIQUE INDEX "IX_transaction_plaid_transaction_id_version" ON finance.transaction USING btree (plaid_transaction_id, version);

            CREATE INDEX "IX_transaction_subject_id" ON finance.transaction USING btree (subject_id);

            CREATE INDEX "IX_ingest_run_plaid_item_id_started_at" ON finance.ingest_run USING btree (plaid_item_id, started_at);

            CREATE INDEX "IX_ingest_run_subject_id" ON finance.ingest_run USING btree (subject_id);

            CREATE UNIQUE INDEX "IX_plaid_item_item_id" ON finance.plaid_item USING btree (item_id);

            CREATE INDEX "IX_plaid_item_subject_id" ON finance.plaid_item USING btree (subject_id);

            ALTER TABLE ONLY finance.credit_report
                ADD CONSTRAINT "PK_credit_report" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_credit_report_subject_id_content_hash" ON finance.credit_report USING btree (subject_id, content_hash);

            CREATE INDEX "IX_credit_report_subject_id_report_date" ON finance.credit_report USING btree (subject_id, report_date);

            ALTER TABLE ONLY finance.liability
                ADD CONSTRAINT "PK_liability" PRIMARY KEY (id);

            ALTER TABLE ONLY finance.liability_observation
                ADD CONSTRAINT "PK_liability_observation" PRIMARY KEY (id);

            CREATE INDEX "IX_liability_subject_id" ON finance.liability USING btree (subject_id);

            CREATE UNIQUE INDEX "IX_liability_observation_credit_report_id_liability_id" ON finance.liability_observation USING btree (credit_report_id, liability_id);

            CREATE UNIQUE INDEX "IX_liability_observation_credit_report_id_source_position" ON finance.liability_observation USING btree (credit_report_id, source_position);

            CREATE INDEX "IX_liability_observation_subject_id" ON finance.liability_observation USING btree (subject_id);

            ALTER TABLE ONLY finance.investment_holding
                ADD CONSTRAINT "PK_investment_holding" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_investment_holding_finance_account_id_plaid_security_id" ON finance.investment_holding USING btree (finance_account_id, plaid_security_id);

            CREATE INDEX "IX_investment_holding_subject_id" ON finance.investment_holding USING btree (subject_id);

            ALTER TABLE ONLY finance.recurring_decision
                ADD CONSTRAINT "PK_recurring_decision" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_recurring_decision_subject_id_series_id" ON finance.recurring_decision USING btree (subject_id, series_id);

            ALTER TABLE ONLY finance.liability
                ADD CONSTRAINT "AK_liability_id_subject_id" UNIQUE (id, subject_id);

            ALTER TABLE ONLY finance.credit_report
                ADD CONSTRAINT "AK_credit_report_id_subject_id" UNIQUE (id, subject_id);

            CREATE INDEX "IX_liability_observation_credit_report_id_subject_id" ON finance.liability_observation USING btree (credit_report_id, subject_id);

            CREATE INDEX "IX_liability_observation_liability_id_subject_id" ON finance.liability_observation USING btree (liability_id, subject_id);

            CREATE UNIQUE INDEX ux_transaction_one_current ON finance.transaction USING btree (plaid_transaction_id) WHERE is_current;

            ALTER TABLE ONLY finance.plaid_item
                ADD CONSTRAINT ux_plaid_item_id_subject UNIQUE (id, subject_id);

            ALTER TABLE ONLY finance.account
                ADD CONSTRAINT ux_account_id_subject UNIQUE (id, subject_id);

            CREATE TRIGGER change_log_no_truncate BEFORE TRUNCATE ON finance.change_log FOR EACH STATEMENT EXECUTE FUNCTION finance.reject_change_log_mutation();

            CREATE TRIGGER change_log_no_update_or_delete BEFORE DELETE OR UPDATE ON finance.change_log FOR EACH ROW EXECUTE FUNCTION finance.reject_change_log_mutation();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON finance.credit_report FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON finance.ingest_run FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON finance.liability FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON finance.liability_observation FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON finance.plaid_item FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON finance.transaction FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            ALTER TABLE ONLY finance.plaid_item
                ADD CONSTRAINT "FK_plaid_item_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.account
                ADD CONSTRAINT "FK_account_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.account
                ADD CONSTRAINT "FK_account_plaid_item_plaid_item_id" FOREIGN KEY (plaid_item_id) REFERENCES finance.plaid_item(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.ingest_run
                ADD CONSTRAINT "FK_ingest_run_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.ingest_run
                ADD CONSTRAINT "FK_ingest_run_plaid_item_plaid_item_id" FOREIGN KEY (plaid_item_id) REFERENCES finance.plaid_item(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.transaction
                ADD CONSTRAINT "FK_transaction_account_finance_account_id" FOREIGN KEY (finance_account_id) REFERENCES finance.account(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.transaction
                ADD CONSTRAINT "FK_transaction_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.transaction
                ADD CONSTRAINT "FK_transaction_ingest_run_ingest_run_id" FOREIGN KEY (ingest_run_id) REFERENCES finance.ingest_run(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.credit_report
                ADD CONSTRAINT "FK_credit_report_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.liability
                ADD CONSTRAINT "FK_liability_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.investment_holding
                ADD CONSTRAINT "FK_investment_holding_account_finance_account_id" FOREIGN KEY (finance_account_id) REFERENCES finance.account(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.investment_holding
                ADD CONSTRAINT "FK_investment_holding_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.recurring_decision
                ADD CONSTRAINT "FK_recurring_decision_data_subject_subject_id" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.liability_observation
                ADD CONSTRAINT "FK_liability_observation_credit_report_credit_report_id_subjec~" FOREIGN KEY (credit_report_id, subject_id) REFERENCES finance.credit_report(id, subject_id) ON DELETE CASCADE;

            ALTER TABLE ONLY finance.liability_observation
                ADD CONSTRAINT "FK_liability_observation_liability_liability_id_subject_id" FOREIGN KEY (liability_id, subject_id) REFERENCES finance.liability(id, subject_id) ON DELETE RESTRICT;

            ALTER TABLE ONLY finance.account
                ADD CONSTRAINT fk_account_plaid_item_subject FOREIGN KEY (plaid_item_id, subject_id) REFERENCES finance.plaid_item(id, subject_id);

            ALTER TABLE ONLY finance.ingest_run
                ADD CONSTRAINT fk_ingest_run_plaid_item_subject FOREIGN KEY (plaid_item_id, subject_id) REFERENCES finance.plaid_item(id, subject_id);

            ALTER TABLE ONLY finance.investment_holding
                ADD CONSTRAINT fk_investment_holding_account_subject FOREIGN KEY (finance_account_id, subject_id) REFERENCES finance.account(id, subject_id);

            ALTER TABLE ONLY finance.transaction
                ADD CONSTRAINT fk_transaction_account_subject FOREIGN KEY (finance_account_id, subject_id) REFERENCES finance.account(id, subject_id);
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialFinance cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
