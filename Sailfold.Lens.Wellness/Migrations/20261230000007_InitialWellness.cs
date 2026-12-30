using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Wellness.Migrations;

/// <summary>Creates the wellness schema in an empty database.</summary>
/// <remarks>The SQL is the schema the earlier migration history produced; those migrations were removed (Issue #195).</remarks>
[DbContext(typeof(WellnessDbContext))]
[Migration("20261230000007_InitialWellness")]
public sealed partial class InitialWellness : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            CREATE SCHEMA IF NOT EXISTS wellness;

            CREATE TABLE wellness.usage_app (
                device_id uuid CONSTRAINT "usage_app_DeviceId_not_null" NOT NULL,
                date date CONSTRAINT "usage_app_Date_not_null" NOT NULL,
                package character varying(255) CONSTRAINT "usage_app_Package_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "usage_app_SubjectId_not_null" NOT NULL,
                seconds integer CONSTRAINT "usage_app_Seconds_not_null" NOT NULL,
                label character varying(100),
                category character varying(20),
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT "usage_app_Seconds_check" CHECK ((seconds > 0))
            );

            CREATE TABLE wellness.usage_day (
                device_id uuid CONSTRAINT "usage_day_DeviceId_not_null" NOT NULL,
                date date CONSTRAINT "usage_day_Date_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "usage_day_SubjectId_not_null" NOT NULL,
                starts_at timestamp with time zone CONSTRAINT "usage_day_StartsAt_not_null" NOT NULL,
                ends_at timestamp with time zone CONSTRAINT "usage_day_EndsAt_not_null" NOT NULL,
                time_zone character varying(64) CONSTRAINT "usage_day_TimeZone_not_null" NOT NULL,
                complete boolean CONSTRAINT "usage_day_Complete_not_null" NOT NULL,
                total_seconds integer CONSTRAINT "usage_day_TotalSeconds_not_null" NOT NULL,
                collected_at timestamp with time zone CONSTRAINT "usage_day_CollectedAt_not_null" NOT NULL,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT "usage_day_TotalSeconds_check" CHECK ((total_seconds >= 0))
            );

            CREATE TABLE wellness.usage_device (
                id uuid CONSTRAINT "usage_device_Id_not_null" NOT NULL,
                subject_id uuid CONSTRAINT "usage_device_SubjectId_not_null" NOT NULL,
                label character varying(48),
                access character varying(10) CONSTRAINT "usage_device_Access_not_null" NOT NULL,
                time_zone character varying(64) CONSTRAINT "usage_device_TimeZone_not_null" NOT NULL,
                last_collected_at timestamp with time zone CONSTRAINT "usage_device_LastCollectedAt_not_null" NOT NULL,
                last_synced_at timestamp with time zone CONSTRAINT "usage_device_LastSyncedAt_not_null" NOT NULL,
                removed_at timestamp with time zone,
                created_at timestamp with time zone DEFAULT now() NOT NULL,
                updated_at timestamp with time zone DEFAULT now() NOT NULL,
                CONSTRAINT "usage_device_Access_check" CHECK ((access IN ('granted', 'revoked')))
            );

            ALTER TABLE ONLY wellness.usage_device
                ADD CONSTRAINT usage_device_pkey PRIMARY KEY (id);

            CREATE INDEX "IX_usage_device_SubjectId" ON wellness.usage_device USING btree (subject_id);

            ALTER TABLE ONLY wellness.usage_day
                ADD CONSTRAINT usage_day_pkey PRIMARY KEY (device_id, date);

            CREATE INDEX "IX_usage_day_SubjectId_Date" ON wellness.usage_day USING btree (subject_id, date);

            ALTER TABLE ONLY wellness.usage_app
                ADD CONSTRAINT usage_app_pkey PRIMARY KEY (device_id, date, package);

            ALTER TABLE ONLY wellness.usage_device
                ADD CONSTRAINT ux_usage_device_id_subject UNIQUE (id, subject_id);

            ALTER TABLE ONLY wellness.usage_day
                ADD CONSTRAINT ux_usage_day_device_date_subject UNIQUE (device_id, date, subject_id);

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON wellness.usage_app FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON wellness.usage_day FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            CREATE TRIGGER touch_updated_at BEFORE UPDATE ON wellness.usage_device FOR EACH ROW EXECUTE FUNCTION core.touch_updated_at();

            ALTER TABLE ONLY wellness.usage_device
                ADD CONSTRAINT "usage_device_SubjectId_fkey" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY wellness.usage_day
                ADD CONSTRAINT "usage_day_DeviceId_fkey" FOREIGN KEY (device_id) REFERENCES wellness.usage_device(id) ON DELETE CASCADE;

            ALTER TABLE ONLY wellness.usage_day
                ADD CONSTRAINT "usage_day_SubjectId_fkey" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY wellness.usage_app
                ADD CONSTRAINT "usage_app_SubjectId_fkey" FOREIGN KEY (subject_id) REFERENCES core.data_subject(id);

            ALTER TABLE ONLY wellness.usage_app
                ADD CONSTRAINT "usage_app_DeviceId_Date_fkey" FOREIGN KEY (device_id, date) REFERENCES wellness.usage_day(device_id, date) ON DELETE CASCADE;

            ALTER TABLE ONLY wellness.usage_day
                ADD CONSTRAINT fk_usage_day_device_subject FOREIGN KEY (device_id, subject_id) REFERENCES wellness.usage_device(id, subject_id);

            ALTER TABLE ONLY wellness.usage_app
                ADD CONSTRAINT fk_usage_app_day_subject FOREIGN KEY (device_id, date, subject_id) REFERENCES wellness.usage_day(device_id, date, subject_id);
            """
        );

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "InitialWellness cannot be reverted: it is the first migration, and reverting it would drop every record. Next step: back up the database, then create a new empty one if you mean to start over."
        );
}
