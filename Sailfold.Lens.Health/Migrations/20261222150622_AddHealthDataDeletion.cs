using System;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Health.Migrations;

/// <summary>
/// Adds the record of health-data deletions and the one narrow way to remove content from the append-only logs (ADR-0011).
/// </summary>
public partial class AddHealthDataDeletion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "data_deletion",
            schema: "health",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestedBy = table.Column<Guid>(type: "uuid", nullable: false),
                At = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                CompletedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
                Counts = table.Column<string>(type: "jsonb", nullable: false),
                Pending = table.Column<string>(type: "jsonb", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_data_deletion", x => x.Id);
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_data_deletion_SubjectId",
            schema: "health",
            table: "data_deletion",
            column: "SubjectId"
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            HealthDbContext.Schema,
            new Dictionary<string, string>
            {
                ["data_deletion"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId"
                ),
            }
        );

        // The logs stay append-only. The one permitted change is emptying content columns, and only while the function
        // below has switched it on; every other column must be unchanged.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION health.reject_change_log_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' AND current_setting('guardianeye.log_blanking', true) = 'on' THEN
                    IF NEW."Before" IS NULL AND NEW."After" IS NULL
                        AND (to_jsonb(NEW) - 'Before' - 'After') = (to_jsonb(OLD) - 'Before' - 'After') THEN
                        RETURN NEW;
                    END IF;
                END IF;
                RAISE EXCEPTION 'health.change_log is append-only; % is not permitted', TG_OP;
            END;
            $$;

            CREATE FUNCTION health.guard_grant_event_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' AND current_setting('guardianeye.log_blanking', true) = 'on' THEN
                    IF NEW."Note" IS NULL AND (to_jsonb(NEW) - 'Note') = (to_jsonb(OLD) - 'Note') THEN
                        RETURN NEW;
                    END IF;
                END IF;
                RAISE EXCEPTION 'core.grant_event is append-only; % is not permitted', TG_OP;
            END;
            $$;

            DROP TRIGGER grant_event_no_update_or_delete ON core.grant_event;
            CREATE TRIGGER grant_event_no_update_or_delete BEFORE UPDATE OR DELETE ON core.grant_event
            FOR EACH ROW EXECUTE FUNCTION health.guard_grant_event_mutation();

            CREATE FUNCTION health.blank_deleted_person_log_content(person uuid)
            RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
            DECLARE
                entries integer;
                notes integer;
            BEGIN
                IF person IS NULL THEN
                    RAISE EXCEPTION 'blank_deleted_person_log_content needs a person id';
                END IF;
                PERFORM set_config('guardianeye.log_blanking', 'on', true);
                UPDATE health.change_log SET "Before" = NULL, "After" = NULL
                    WHERE "SubjectId" = person AND "Kind" <> 'health_data'
                    AND ("Before" IS NOT NULL OR "After" IS NOT NULL);
                GET DIAGNOSTICS entries = ROW_COUNT;
                UPDATE core.grant_event SET "Note" = NULL
                    WHERE "SubjectId" = person AND "Domain" = 'health' AND "Note" IS NOT NULL;
                GET DIAGNOSTICS notes = ROW_COUNT;
                PERFORM set_config('guardianeye.log_blanking', '', true);
                RETURN entries + notes;
            END;
            $$;

            REVOKE ALL ON FUNCTION health.blank_deleted_person_log_content(uuid) FROM PUBLIC;
            """
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP FUNCTION health.blank_deleted_person_log_content(uuid);
            DROP TRIGGER grant_event_no_update_or_delete ON core.grant_event;
            CREATE TRIGGER grant_event_no_update_or_delete BEFORE UPDATE OR DELETE ON core.grant_event
            FOR EACH ROW EXECUTE FUNCTION core.reject_audit_mutation();
            DROP FUNCTION health.guard_grant_event_mutation();
            CREATE OR REPLACE FUNCTION health.reject_change_log_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'health.change_log is append-only; % is not permitted', TG_OP;
                RETURN NULL;
            END;
            $$;
            """
        );
        migrationBuilder.DropTable(name: "data_deletion", schema: "health");
    }
}
