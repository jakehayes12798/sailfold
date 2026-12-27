using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>Per-account snooze of activity events and an optional daily push limit.</summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261222180000_ActivitySnooze")]
public sealed class ActivitySnooze : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE core.activity_snooze (
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "AccountId" uuid NOT NULL REFERENCES core.person_account("Id") ON DELETE CASCADE,
                "PersonId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "EventId" uuid NOT NULL REFERENCES core.care_reminder("Id") ON DELETE CASCADE,
                "Until" timestamptz NOT NULL,
                PRIMARY KEY ("AccountId","EventId")
            );
            ALTER TABLE core.activity_notification_preference
                ADD COLUMN "DailyLimit" integer CHECK ("DailyLimit" BETWEEN 1 AND 100);
            """
        );
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["activity_snooze"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "PersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("activity_snooze", "core");
        migrationBuilder.Sql(
            """ALTER TABLE core.activity_notification_preference DROP COLUMN "DailyLimit";"""
        );
    }
}
