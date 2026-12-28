using System;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Vehicles.Migrations;

/// <inheritdoc />
public partial class InitialVehicles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        HouseholdRowLevelSecurity.PrepareHistoricalMigration(migrationBuilder);
        migrationBuilder.EnsureSchema(name: "vehicles");

        migrationBuilder.CreateTable(
            name: "vehicle",
            schema: "vehicles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(
                    type: "uuid",
                    nullable: false,
                    defaultValueSql: "core.current_household_id()"
                ),
                OwnerPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: false
                ),
                NameKey = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: false
                ),
                Make = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: true
                ),
                Model = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: true
                ),
                ModelYear = table.Column<int>(type: "integer", nullable: true),
                DistanceUnit = table.Column<string>(
                    type: "character varying(2)",
                    maxLength: 2,
                    nullable: false
                ),
                ProtectedVin = table.Column<byte[]>(type: "bytea", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vehicle", x => x.Id);
                table.ForeignKey(
                    name: "FK_vehicle_data_subject_OwnerPersonId",
                    column: x => x.OwnerPersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "odometer_reading",
            schema: "vehicles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReadOn = table.Column<DateOnly>(type: "date", nullable: false),
                Value = table.Column<int>(type: "integer", nullable: false),
                Confidence = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: false
                ),
                CorrectsId = table.Column<Guid>(type: "uuid", nullable: true),
                CorrectionReason = table.Column<string>(
                    type: "character varying(500)",
                    maxLength: 500,
                    nullable: true
                ),
                SupersededAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                HouseholdId = table.Column<Guid>(
                    type: "uuid",
                    nullable: false,
                    defaultValueSql: "core.current_household_id()"
                ),
                VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: false
                ),
                RecordedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                RecordedByPersonId = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_odometer_reading", x => x.Id);
                table.ForeignKey(
                    name: "FK_odometer_reading_vehicle_VehicleId",
                    column: x => x.VehicleId,
                    principalSchema: "vehicles",
                    principalTable: "vehicle",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "renewal",
            schema: "vehicles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(
                    type: "character varying(30)",
                    maxLength: 30,
                    nullable: false
                ),
                DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                Note = table.Column<string>(
                    type: "character varying(500)",
                    maxLength: 500,
                    nullable: true
                ),
                ClosedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                ClosedAs = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: true
                ),
                HouseholdId = table.Column<Guid>(
                    type: "uuid",
                    nullable: false,
                    defaultValueSql: "core.current_household_id()"
                ),
                VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: false
                ),
                RecordedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                RecordedByPersonId = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_renewal", x => x.Id);
                table.ForeignKey(
                    name: "FK_renewal_vehicle_VehicleId",
                    column: x => x.VehicleId,
                    principalSchema: "vehicles",
                    principalTable: "vehicle",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "service_record",
            schema: "vehicles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Category = table.Column<string>(
                    type: "character varying(30)",
                    maxLength: 30,
                    nullable: false
                ),
                Description = table.Column<string>(
                    type: "character varying(500)",
                    maxLength: 500,
                    nullable: false
                ),
                DescriptionKey = table.Column<string>(
                    type: "character varying(500)",
                    maxLength: 500,
                    nullable: false
                ),
                PerformedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Odometer = table.Column<int>(type: "integer", nullable: true),
                Cost = table.Column<decimal>(
                    type: "numeric(12,2)",
                    precision: 12,
                    scale: 2,
                    nullable: true
                ),
                Currency = table.Column<string>(
                    type: "character varying(3)",
                    maxLength: 3,
                    nullable: true
                ),
                Vendor = table.Column<string>(
                    type: "character varying(200)",
                    maxLength: 200,
                    nullable: true
                ),
                NextDueOn = table.Column<DateOnly>(type: "date", nullable: true),
                NextDueOdometer = table.Column<int>(type: "integer", nullable: true),
                NextDueBasis = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: true
                ),
                VoidedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                VoidReason = table.Column<string>(
                    type: "character varying(500)",
                    maxLength: 500,
                    nullable: true
                ),
                HouseholdId = table.Column<Guid>(
                    type: "uuid",
                    nullable: false,
                    defaultValueSql: "core.current_household_id()"
                ),
                VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<string>(
                    type: "character varying(20)",
                    maxLength: 20,
                    nullable: false
                ),
                RecordedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                RecordedByPersonId = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_service_record", x => x.Id);
                table.ForeignKey(
                    name: "FK_service_record_vehicle_VehicleId",
                    column: x => x.VehicleId,
                    principalSchema: "vehicles",
                    principalTable: "vehicle",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateTable(
            name: "vehicle_driver",
            schema: "vehicles",
            columns: table => new
            {
                VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(
                    type: "uuid",
                    nullable: false,
                    defaultValueSql: "core.current_household_id()"
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vehicle_driver", x => new { x.VehicleId, x.PersonId });
                table.ForeignKey(
                    name: "FK_vehicle_driver_data_subject_PersonId",
                    column: x => x.PersonId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_vehicle_driver_vehicle_VehicleId",
                    column: x => x.VehicleId,
                    principalSchema: "vehicles",
                    principalTable: "vehicle",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_odometer_reading_CorrectsId",
            schema: "vehicles",
            table: "odometer_reading",
            column: "CorrectsId",
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_odometer_reading_VehicleId_ReadOn_Value",
            schema: "vehicles",
            table: "odometer_reading",
            columns: new[] { "VehicleId", "ReadOn", "Value" },
            unique: true,
            filter: "\"SupersededAt\" IS NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_renewal_VehicleId_Kind_DueOn",
            schema: "vehicles",
            table: "renewal",
            columns: new[] { "VehicleId", "Kind", "DueOn" },
            unique: true,
            filter: "\"ClosedAs\" IS DISTINCT FROM 'cancelled'"
        );

        migrationBuilder.CreateIndex(
            name: "IX_service_record_VehicleId_PerformedOn_Category_DescriptionKey",
            schema: "vehicles",
            table: "service_record",
            columns: new[] { "VehicleId", "PerformedOn", "Category", "DescriptionKey" },
            unique: true,
            filter: "\"VoidedAt\" IS NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_vehicle_OwnerPersonId_NameKey",
            schema: "vehicles",
            table: "vehicle",
            columns: new[] { "OwnerPersonId", "NameKey" },
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_vehicle_driver_PersonId",
            schema: "vehicles",
            table: "vehicle_driver",
            column: "PersonId"
        );
        // Every row carries its household; the owner and drivers must also belong to it.
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            VehiclesDbContext.Schema,
            new Dictionary<string, string>
            {
                ["vehicle"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "OwnerPersonId"
                ),
                ["vehicle_driver"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "PersonId"
                ),
                ["odometer_reading"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
                ["service_record"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
                ["renewal"] = HouseholdRowLevelSecurity.HouseholdPredicate(),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "odometer_reading", schema: "vehicles");

        migrationBuilder.DropTable(name: "renewal", schema: "vehicles");

        migrationBuilder.DropTable(name: "service_record", schema: "vehicles");

        migrationBuilder.DropTable(name: "vehicle_driver", schema: "vehicles");

        migrationBuilder.DropTable(name: "vehicle", schema: "vehicles");
    }
}
