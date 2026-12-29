using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.Finance.Migrations;

/// <summary>The integrity rules of the finance schema: one current version per transaction, matching copied subjects and known status values.</summary>
[DbContext(typeof(FinanceDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE UNIQUE INDEX ux_transaction_one_current ON finance.transaction (plaid_transaction_id) WHERE is_current;
            ALTER TABLE finance.plaid_item ADD CONSTRAINT ux_plaid_item_id_subject UNIQUE (id, subject_id);
            ALTER TABLE finance.account ADD CONSTRAINT ux_account_id_subject UNIQUE (id, subject_id);
            ALTER TABLE finance.account ADD CONSTRAINT fk_account_plaid_item_subject
                FOREIGN KEY (plaid_item_id, subject_id) REFERENCES finance.plaid_item (id, subject_id);
            ALTER TABLE finance.ingest_run ADD CONSTRAINT fk_ingest_run_plaid_item_subject
                FOREIGN KEY (plaid_item_id, subject_id) REFERENCES finance.plaid_item (id, subject_id);
            ALTER TABLE finance.investment_holding ADD CONSTRAINT fk_investment_holding_account_subject
                FOREIGN KEY (finance_account_id, subject_id) REFERENCES finance.account (id, subject_id);
            ALTER TABLE finance.transaction ADD CONSTRAINT fk_transaction_account_subject
                FOREIGN KEY (finance_account_id, subject_id) REFERENCES finance.account (id, subject_id);
            ALTER TABLE finance.plaid_item ADD CONSTRAINT ck_plaid_item_status CHECK (status IN ('active', 'needs-reconnect', 'disconnected', 'disconnect-pending'));
            ALTER TABLE finance.ingest_run ADD CONSTRAINT ck_ingest_run_outcome CHECK (outcome IN ('running', 'succeeded', 'failed', 'cancelled'));
            ALTER TABLE finance.recurring_decision ADD CONSTRAINT ck_recurring_decision_status CHECK (status IN ('confirmed', 'dismissed', 'cancelled'));
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE finance.recurring_decision DROP CONSTRAINT ck_recurring_decision_status;
            ALTER TABLE finance.ingest_run DROP CONSTRAINT ck_ingest_run_outcome;
            ALTER TABLE finance.plaid_item DROP CONSTRAINT ck_plaid_item_status;
            ALTER TABLE finance.transaction DROP CONSTRAINT fk_transaction_account_subject;
            ALTER TABLE finance.investment_holding DROP CONSTRAINT fk_investment_holding_account_subject;
            ALTER TABLE finance.ingest_run DROP CONSTRAINT fk_ingest_run_plaid_item_subject;
            ALTER TABLE finance.account DROP CONSTRAINT fk_account_plaid_item_subject;
            ALTER TABLE finance.account DROP CONSTRAINT ux_account_id_subject;
            ALTER TABLE finance.plaid_item DROP CONSTRAINT ux_plaid_item_id_subject;
            DROP INDEX finance.ux_transaction_one_current;
            """);
}
