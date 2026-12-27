using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>Push device enrollment (one per mobile session) and a per-device delivery ledger for duplicate suppression.</summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261221120000_MobilePushDelivery")]
public sealed class MobilePushDelivery : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE core.push_registration (
                "Id" uuid PRIMARY KEY,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "PersonId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "AccountId" uuid NOT NULL REFERENCES core.person_account("Id") ON DELETE CASCADE,
                "SessionId" uuid NOT NULL UNIQUE REFERENCES core.mobile_session("Id") ON DELETE CASCADE,
                "Provider" varchar(10) NOT NULL CHECK ("Provider" IN ('fcm','apns')),
                "Token" varchar(4096),
                "PermissionGranted" boolean NOT NULL,
                "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
                CHECK ("PermissionGranted" = false OR "Token" IS NOT NULL)
            );
            CREATE INDEX ix_push_registration_account ON core.push_registration ("AccountId");
            CREATE TABLE core.push_delivery (
                "RegistrationId" uuid NOT NULL REFERENCES core.push_registration("Id") ON DELETE CASCADE,
                "EventId" uuid NOT NULL REFERENCES core.care_reminder("Id") ON DELETE CASCADE,
                "Revision" timestamptz NOT NULL,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "PersonId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "SentAt" timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY ("RegistrationId","EventId","Revision")
            );
            """
        );
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["push_registration"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "PersonId"
                ),
                ["push_delivery"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "PersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("push_delivery", "core");
        migrationBuilder.DropTable("push_registration", "core");
    }
}
