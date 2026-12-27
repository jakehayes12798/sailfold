using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Data.Migrations;

/// <summary>Lets a signed-in web session record reminder monitor decisions, whose session is not a registered phone.</summary>
[DbContext(typeof(CoreDbContext))]
[Migration("20261224090000_AllowWebSessionMonitorEvents")]
public sealed class AllowWebSessionMonitorEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE core.monitor_event DROP CONSTRAINT IF EXISTS "monitor_event_SessionId_fkey";
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        // NOT VALID keeps the append-only web session rows while checking new ones.
        migrationBuilder.Sql(
            """
            ALTER TABLE core.monitor_event ADD CONSTRAINT "monitor_event_SessionId_fkey"
            FOREIGN KEY ("SessionId") REFERENCES core.mobile_session("Id") NOT VALID;
            """
        );
}
