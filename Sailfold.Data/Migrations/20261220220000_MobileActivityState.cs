using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>Account-owned read receipts and notification preferences for the mobile activity feed.</summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261220220000_MobileActivityState")]
public sealed class MobileActivityState : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE core.activity_read_receipt (
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "AccountId" uuid NOT NULL REFERENCES core.person_account("Id") ON DELETE CASCADE,
                "PersonId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "EventId" uuid NOT NULL REFERENCES core.care_reminder("Id") ON DELETE CASCADE,
                "Revision" timestamptz NOT NULL,
                PRIMARY KEY ("AccountId","EventId")
            );
            CREATE TABLE core.activity_notification_preference (
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "AccountId" uuid PRIMARY KEY REFERENCES core.person_account("Id") ON DELETE CASCADE,
                "PersonId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "CareReminders" boolean NOT NULL DEFAULT false,
                "QuietStart" integer,
                "QuietEnd" integer,
                "TimeZone" varchar(100) NOT NULL,
                CHECK (
                    ("QuietStart" IS NULL AND "QuietEnd" IS NULL)
                    OR ("QuietStart" IS NOT NULL AND "QuietEnd" IS NOT NULL
                        AND "QuietStart" BETWEEN 0 AND 1439 AND "QuietEnd" BETWEEN 0 AND 1439
                        AND "QuietStart" <> "QuietEnd")
                )
            );
            """
        );
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["activity_read_receipt"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "PersonId"
                ),
                ["activity_notification_preference"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "PersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("activity_read_receipt", "core");
        migrationBuilder.DropTable("activity_notification_preference", "core");
    }
}
