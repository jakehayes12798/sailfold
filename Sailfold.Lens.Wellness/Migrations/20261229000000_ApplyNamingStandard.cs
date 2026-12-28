using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Sailfold.Data;

namespace Sailfold.Lens.Wellness.Migrations;

/// <summary>Renames the <c>wellness</c> schema to the naming standard (docs/standards/database.md) and adds its missing timestamps.</summary>
[DbContext(typeof(WellnessDbContext))]
[Migration("20261229000000_ApplyNamingStandard")]
public sealed class ApplyNamingStandard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE wellness.usage_device RENAME COLUMN "Id" TO id;
            ALTER TABLE wellness.usage_device RENAME COLUMN "SubjectId" TO subject_id;
            ALTER TABLE wellness.usage_device RENAME COLUMN "Label" TO label;
            ALTER TABLE wellness.usage_device RENAME COLUMN "Access" TO access;
            ALTER TABLE wellness.usage_device RENAME COLUMN "TimeZone" TO time_zone;
            ALTER TABLE wellness.usage_device RENAME COLUMN "LastCollectedAt" TO last_collected_at;
            ALTER TABLE wellness.usage_device RENAME COLUMN "LastSyncedAt" TO last_synced_at;
            ALTER TABLE wellness.usage_device RENAME COLUMN "RemovedAt" TO removed_at;
            ALTER TABLE wellness.usage_device ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE wellness.usage_day RENAME COLUMN "DeviceId" TO device_id;
            ALTER TABLE wellness.usage_day RENAME COLUMN "Date" TO date;
            ALTER TABLE wellness.usage_day RENAME COLUMN "SubjectId" TO subject_id;
            ALTER TABLE wellness.usage_day RENAME COLUMN "StartsAt" TO starts_at;
            ALTER TABLE wellness.usage_day RENAME COLUMN "EndsAt" TO ends_at;
            ALTER TABLE wellness.usage_day RENAME COLUMN "TimeZone" TO time_zone;
            ALTER TABLE wellness.usage_day RENAME COLUMN "Complete" TO complete;
            ALTER TABLE wellness.usage_day RENAME COLUMN "TotalSeconds" TO total_seconds;
            ALTER TABLE wellness.usage_day RENAME COLUMN "CollectedAt" TO collected_at;
            ALTER TABLE wellness.usage_day ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            ALTER TABLE wellness.usage_app RENAME COLUMN "DeviceId" TO device_id;
            ALTER TABLE wellness.usage_app RENAME COLUMN "Date" TO date;
            ALTER TABLE wellness.usage_app RENAME COLUMN "Package" TO package;
            ALTER TABLE wellness.usage_app RENAME COLUMN "SubjectId" TO subject_id;
            ALTER TABLE wellness.usage_app RENAME COLUMN "Seconds" TO seconds;
            ALTER TABLE wellness.usage_app RENAME COLUMN "Label" TO label;
            ALTER TABLE wellness.usage_app RENAME COLUMN "Category" TO category;
            ALTER TABLE wellness.usage_app ADD COLUMN created_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
            """
        );
        NamingMigration.BackfillCreatedAt(migrationBuilder, "wellness.usage_day", "collected_at");
        NamingMigration.KeepUpdatedAt(migrationBuilder, "wellness.usage_device", "wellness.usage_day", "wellness.usage_app");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw NamingMigration.CannotRevert("WellnessDbContext");
}
