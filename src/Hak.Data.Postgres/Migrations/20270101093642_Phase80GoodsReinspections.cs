using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase80GoodsReinspections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "goods_reinspections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    inspection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    inspection_date = table.Column<DateOnly>(type: "date", nullable: false),
                    inspector = table.Column<string>(type: "text", nullable: false),
                    conclusion = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decision_note = table.Column<string>(type: "text", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_goods_reinspections", x => x.id);
                    table.ForeignKey(
                        name: "fk_goods_reinspections_goods_inspections_inspection_id",
                        column: x => x.inspection_id,
                        principalTable: "goods_inspections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_goods_reinspections_stock_documents_stock_document_id",
                        column: x => x.stock_document_id,
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "goods_reinspection_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reinspection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_qty = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    original_accepted_qty = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    accepted_qty = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    note = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_goods_reinspection_lines", x => x.id);
                    table.CheckConstraint("ck_goods_reinspection_lines_qty", "accepted_qty >= 0 AND accepted_qty <= received_qty");
                    table.ForeignKey(
                        name: "fk_goods_reinspection_lines_goods_reinspections_reinspection_id",
                        column: x => x.reinspection_id,
                        principalTable: "goods_reinspections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_goods_reinspection_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspection_lines_item_id",
                table: "goods_reinspection_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspection_lines_reinspection_id_stock_line_no",
                table: "goods_reinspection_lines",
                columns: new[] { "reinspection_id", "stock_line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspections_company_id_inspection_id",
                table: "goods_reinspections",
                columns: new[] { "company_id", "inspection_id" });

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspections_company_id_number",
                table: "goods_reinspections",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspections_company_id_stock_document_id",
                table: "goods_reinspections",
                columns: new[] { "company_id", "stock_document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspections_inspection_id",
                table: "goods_reinspections",
                column: "inspection_id");

            migrationBuilder.CreateIndex(
                name: "ix_goods_reinspections_stock_document_id",
                table: "goods_reinspections",
                column: "stock_document_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "goods_reinspection_lines");

            migrationBuilder.DropTable(
                name: "goods_reinspections");
        }
    }
}
