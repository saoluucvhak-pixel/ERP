using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase70IssueCostAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "issue_cost_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    source_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    adjustment_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    receipt_movement_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    issue_movement_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    issue_document_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    issue_line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    item_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_issue_cost_adjustments", x => x.id);
                    table.CheckConstraint("ck_issue_cost_adjustments_amount", "amount <> 0");
                    table.ForeignKey(
                        name: "fk_issue_cost_adjustments_stock_movements_issue_movement_id",
                        column: x => x.issue_movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_issue_cost_adjustments_company_id_issue_document_id_issue_line_no",
                table: "issue_cost_adjustments",
                columns: new[] { "company_id", "issue_document_id", "issue_line_no" });

            migrationBuilder.CreateIndex(
                name: "ix_issue_cost_adjustments_company_id_item_id_adjustment_date",
                table: "issue_cost_adjustments",
                columns: new[] { "company_id", "item_id", "adjustment_date" });

            migrationBuilder.CreateIndex(
                name: "ix_issue_cost_adjustments_company_id_source_id",
                table: "issue_cost_adjustments",
                columns: new[] { "company_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_issue_cost_adjustments_issue_movement_id",
                table: "issue_cost_adjustments",
                column: "issue_movement_id");

            // Bảng chỉ ghi thêm (như stock_value_adjustments): đảo chứng từ nguồn thì ghi dòng âm, không sửa, không xóa.
            migrationBuilder.Sql("CREATE TRIGGER trg_issue_cost_adjustments_no_update BEFORE UPDATE ON issue_cost_adjustments BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_issue_cost_adjustments_no_delete BEFORE DELETE ON issue_cost_adjustments BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "issue_cost_adjustments");
        }
    }
}
