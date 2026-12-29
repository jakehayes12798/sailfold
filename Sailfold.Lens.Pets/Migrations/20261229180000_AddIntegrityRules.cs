using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.Pets.Migrations;

/// <summary>Known status and kind values in the pets schema.</summary>
[DbContext(typeof(PetsDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE pets.pet ADD CONSTRAINT ck_pet_status CHECK (status IN ('Active', 'Deceased', 'Missing'));
            ALTER TABLE pets.condition ADD CONSTRAINT ck_condition_status CHECK (status IN ('Active', 'Chronic', 'Resolved'));
            ALTER TABLE pets.extraction_candidate ADD CONSTRAINT ck_extraction_candidate_kind CHECK (kind IN ('visit', 'vaccination', 'medication', 'condition', 'measurement'));
            ALTER TABLE pets.extraction_candidate ADD CONSTRAINT ck_extraction_candidate_status CHECK (status IN ('Pending', 'Approved', 'Rejected', 'Duplicate'));
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE pets.extraction_candidate DROP CONSTRAINT ck_extraction_candidate_status;
            ALTER TABLE pets.extraction_candidate DROP CONSTRAINT ck_extraction_candidate_kind;
            ALTER TABLE pets.condition DROP CONSTRAINT ck_condition_status;
            ALTER TABLE pets.pet DROP CONSTRAINT ck_pet_status;
            """);
}
