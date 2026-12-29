using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase72PurchaseRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "purchase_request_line_id",
                table: "trade_order_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "purchase_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    request_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    department = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    cost_center_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    needed_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    reject_note = table.Column<string>(type: "TEXT", nullable: true),
                    submitted_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    submitted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    approved_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    approved_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    approval_note = table.Column<string>(type: "TEXT", nullable: true),
                    close_reason = table.Column<string>(type: "TEXT", nullable: true),
                    closed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    closed_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_purchase_requests_cost_centers_cost_center_id",
                        column: x => x.cost_center_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_request_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    request_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    item_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    estimated_price = table.Column<long>(type: "INTEGER", nullable: true),
                    suggested_partner_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_request_lines", x => x.id);
                    table.CheckConstraint("ck_purchase_request_lines_quantity", "quantity > 0 AND (estimated_price IS NULL OR estimated_price >= 0)");
                    table.ForeignKey(
                        name: "fk_purchase_request_lines_business_partners_suggested_partner_id",
                        column: x => x.suggested_partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_request_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_request_lines_purchase_requests_request_id",
                        column: x => x.request_id,
                        principalTable: "purchase_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_trade_order_lines_purchase_request_line_id",
                table: "trade_order_lines",
                column: "purchase_request_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_request_lines_item_id",
                table: "purchase_request_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_request_lines_request_id_line_no",
                table: "purchase_request_lines",
                columns: new[] { "request_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_request_lines_suggested_partner_id",
                table: "purchase_request_lines",
                column: "suggested_partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_requests_company_id_number",
                table: "purchase_requests",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_requests_company_id_status",
                table: "purchase_requests",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_requests_cost_center_id",
                table: "purchase_requests",
                column: "cost_center_id");

            migrationBuilder.AddForeignKey(
                name: "fk_trade_order_lines_purchase_request_lines_purchase_request_line_id",
                table: "trade_order_lines",
                column: "purchase_request_line_id",
                principalTable: "purchase_request_lines",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_trade_order_lines_purchase_request_lines_purchase_request_line_id",
                table: "trade_order_lines");

            migrationBuilder.DropTable(
                name: "purchase_request_lines");

            migrationBuilder.DropTable(
                name: "purchase_requests");

            migrationBuilder.DropIndex(
                name: "ix_trade_order_lines_purchase_request_line_id",
                table: "trade_order_lines");

            migrationBuilder.DropColumn(
                name: "purchase_request_line_id",
                table: "trade_order_lines");
        }
    }
}
