using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Finance.Migrations;

/// <inheritdoc />
public partial class _20261220150413_AddCreditReportSourceFingerprint : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SourcePdfSha256",
            schema: "finance",
            table: "credit_report",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SourcePdfSha256",
            schema: "finance",
            table: "credit_report"
        );
    }
}
