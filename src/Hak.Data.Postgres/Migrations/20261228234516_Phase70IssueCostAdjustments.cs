using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    adjustment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    receipt_movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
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
                name: "ix_issue_cost_adjustments_company_id_issue_document_id_issue_l~",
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
            migrationBuilder.Sql("CREATE TRIGGER trg_issue_cost_adjustments_append_only BEFORE UPDATE OR DELETE ON issue_cost_adjustments FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "issue_cost_adjustments");
        }
    }
}
