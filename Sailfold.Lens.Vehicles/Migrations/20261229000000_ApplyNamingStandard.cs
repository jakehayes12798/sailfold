using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

#nullable disable

namespace Sailfold.Lens.Vehicles.Migrations;

/// <summary>Renames the <c>vehicles</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
public partial class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "PersonId",
            schema: "vehicles",
            table: "vehicle_driver",
            newName: "person_id");

        migrationBuilder.RenameColumn(
            name: "VehicleId",
            schema: "vehicles",
            table: "vehicle_driver",
            newName: "vehicle_id");

        migrationBuilder.RenameIndex(
            name: "IX_vehicle_driver_PersonId",
            schema: "vehicles",
            table: "vehicle_driver",
            newName: "IX_vehicle_driver_person_id");

        migrationBuilder.RenameColumn(
            name: "Name",
            schema: "vehicles",
            table: "vehicle",
            newName: "name");

        migrationBuilder.RenameColumn(
            name: "Model",
            schema: "vehicles",
            table: "vehicle",
            newName: "model");

        migrationBuilder.RenameColumn(
            name: "Make",
            schema: "vehicles",
            table: "vehicle",
            newName: "make");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "vehicles",
            table: "vehicle",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "ProtectedVin",
            schema: "vehicles",
            table: "vehicle",
            newName: "protected_vin");

        migrationBuilder.RenameColumn(
            name: "OwnerPersonId",
            schema: "vehicles",
            table: "vehicle",
            newName: "owner_person_id");

        migrationBuilder.RenameColumn(
            name: "NameKey",
            schema: "vehicles",
            table: "vehicle",
            newName: "name_key");

        migrationBuilder.RenameColumn(
            name: "ModelYear",
            schema: "vehicles",
            table: "vehicle",
            newName: "model_year");

        migrationBuilder.RenameColumn(
            name: "DistanceUnit",
            schema: "vehicles",
            table: "vehicle",
            newName: "distance_unit");

        migrationBuilder.RenameColumn(
            name: "CreatedAt",
            schema: "vehicles",
            table: "vehicle",
            newName: "created_at");

        migrationBuilder.RenameIndex(
            name: "IX_vehicle_OwnerPersonId_NameKey",
            schema: "vehicles",
            table: "vehicle",
            newName: "IX_vehicle_owner_person_id_name_key");

        migrationBuilder.RenameColumn(
            name: "Vendor",
            schema: "vehicles",
            table: "service_record",
            newName: "vendor");

        migrationBuilder.RenameColumn(
            name: "Source",
            schema: "vehicles",
            table: "service_record",
            newName: "source");

        migrationBuilder.RenameColumn(
            name: "Odometer",
            schema: "vehicles",
            table: "service_record",
            newName: "odometer");

        migrationBuilder.RenameColumn(
            name: "Description",
            schema: "vehicles",
            table: "service_record",
            newName: "description");

        migrationBuilder.RenameColumn(
            name: "Currency",
            schema: "vehicles",
            table: "service_record",
            newName: "currency");

        migrationBuilder.RenameColumn(
            name: "Cost",
            schema: "vehicles",
            table: "service_record",
            newName: "cost");

        migrationBuilder.RenameColumn(
            name: "Category",
            schema: "vehicles",
            table: "service_record",
            newName: "category");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "vehicles",
            table: "service_record",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "VoidedAt",
            schema: "vehicles",
            table: "service_record",
            newName: "voided_at");

        migrationBuilder.RenameColumn(
            name: "VoidReason",
            schema: "vehicles",
            table: "service_record",
            newName: "void_reason");

        migrationBuilder.RenameColumn(
            name: "VehicleId",
            schema: "vehicles",
            table: "service_record",
            newName: "vehicle_id");

        migrationBuilder.RenameColumn(
            name: "RecordedByPersonId",
            schema: "vehicles",
            table: "service_record",
            newName: "recorded_by_person_id");

        migrationBuilder.RenameColumn(
            name: "RecordedAt",
            schema: "vehicles",
            table: "service_record",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "PerformedOn",
            schema: "vehicles",
            table: "service_record",
            newName: "performed_on");

        migrationBuilder.RenameColumn(
            name: "NextDueOn",
            schema: "vehicles",
            table: "service_record",
            newName: "next_due_on");

        migrationBuilder.RenameColumn(
            name: "NextDueOdometer",
            schema: "vehicles",
            table: "service_record",
            newName: "next_due_odometer");

        migrationBuilder.RenameColumn(
            name: "NextDueBasis",
            schema: "vehicles",
            table: "service_record",
            newName: "next_due_basis");

        migrationBuilder.RenameColumn(
            name: "DescriptionKey",
            schema: "vehicles",
            table: "service_record",
            newName: "description_key");

        migrationBuilder.RenameColumn(
            name: "Source",
            schema: "vehicles",
            table: "renewal",
            newName: "source");

        migrationBuilder.RenameColumn(
            name: "Note",
            schema: "vehicles",
            table: "renewal",
            newName: "note");

        migrationBuilder.RenameColumn(
            name: "Kind",
            schema: "vehicles",
            table: "renewal",
            newName: "kind");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "vehicles",
            table: "renewal",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "VehicleId",
            schema: "vehicles",
            table: "renewal",
            newName: "vehicle_id");

        migrationBuilder.RenameColumn(
            name: "RecordedByPersonId",
            schema: "vehicles",
            table: "renewal",
            newName: "recorded_by_person_id");

        migrationBuilder.RenameColumn(
            name: "RecordedAt",
            schema: "vehicles",
            table: "renewal",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "DueOn",
            schema: "vehicles",
            table: "renewal",
            newName: "due_on");

        migrationBuilder.RenameColumn(
            name: "ClosedAt",
            schema: "vehicles",
            table: "renewal",
            newName: "closed_at");

        migrationBuilder.RenameColumn(
            name: "ClosedAs",
            schema: "vehicles",
            table: "renewal",
            newName: "closed_as");

        migrationBuilder.RenameColumn(
            name: "Value",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "value");

        migrationBuilder.RenameColumn(
            name: "Source",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "source");

        migrationBuilder.RenameColumn(
            name: "Confidence",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "confidence");

        migrationBuilder.RenameColumn(
            name: "Id",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "id");

        migrationBuilder.RenameColumn(
            name: "VehicleId",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "vehicle_id");

        migrationBuilder.RenameColumn(
            name: "SupersededAt",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "superseded_at");

        migrationBuilder.RenameColumn(
            name: "RecordedByPersonId",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "recorded_by_person_id");

        migrationBuilder.RenameColumn(
            name: "RecordedAt",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "created_at");

        migrationBuilder.RenameColumn(
            name: "ReadOn",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "read_on");

        migrationBuilder.RenameColumn(
            name: "CorrectsId",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "corrects_id");

        migrationBuilder.RenameColumn(
            name: "CorrectionReason",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "correction_reason");

        migrationBuilder.RenameIndex(
            name: "IX_odometer_reading_CorrectsId",
            schema: "vehicles",
            table: "odometer_reading",
            newName: "IX_odometer_reading_corrects_id");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            schema: "vehicles",
            table: "vehicle_driver",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "vehicles",
            table: "vehicle_driver",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "vehicles",
            table: "vehicle",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "vehicles",
            table: "service_record",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "vehicles",
            table: "renewal",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "updated_at",
            schema: "vehicles",
            table: "odometer_reading",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        // Renaming keeps each constraint and index in place; PostgreSQL rewrites index predicates, checks and generated columns itself.
        NamingMigration.RenameConstraint(migrationBuilder, "vehicles.odometer_reading", "FK_odometer_reading_vehicle_VehicleId", "FK_odometer_reading_vehicle_vehicle_id");
        NamingMigration.RenameConstraint(migrationBuilder, "vehicles.renewal", "FK_renewal_vehicle_VehicleId", "FK_renewal_vehicle_vehicle_id");
        NamingMigration.RenameConstraint(migrationBuilder, "vehicles.service_record", "FK_service_record_vehicle_VehicleId", "FK_service_record_vehicle_vehicle_id");
        NamingMigration.RenameConstraint(migrationBuilder, "vehicles.vehicle", "FK_vehicle_data_subject_OwnerPersonId", "FK_vehicle_data_subject_owner_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "vehicles.vehicle_driver", "FK_vehicle_driver_data_subject_PersonId", "FK_vehicle_driver_data_subject_person_id");
        NamingMigration.RenameConstraint(migrationBuilder, "vehicles.vehicle_driver", "FK_vehicle_driver_vehicle_VehicleId", "FK_vehicle_driver_vehicle_vehicle_id");
        migrationBuilder.RenameIndex(name: "IX_service_record_VehicleId_PerformedOn_Category_DescriptionKey", schema: "vehicles", table: "service_record", newName: "IX_service_record_vehicle_id_performed_on_category_description~");
        migrationBuilder.RenameIndex(name: "IX_renewal_VehicleId_Kind_DueOn", schema: "vehicles", table: "renewal", newName: "IX_renewal_vehicle_id_kind_due_on");
        migrationBuilder.RenameIndex(name: "IX_odometer_reading_VehicleId_ReadOn_Value", schema: "vehicles", table: "odometer_reading", newName: "IX_odometer_reading_vehicle_id_read_on_value");
        NamingMigration.KeepUpdatedAt(
            migrationBuilder,
            "vehicles.odometer_reading",
            "vehicles.renewal",
            "vehicles.service_record",
            "vehicles.vehicle",
            "vehicles.vehicle_driver");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("VehiclesDbContext");
}
