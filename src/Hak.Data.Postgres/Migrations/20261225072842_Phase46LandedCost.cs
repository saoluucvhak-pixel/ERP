using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase46LandedCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "landed_costs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    basis = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_costs", x => x.id);
                    table.ForeignKey(
                        name: "fk_landed_costs_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "landed_cost_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    landed_cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_cost_sources", x => x.id);
                    table.ForeignKey(
                        name: "fk_landed_cost_sources_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_sources_landed_costs_landed_cost_id",
                        column: x => x.landed_cost_id,
                        principalTable: "landed_costs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "landed_cost_targets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    landed_cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_line_no = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    inventory_part = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    quantity_in_stock = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_cost_targets", x => x.id);
                    table.ForeignKey(
                        name: "fk_landed_cost_targets_landed_costs_landed_cost_id",
                        column: x => x.landed_cost_id,
                        principalTable: "landed_costs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_targets_stock_documents_stock_document_id",
                        column: x => x.stock_document_id,
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_sources_journal_line_id",
                table: "landed_cost_sources",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_sources_landed_cost_id_line_no",
                table: "landed_cost_sources",
                columns: new[] { "landed_cost_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_targets_landed_cost_id_line_no",
                table: "landed_cost_targets",
                columns: new[] { "landed_cost_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_targets_stock_document_id",
                table: "landed_cost_targets",
                column: "stock_document_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_costs_company_id_number",
                table: "landed_costs",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_costs_voucher_id",
                table: "landed_costs",
                column: "voucher_id");

            foreach (var sql in ImmutabilityTriggers.LandedCostStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "landed_cost_sources");

            migrationBuilder.DropTable(
                name: "landed_cost_targets");

            migrationBuilder.DropTable(
                name: "landed_costs");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS hak_landed_cost_frozen(); DROP FUNCTION IF EXISTS hak_landed_cost_line_frozen();");
        }
    }
}
