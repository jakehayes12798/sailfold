using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>
/// Lets <c>core.push_registration</c> hold a browser's Web Push subscription as well as a phone, so both share the delivery
/// ledger. A browser row has no mobile session; it records the web session and the last sign-in that keep it alive.
/// </summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261224120000_WebPushSubscriptions")]
public sealed class WebPushSubscriptions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE core.push_registration ALTER COLUMN "SessionId" DROP NOT NULL;
            ALTER TABLE core.push_registration ADD COLUMN "P256dh" varchar(100), ADD COLUMN "Auth" varchar(50),
                ADD COLUMN "WebSessionId" uuid, ADD COLUMN "SignedInAt" timestamptz;
            ALTER TABLE core.push_registration DROP CONSTRAINT "push_registration_Provider_check";
            ALTER TABLE core.push_registration ADD CONSTRAINT "push_registration_Provider_check"
                CHECK ("Provider" IN ('fcm','apns','webpush'));
            ALTER TABLE core.push_registration ADD CONSTRAINT push_registration_kind_check CHECK (
                CASE WHEN "Provider" = 'webpush'
                    THEN "SessionId" IS NULL AND "Token" IS NOT NULL AND "P256dh" IS NOT NULL AND "Auth" IS NOT NULL AND "SignedInAt" IS NOT NULL
                    ELSE "SessionId" IS NOT NULL END
            );
            CREATE UNIQUE INDEX ux_push_registration_webpush ON core.push_registration ("Token") WHERE "Provider" = 'webpush';
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DELETE FROM core.push_registration WHERE "Provider" = 'webpush';
            DROP INDEX core.ux_push_registration_webpush;
            ALTER TABLE core.push_registration DROP CONSTRAINT push_registration_kind_check;
            ALTER TABLE core.push_registration DROP CONSTRAINT "push_registration_Provider_check";
            ALTER TABLE core.push_registration ADD CONSTRAINT "push_registration_Provider_check"
                CHECK ("Provider" IN ('fcm','apns'));
            ALTER TABLE core.push_registration DROP COLUMN "P256dh", DROP COLUMN "Auth", DROP COLUMN "WebSessionId", DROP COLUMN "SignedInAt";
            ALTER TABLE core.push_registration ALTER COLUMN "SessionId" SET NOT NULL;
            """
        );
}
