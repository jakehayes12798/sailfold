using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.Health.Migrations;

/// <summary>The integrity rules of the health schema: one provider per name, one current version per record, matching copied subjects and known status values.</summary>
[DbContext(typeof(HealthDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE UNIQUE INDEX ux_provider_name ON health.provider (lower(btrim(name)));
            -- One current version per record. Deferred to commit, because one save can end a version and make an older one current in either
            -- order, which a unique index would refuse between the two statements.
            ALTER TABLE health.resource ADD CONSTRAINT ex_resource_one_current
                EXCLUDE USING btree (
                    subject_id WITH =,
                    (coalesce(provider_id, '00000000-0000-0000-0000-000000000000'::uuid)) WITH =,
                    resource_type WITH =,
                    fhir_id WITH =)
                WHERE (is_current) DEFERRABLE INITIALLY DEFERRED;
            ALTER TABLE health.ingest_run ADD CONSTRAINT ux_ingest_run_id_subject UNIQUE (id, subject_id);
            ALTER TABLE health.resource ADD CONSTRAINT fk_resource_ingest_run_subject
                FOREIGN KEY (ingest_run_id, subject_id) REFERENCES health.ingest_run (id, subject_id);
            ALTER TABLE health.resource ADD CONSTRAINT fk_resource_fact_claim_subject
                FOREIGN KEY (fact_claim_id, subject_id) REFERENCES core.fact_claim (id, subject_id);
            ALTER TABLE health.connection ADD CONSTRAINT ck_connection_status CHECK (status IN ('active', 'needs-reconnect', 'disconnecting'));
            ALTER TABLE health.ingest_run ADD CONSTRAINT ck_ingest_run_outcome CHECK (outcome IN ('running', 'completed', 'failed'));
            ALTER TABLE health.resource ADD CONSTRAINT ck_resource_source_kind CHECK (source_kind IN ('provider', 'self_reported'));
            ALTER TABLE health.resource ADD CONSTRAINT ck_resource_claim_status CHECK (claim_status IN ('current', 'stopped'));
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE health.resource DROP CONSTRAINT ck_resource_claim_status;
            ALTER TABLE health.resource DROP CONSTRAINT ck_resource_source_kind;
            ALTER TABLE health.ingest_run DROP CONSTRAINT ck_ingest_run_outcome;
            ALTER TABLE health.connection DROP CONSTRAINT ck_connection_status;
            ALTER TABLE health.resource DROP CONSTRAINT fk_resource_fact_claim_subject;
            ALTER TABLE health.resource DROP CONSTRAINT fk_resource_ingest_run_subject;
            ALTER TABLE health.ingest_run DROP CONSTRAINT ux_ingest_run_id_subject;
            ALTER TABLE health.resource DROP CONSTRAINT ex_resource_one_current;
            DROP INDEX health.ux_provider_name;
            """);
}
