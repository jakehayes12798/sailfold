using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>Home server alerts (current state of each problem) and the per-device delivery ledger for them.</summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261225120000_HostAlerts")]
public sealed class HostAlertTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE core.host_alert (
                "Id" uuid PRIMARY KEY,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "Key" varchar(100) NOT NULL,
                "Active" boolean NOT NULL,
                "Body" varchar(200) NOT NULL,
                "ChangedAt" timestamptz NOT NULL,
                "RaisedAt" timestamptz NOT NULL,
                UNIQUE ("HouseholdId","Key")
            );
            CREATE TABLE core.host_alert_delivery (
                "RegistrationId" uuid NOT NULL REFERENCES core.push_registration("Id") ON DELETE CASCADE,
                "AlertId" uuid NOT NULL REFERENCES core.host_alert("Id") ON DELETE CASCADE,
                "Revision" timestamptz NOT NULL,
                "HouseholdId" uuid NOT NULL REFERENCES core.household("Id"),
                "PersonId" uuid NOT NULL REFERENCES core.data_subject("Id"),
                "SentAt" timestamptz NOT NULL,
                PRIMARY KEY ("RegistrationId","AlertId","Revision")
            );
            """
        );
        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            "core",
            new Dictionary<string, string>
            {
                ["host_alert"] = HouseholdRowLevelSecurity.HouseholdPredicate("HouseholdId"),
                ["host_alert_delivery"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    "HouseholdId",
                    "PersonId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("host_alert_delivery", "core");
        migrationBuilder.DropTable("host_alert", "core");
    }
}
