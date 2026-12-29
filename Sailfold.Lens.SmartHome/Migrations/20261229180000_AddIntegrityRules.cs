using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.SmartHome.Migrations;

/// <summary>Known status and outcome values in the smarthome schema.</summary>
[DbContext(typeof(SmartHomeDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE smarthome.connection ADD CONSTRAINT ck_connection_status CHECK (status IN ('connected', 'needs_reconnect', 'disconnected'));
            ALTER TABLE smarthome.control_event ADD CONSTRAINT ck_control_event_outcome CHECK (outcome IN ('requested', 'refused', 'cancelled', 'sending', 'done', 'failed', 'unknown'));
            ALTER TABLE smarthome.sync_run ADD CONSTRAINT ck_sync_run_outcome CHECK (outcome IN ('ok', 'partial', 'failed'));
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE smarthome.sync_run DROP CONSTRAINT ck_sync_run_outcome;
            ALTER TABLE smarthome.control_event DROP CONSTRAINT ck_control_event_outcome;
            ALTER TABLE smarthome.connection DROP CONSTRAINT ck_connection_status;
            """);
}
