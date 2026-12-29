using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.Vehicles.Migrations;

/// <summary>A person owns each vehicle, and renewals hold known values.</summary>
[DbContext(typeof(VehiclesDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE TRIGGER vehicle_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON vehicles.vehicle
                FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();
            ALTER TABLE vehicles.renewal ADD CONSTRAINT ck_renewal_kind CHECK (kind IN ('registration', 'inspection', 'insurance', 'warranty', 'other'));
            ALTER TABLE vehicles.renewal ADD CONSTRAINT ck_renewal_closed_as CHECK (closed_as IN ('completed', 'cancelled'));
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE vehicles.renewal DROP CONSTRAINT ck_renewal_closed_as;
            ALTER TABLE vehicles.renewal DROP CONSTRAINT ck_renewal_kind;
            DROP TRIGGER vehicle_owner_is_person ON vehicles.vehicle;
            """);
}
