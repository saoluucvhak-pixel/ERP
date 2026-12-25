using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    basis = table.Column<int>(type: "INTEGER", nullable: false),
                    description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    posted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    posted_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    landed_cost_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    landed_cost_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    stock_document_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    stock_line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: true),
                    inventory_part = table.Column<long>(type: "INTEGER", nullable: true),
                    quantity_in_stock = table.Column<long>(type: "INTEGER", nullable: true)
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

            // Sau khi rời trạng thái nháp: bảng chỉ còn đổi từ đã ghi sổ sang đã đảo, dòng nguồn và dòng nhận đứng yên.
            migrationBuilder.Sql("CREATE TRIGGER trg_landed_costs_no_delete BEFORE DELETE ON landed_costs BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_landed_costs_frozen BEFORE UPDATE ON landed_costs
                WHEN OLD.status <> 1 AND (OLD.status <> 2 OR NEW.status <> 3 OR OLD.id <> NEW.id OR OLD.company_id <> NEW.company_id OR OLD.number <> NEW.number OR OLD.posting_date <> NEW.posting_date OR OLD.basis <> NEW.basis
                     OR OLD.description <> NEW.description OR OLD.voucher_id IS NOT NEW.voucher_id OR OLD.created_by <> NEW.created_by OR OLD.created_at <> NEW.created_at OR OLD.posted_by IS NOT NEW.posted_by OR OLD.posted_at IS NOT NEW.posted_at)
                BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;
                """);
            foreach (var t in new[] { "landed_cost_sources", "landed_cost_targets" })
                foreach (var (op, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "OLD"), ("DELETE", "OLD") })
                    migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_{op.ToLowerInvariant()} BEFORE {op} ON {t} WHEN EXISTS (SELECT 1 FROM landed_costs c WHERE c.id = {row}.landed_cost_id AND c.status <> 1) BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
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
        }
    }
}
