using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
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
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "contract_milestone_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    contract_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    milestone_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    paid_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    legacy = table.Column<bool>(type: "INTEGER", nullable: false),
                    recorded_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    recorded_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contract_milestone_payments", x => x.id);
                    table.ForeignKey(
                        name: "fk_contract_milestone_payments_contract_milestones_milestone_id",
                        column: x => x.milestone_id,
                        principalTable: "contract_milestones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contract_milestone_payments_contracts_contract_id",
                        column: x => x.contract_id,
                        principalTable: "contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_cost_center_id",
                table: "asset_expense_splits",
                column: "cost_center_id");

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_contract_id",
                table: "contract_milestone_payments",
                column: "contract_id");

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_milestone_id_paid_date",
                table: "contract_milestone_payments",
                columns: new[] { "milestone_id", "paid_date" });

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
