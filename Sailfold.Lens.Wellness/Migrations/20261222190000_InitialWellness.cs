using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.Wellness.Migrations;

/// <summary>Creates the app-usage tables, scoped to the household by row-level security.</summary>
[DbContext(typeof(WellnessDbContext))]
[Migration("20261222190000_InitialWellness")]
public sealed class InitialWellness : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS wellness;
            CREATE TABLE wellness.usage_device (
                "Id" uuid PRIMARY KEY,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "SubjectId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "Label" varchar(48),
                "Access" varchar(10) NOT NULL CHECK ("Access" IN ('granted', 'revoked')),
                "TimeZone" varchar(64) NOT NULL,
                "LastCollectedAt" timestamptz NOT NULL,
                "LastSyncedAt" timestamptz NOT NULL,
                "RemovedAt" timestamptz
            );
            CREATE INDEX "IX_usage_device_SubjectId" ON wellness.usage_device ("SubjectId");
            CREATE TABLE wellness.usage_day (
                "DeviceId" uuid NOT NULL REFERENCES wellness.usage_device("Id") ON DELETE CASCADE,
                "Date" date NOT NULL,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "SubjectId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "StartsAt" timestamptz NOT NULL,
                "EndsAt" timestamptz NOT NULL,
                "TimeZone" varchar(64) NOT NULL,
                "Complete" boolean NOT NULL,
                "TotalSeconds" integer NOT NULL CHECK ("TotalSeconds" >= 0),
                "CollectedAt" timestamptz NOT NULL,
                PRIMARY KEY ("DeviceId", "Date")
            );
            CREATE INDEX "IX_usage_day_SubjectId_Date" ON wellness.usage_day ("SubjectId", "Date");
            CREATE TABLE wellness.usage_app (
                "DeviceId" uuid NOT NULL,
                "Date" date NOT NULL,
                "Package" varchar(255) NOT NULL,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "SubjectId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "Seconds" integer NOT NULL CHECK ("Seconds" > 0),
                "Label" varchar(100),
                "Category" varchar(20),
                PRIMARY KEY ("DeviceId", "Date", "Package"),
                FOREIGN KEY ("DeviceId", "Date") REFERENCES wellness.usage_day ("DeviceId", "Date") ON DELETE CASCADE
            );
            """
        );
        var predicate = HouseholdRowLevelSecurity.HouseholdPredicate("HouseholdId", "SubjectId");
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            WellnessDbContext.Schema,
            new Dictionary<string, string>
            {
                ["usage_device"] = predicate,
                ["usage_day"] = predicate,
                ["usage_app"] = predicate,
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            "DROP TABLE wellness.usage_app; DROP TABLE wellness.usage_day; DROP TABLE wellness.usage_device;"
        );
}
