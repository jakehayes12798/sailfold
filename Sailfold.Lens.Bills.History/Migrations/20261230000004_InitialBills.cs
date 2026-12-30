using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Bills.Migrations;

/// <summary>Creates the bills schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialBills : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS bills;

            CREATE TABLE bills.observations (
                id bigint NOT NULL,
                source text NOT NULL,
                name text NOT NULL,
                amount numeric NOT NULL,
                due_date date,
                payment_url text NOT NULL,
                created_at timestamp with time zone NOT NULL,
                updated_at timestamp with time zone NOT NULL
            );

            ALTER TABLE bills.observations ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
                SEQUENCE NAME bills.observations_id_seq
                START WITH 1
                INCREMENT BY 1
                NO MINVALUE
                NO MAXVALUE
                CACHE 1
            );

            ALTER TABLE ONLY bills.observations
                ADD CONSTRAINT "PK_observations" PRIMARY KEY (id);

            CREATE UNIQUE INDEX "IX_observations_source_amount_due_date" ON bills.observations USING btree (source, amount, due_date) NULLS NOT DISTINCT;

            CREATE INDEX "IX_observations_source_updated_at_id" ON bills.observations USING btree (source, updated_at DESC, id DESC);

            CREATE INDEX "IX_observations_updated_at_id" ON bills.observations USING btree (updated_at DESC, id DESC);
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialBills cannot be reverted: it is the first migration, and reverting it would drop bills.observations and the stored bill history. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
