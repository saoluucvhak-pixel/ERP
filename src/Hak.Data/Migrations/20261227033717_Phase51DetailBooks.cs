using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase51DetailBooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "construction_projects",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    work_item = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    started_on = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    completed_on = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    budget = table.Column<long>(type: "INTEGER", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_construction_projects", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vat_relief_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    settled = table.Column<bool>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    document_no = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    document_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vat_relief_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "construction_costs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    project_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_construction_costs", x => x.id);
                    table.ForeignKey(
                        name: "fk_construction_costs_construction_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "construction_projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_construction_costs_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_construction_costs_company_id_project_id",
                table: "construction_costs",
                columns: new[] { "company_id", "project_id" });

            migrationBuilder.CreateIndex(
                name: "ix_construction_costs_journal_line_id",
                table: "construction_costs",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_construction_costs_project_id",
                table: "construction_costs",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_construction_projects_company_id_code",
                table: "construction_projects",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vat_relief_entries_company_id_kind_entry_date",
                table: "vat_relief_entries",
                columns: new[] { "company_id", "kind", "entry_date" });

            // Dòng theo dõi thuế được hoàn, miễn giảm: không xóa, đã hủy thì không sửa.
            migrationBuilder.Sql("CREATE TRIGGER trg_vat_relief_entries_no_delete BEFORE DELETE ON vat_relief_entries BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_vat_relief_entries_frozen BEFORE UPDATE ON vat_relief_entries WHEN OLD.voided_at IS NOT NULL OR NEW.amount IS NOT OLD.amount OR NEW.settled IS NOT OLD.settled OR NEW.kind IS NOT OLD.kind OR NEW.entry_date IS NOT OLD.entry_date BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "construction_costs");

            migrationBuilder.DropTable(
                name: "vat_relief_entries");

            migrationBuilder.DropTable(
                name: "construction_projects");
        }
    }
}
