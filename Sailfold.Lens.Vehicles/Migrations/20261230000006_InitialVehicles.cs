using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Vehicles.Migrations;

/// <summary>Creates the vehicles schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
public partial class InitialVehicles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS vehicles;

            CREATE TABLE vehicles.odometer_reading (
                id uuid CONSTRAINT "odometer_reading_Id_not_null" NOT NULL,
                read_on date CONSTRAINT "odometer_reading_ReadOn_not_null" NOT NULL,
                value integer CONSTRAINT "odometer_reading_Value_not_null" NOT NULL,
                confidence character varying(20) CONSTRAINT "odometer_reading_Confidence_not_null" NOT NULL,
                corrects_id uuid,
                correction_reason character varying(500),
                superseded_at timestamp with time zone,
                vehicle_id uuid CONSTRAINT "odometer_reading_VehicleId_not_null" NOT NULL,
                source character varying(20) CONSTRAINT "odometer_reading_Source_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "odometer_reading_RecordedAt_not_null" NOT NULL,
                recorded_by_person_id uuid CONSTRAINT "odometer_reading_RecordedByPersonId_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE vehicles.renewal (
                id uuid CONSTRAINT "renewal_Id_not_null" NOT NULL,
                kind character varying(30) CONSTRAINT "renewal_Kind_not_null" NOT NULL,
                due_on date CONSTRAINT "renewal_DueOn_not_null" NOT NULL,
                note character varying(500),
                closed_at timestamp with time zone,
                closed_as character varying(20),
                vehicle_id uuid CONSTRAINT "renewal_VehicleId_not_null" NOT NULL,
                source character varying(20) CONSTRAINT "renewal_Source_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "renewal_RecordedAt_not_null" NOT NULL,
                recorded_by_person_id uuid CONSTRAINT "renewal_RecordedByPersonId_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT ck_renewal_closed_as CHECK ((closed_as IN ('completed', 'cancelled'))),
                CONSTRAINT ck_renewal_kind CHECK ((kind IN ('registration', 'inspection', 'insurance', 'warranty', 'other')))
            );

            CREATE TABLE vehicles.service_record (
                id uuid CONSTRAINT "service_record_Id_not_null" NOT NULL,
                category character varying(30) CONSTRAINT "service_record_Category_not_null" NOT NULL,
                description character varying(500) CONSTRAINT "service_record_Description_not_null" NOT NULL,
                description_key character varying(500) CONSTRAINT "service_record_DescriptionKey_not_null" NOT NULL,
                performed_on date CONSTRAINT "service_record_PerformedOn_not_null" NOT NULL,
                odometer integer,
                cost numeric(12,2),
                currency character varying(3),
                vendor character varying(200),
                next_due_on date,
                next_due_odometer integer,
                next_due_basis character varying(20),
                voided_at timestamp with time zone,
                void_reason character varying(500),
                vehicle_id uuid CONSTRAINT "service_record_VehicleId_not_null" NOT NULL,
                source character varying(20) CONSTRAINT "service_record_Source_not_null" NOT NULL,
                created_at timestamp with time zone CONSTRAINT "service_record_RecordedAt_not_null" NOT NULL,
                recorded_by_person_id uuid CONSTRAINT "service_record_RecordedByPersonId_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE vehicles.vehicle (
                id uuid CONSTRAINT "vehicle_Id_not_null" NOT NULL,
                owner_person_id uuid CONSTRAINT "vehicle_OwnerPersonId_not_null" NOT NULL,
                name character varying(100) CONSTRAINT "vehicle_Name_not_null" NOT NULL,
                name_key character varying(100) CONSTRAINT "vehicle_NameKey_not_null" NOT NULL,
                make character varying(100),
                model character varying(100),
                model_year integer,
                distance_unit character varying(2) CONSTRAINT "vehicle_DistanceUnit_not_null" NOT NULL,
                protected_vin bytea,
                created_at timestamp with time zone CONSTRAINT "vehicle_CreatedAt_not_null" NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            CREATE TABLE vehicles.vehicle_driver (
                vehicle_id uuid CONSTRAINT "vehicle_driver_VehicleId_not_null" NOT NULL,
                person_id uuid CONSTRAINT "vehicle_driver_PersonId_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL
            );

            ALTER TABLE ONLY vehicles.vehicle
                ADD CONSTRAINT "PK_vehicle" PRIMARY KEY (id);

            ALTER TABLE ONLY vehicles.odometer_reading
                ADD CONSTRAINT "PK_odometer_reading" PRIMARY KEY (id);

            ALTER TABLE ONLY vehicles.renewal
                ADD CONSTRAINT "PK_renewal" PRIMARY KEY (id);

            ALTER TABLE ONLY vehicles.service_record
                ADD CONSTRAINT "PK_service_record" PRIMARY KEY (id);

            ALTER TABLE ONLY vehicles.vehicle_driver
                ADD CONSTRAINT "PK_vehicle_driver" PRIMARY KEY (vehicle_id, person_id);

            CREATE UNIQUE INDEX "IX_odometer_reading_corrects_id" ON vehicles.odometer_reading USING btree (corrects_id);

            CREATE UNIQUE INDEX "IX_odometer_reading_vehicle_id_read_on_value" ON vehicles.odometer_reading USING btree (vehicle_id, read_on, value) WHERE (superseded_at IS NULL);

            CREATE UNIQUE INDEX "IX_renewal_vehicle_id_kind_due_on" ON vehicles.renewal USING btree (vehicle_id, kind, due_on) WHERE ((closed_as)::text IS DISTINCT FROM 'cancelled'::text);

            CREATE UNIQUE INDEX "IX_service_record_vehicle_id_performed_on_category_description~" ON vehicles.service_record USING btree (vehicle_id, performed_on, category, description_key) WHERE (voided_at IS NULL);

            CREATE UNIQUE INDEX "IX_vehicle_owner_person_id_name_key" ON vehicles.vehicle USING btree (owner_person_id, name_key);

            CREATE INDEX "IX_vehicle_driver_person_id" ON vehicles.vehicle_driver USING btree (person_id);

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON vehicles.odometer_reading FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON vehicles.renewal FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON vehicles.service_record FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON vehicles.vehicle FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON vehicles.vehicle_driver FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER vehicle_owner_is_person BEFORE INSERT OR UPDATE OF owner_person_id ON vehicles.vehicle FOR EACH ROW EXECUTE FUNCTION core.require_person_owner();

            ALTER TABLE ONLY vehicles.vehicle
                ADD CONSTRAINT "FK_vehicle_data_subject_owner_person_id" FOREIGN KEY (owner_person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY vehicles.odometer_reading
                ADD CONSTRAINT "FK_odometer_reading_vehicle_vehicle_id" FOREIGN KEY (vehicle_id) REFERENCES vehicles.vehicle(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY vehicles.renewal
                ADD CONSTRAINT "FK_renewal_vehicle_vehicle_id" FOREIGN KEY (vehicle_id) REFERENCES vehicles.vehicle(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY vehicles.service_record
                ADD CONSTRAINT "FK_service_record_vehicle_vehicle_id" FOREIGN KEY (vehicle_id) REFERENCES vehicles.vehicle(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY vehicles.vehicle_driver
                ADD CONSTRAINT "FK_vehicle_driver_data_subject_person_id" FOREIGN KEY (person_id) REFERENCES core.data_subject(id) ON DELETE RESTRICT;

            ALTER TABLE ONLY vehicles.vehicle_driver
                ADD CONSTRAINT "FK_vehicle_driver_vehicle_vehicle_id" FOREIGN KEY (vehicle_id) REFERENCES vehicles.vehicle(id) ON DELETE CASCADE;
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialVehicles cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
