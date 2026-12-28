using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase68BudgetCapsCostCenterPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "asset_expense_splits",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "contract_milestone_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contract_id = table.Column<Guid>(type: "uuid", nullable: false),
                    milestone_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    paid_date = table.Column<DateOnly>(type: "date", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    legacy = table.Column<bool>(type: "boolean", nullable: false),
                    recorded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contract_milestone_payments", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_cost_center_id",
                table: "asset_expense_splits",
                column: "cost_center_id");

            migrationBuilder.AddForeignKey(
                name: "fk_asset_expense_splits_cost_centers_cost_center_id",
                table: "asset_expense_splits",
                column: "cost_center_id",
                principalTable: "cost_centers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_asset_expense_splits_cost_centers_cost_center_id",
                table: "asset_expense_splits");

            migrationBuilder.DropTable(
                name: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_cost_center_id",
                table: "asset_expense_splits");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "asset_expense_splits");
        }
    }
}
