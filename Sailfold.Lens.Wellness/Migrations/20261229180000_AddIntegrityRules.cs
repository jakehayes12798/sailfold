using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Sailfold.Lens.Wellness.Migrations;

/// <summary>A day and its apps carry the same subject as their device.</summary>
[DbContext(typeof(WellnessDbContext))]
[Migration("20261229180000_AddIntegrityRules")]
public sealed class AddIntegrityRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE wellness.usage_device ADD CONSTRAINT ux_usage_device_id_subject UNIQUE (id, subject_id);
            ALTER TABLE wellness.usage_day ADD CONSTRAINT ux_usage_day_device_date_subject UNIQUE (device_id, date, subject_id);
            ALTER TABLE wellness.usage_day ADD CONSTRAINT fk_usage_day_device_subject
                FOREIGN KEY (device_id, subject_id) REFERENCES wellness.usage_device (id, subject_id);
            ALTER TABLE wellness.usage_app ADD CONSTRAINT fk_usage_app_day_subject
                FOREIGN KEY (device_id, date, subject_id) REFERENCES wellness.usage_day (device_id, date, subject_id);
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE wellness.usage_app DROP CONSTRAINT fk_usage_app_day_subject;
            ALTER TABLE wellness.usage_day DROP CONSTRAINT fk_usage_day_device_subject;
            ALTER TABLE wellness.usage_day DROP CONSTRAINT ux_usage_day_device_date_subject;
            ALTER TABLE wellness.usage_device DROP CONSTRAINT ux_usage_device_id_subject;
            """);
}
