using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

[DbContext(typeof(CoreDbContext))]
[Migration("20261231000000_HouseholdLocation")]
internal sealed class HouseholdLocation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        CREATE TABLE core.location_sharing (
            owner_person_id uuid PRIMARY KEY REFERENCES core.data_subject(id) ON DELETE CASCADE,
            mode text NOT NULL CONSTRAINT ck_location_sharing_mode CHECK (mode IN ('off', 'paused', 'while-using', 'background')),
            revision uuid NOT NULL,
            created_at timestamptz NOT NULL DEFAULT now(),
            updated_at timestamptz NOT NULL DEFAULT now()
        );

        CREATE TRIGGER location_sharing_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id
            ON core.location_sharing FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();
        CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.location_sharing
            FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

        CREATE TABLE core.location_observation (
            owner_person_id uuid PRIMARY KEY REFERENCES core.location_sharing(owner_person_id) ON DELETE CASCADE,
            session_id uuid NOT NULL REFERENCES mobile.session(id) ON DELETE CASCADE,
            state text NOT NULL CONSTRAINT ck_location_observation_state CHECK (state IN ('observed', 'permission-denied', 'unavailable')),
            observed_at timestamptz NOT NULL,
            received_at timestamptz NOT NULL,
            latitude double precision,
            longitude double precision,
            accuracy_meters double precision,
            created_at timestamptz NOT NULL DEFAULT now(),
            updated_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT ck_location_observation_point CHECK (
                (state = 'observed' AND latitude IS NOT NULL AND latitude BETWEEN -90 AND 90
                 AND longitude IS NOT NULL AND longitude BETWEEN -180 AND 180
                 AND accuracy_meters IS NOT NULL AND accuracy_meters > 0 AND accuracy_meters <= 100000)
                OR (state <> 'observed' AND latitude IS NULL AND longitude IS NULL AND accuracy_meters IS NULL)
            )
        );

        CREATE INDEX ON core.location_observation (session_id);
        CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.location_observation
            FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

        CREATE TABLE core.location_grant_place (
            grant_id uuid PRIMARY KEY REFERENCES core.access_grant(id) ON DELETE CASCADE,
            place_id uuid NOT NULL REFERENCES weather.location(id) ON DELETE CASCADE,
            created_at timestamptz NOT NULL DEFAULT now(),
            updated_at timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX ON core.location_grant_place (place_id);
        CREATE TRIGGER touch_updated_at BEFORE UPDATE ON core.location_grant_place
            FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();
        """
    );

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        DROP TABLE core.location_grant_place;
        DROP TABLE core.location_observation;
        DROP TABLE core.location_sharing;
        """
    );
}
