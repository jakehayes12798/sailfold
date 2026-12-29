using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Bills.Migrations;

/// <summary>
/// Creates <c>bills.observations</c>. It is written by hand because releases before the <c>bills</c> schema had a migration history
/// already made the table: such a table keeps its rows and ends up with the same columns, keys and indexes as a new one.
/// </summary>
public partial class InitialBills : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS bills;
            CREATE TABLE IF NOT EXISTS bills.observations (
                id bigint GENERATED ALWAYS AS IDENTITY,
                source text NOT NULL,
                name text NOT NULL,
                amount numeric NOT NULL,
                due_date date,
                payment_url text NOT NULL,
                created_at timestamptz NOT NULL,
                updated_at timestamptz NOT NULL,
                CONSTRAINT "PK_observations" PRIMARY KEY (id)
            );
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM information_schema.columns
                           WHERE table_schema = 'bills' AND table_name = 'observations' AND column_name = 'first_fetched_at') THEN
                    ALTER TABLE bills.observations RENAME COLUMN first_fetched_at TO created_at;
                    ALTER TABLE bills.observations RENAME COLUMN fetched_at TO updated_at;
                END IF;
                IF EXISTS (SELECT 1 FROM pg_constraint
                           WHERE conrelid = 'bills.observations'::regclass AND conname = 'observations_pkey') THEN
                    ALTER TABLE bills.observations RENAME CONSTRAINT observations_pkey TO "PK_observations";
                END IF;
            END $$;
            -- The earlier unique constraint and indexes give way to the ones EF Core names.
            ALTER TABLE bills.observations DROP CONSTRAINT IF EXISTS observations_source_amount_due_date_key;
            DROP INDEX IF EXISTS bills.ix_bills_observations_fetched, bills.ix_bills_observations_source_fetched;
            CREATE UNIQUE INDEX "IX_observations_source_amount_due_date"
                ON bills.observations (source, amount, due_date) NULLS NOT DISTINCT;
            CREATE INDEX "IX_observations_source_updated_at_id"
                ON bills.observations (source, updated_at DESC, id DESC);
            CREATE INDEX "IX_observations_updated_at_id"
                ON bills.observations (updated_at DESC, id DESC);
            """
        );

    /// <summary>Refuses to run: the table may predate this migration and hold bill history that dropping it would destroy.</summary>
    /// <param name="migrationBuilder">The builder, which is not used.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialBills cannot be reverted: bills.observations may predate this migration, and dropping it would delete stored bill history. Next step: to remove the history on purpose, back up the database and then drop the table by hand."
        );
}
