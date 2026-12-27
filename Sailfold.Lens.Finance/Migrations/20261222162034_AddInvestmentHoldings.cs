using System;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sailfold.Lens.Finance.Migrations;

/// <inheritdoc />
public partial class _20261222162034_AddInvestmentHoldings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Investments",
            schema: "finance",
            table: "plaid_item",
            type: "boolean",
            nullable: false,
            defaultValue: false
        );

        migrationBuilder.CreateTable(
            name: "investment_holding",
            schema: "finance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                FinanceAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                PlaidSecurityId = table.Column<string>(
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: false
                ),
                Name = table.Column<string>(
                    type: "character varying(200)",
                    maxLength: 200,
                    nullable: true
                ),
                Ticker = table.Column<string>(
                    type: "character varying(50)",
                    maxLength: 50,
                    nullable: true
                ),
                SecurityType = table.Column<string>(
                    type: "character varying(50)",
                    maxLength: 50,
                    nullable: true
                ),
                Quantity = table.Column<decimal>(type: "numeric(28,10)", nullable: true),
                Price = table.Column<decimal>(type: "numeric(28,10)", nullable: true),
                PriceAsOf = table.Column<DateOnly>(type: "date", nullable: true),
                MarketValue = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                IsoCurrencyCode = table.Column<string>(
                    type: "character varying(10)",
                    maxLength: 10,
                    nullable: true
                ),
                UpdatedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: false
                ),
                RemovedAt = table.Column<DateTimeOffset>(
                    type: "timestamp with time zone",
                    nullable: true
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_investment_holding", x => x.Id);
                table.ForeignKey(
                    name: "FK_investment_holding_account_FinanceAccountId",
                    column: x => x.FinanceAccountId,
                    principalSchema: "finance",
                    principalTable: "account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_investment_holding_data_subject_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "core",
                    principalTable: "data_subject",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
                table.ForeignKey(
                    name: "FK_investment_holding_household_HouseholdId",
                    column: x => x.HouseholdId,
                    principalSchema: "core",
                    principalTable: "household",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict
                );
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_investment_holding_FinanceAccountId_PlaidSecurityId",
            schema: "finance",
            table: "investment_holding",
            columns: new[] { "FinanceAccountId", "PlaidSecurityId" },
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_investment_holding_HouseholdId",
            schema: "finance",
            table: "investment_holding",
            column: "HouseholdId"
        );

        migrationBuilder.CreateIndex(
            name: "IX_investment_holding_SubjectId",
            schema: "finance",
            table: "investment_holding",
            column: "SubjectId"
        );

        HouseholdRowLevelSecurity.Enable(
            migrationBuilder,
            FinanceDbContext.Schema,
            new Dictionary<string, string>
            {
                ["investment_holding"] = HouseholdRowLevelSecurity.HouseholdPredicate(
                    subjectIdColumn: "SubjectId"
                ),
            }
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "investment_holding", schema: "finance");

        migrationBuilder.DropColumn(name: "Investments", schema: "finance", table: "plaid_item");
    }
}
