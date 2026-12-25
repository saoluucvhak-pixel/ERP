using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase47TaxAppendixLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cit_allocation_units",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    year = table.Column<int>(type: "INTEGER", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    name = table.Column<string>(type: "TEXT", nullable: false),
                    tax_code = table.Column<string>(type: "TEXT", nullable: true),
                    ward = table.Column<string>(type: "TEXT", nullable: true),
                    province = table.Column<string>(type: "TEXT", nullable: true),
                    tax_authority = table.Column<string>(type: "TEXT", nullable: true),
                    cost = table.Column<long>(type: "INTEGER", nullable: false),
                    prior_overpaid = table.Column<long>(type: "INTEGER", nullable: false),
                    paid_in_year = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_allocation_units", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "cit_incentives",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    year = table.Column<int>(type: "INTEGER", nullable: false),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    unit_name = table.Column<string>(type: "TEXT", nullable: false),
                    unit_tax_code = table.Column<string>(type: "TEXT", nullable: true),
                    tax_authority = table.Column<string>(type: "TEXT", nullable: true),
                    other_province = table.Column<bool>(type: "INTEGER", nullable: false),
                    condition = table.Column<string>(type: "TEXT", nullable: false),
                    project_name = table.Column<string>(type: "TEXT", nullable: true),
                    project_code = table.Column<string>(type: "TEXT", nullable: true),
                    field = table.Column<string>(type: "TEXT", nullable: true),
                    expansion_criteria = table.Column<string>(type: "TEXT", nullable: true),
                    rate_years = table.Column<int>(type: "INTEGER", nullable: true),
                    rate_from = table.Column<int>(type: "INTEGER", nullable: true),
                    relief_years = table.Column<int>(type: "INTEGER", nullable: true),
                    relief_from = table.Column<int>(type: "INTEGER", nullable: true),
                    revenue = table.Column<long>(type: "INTEGER", nullable: false),
                    cost = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_income = table.Column<long>(type: "INTEGER", nullable: false),
                    loss_offset = table.Column<long>(type: "INTEGER", nullable: false),
                    standard_rate = table.Column<long>(type: "INTEGER", nullable: false),
                    incentive_rate = table.Column<long>(type: "INTEGER", nullable: false),
                    relief_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    prior_overpaid = table.Column<long>(type: "INTEGER", nullable: false),
                    paid_in_year = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_incentives", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tax_dossier_appendices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    dossier_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    round = table.Column<int>(type: "INTEGER", nullable: false),
                    appendix_key = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    content = table.Column<string>(type: "TEXT", nullable: false),
                    content_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    dossier_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    package_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    taken_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    taken_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_dossier_appendices", x => x.id);
                    table.ForeignKey(
                        name: "fk_tax_dossier_appendices_tax_dossiers_dossier_id",
                        column: x => x.dossier_id,
                        principalTable: "tax_dossiers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cit_allocation_units_company_id_year",
                table: "cit_allocation_units",
                columns: new[] { "company_id", "year" });

            migrationBuilder.CreateIndex(
                name: "ix_cit_incentives_company_id_year",
                table: "cit_incentives",
                columns: new[] { "company_id", "year" });

            migrationBuilder.CreateIndex(
                name: "ix_tax_dossier_appendices_dossier_id_round_appendix_key",
                table: "tax_dossier_appendices",
                columns: new[] { "dossier_id", "round", "appendix_key" },
                unique: true);

            // Phụ lục đã khóa: chỉ thêm trong bước duyệt hoặc bước nộp (trạng thái 2, 3), không sửa, không xóa.
            foreach (var op in new[] { "UPDATE", "DELETE" })
                migrationBuilder.Sql($"CREATE TRIGGER trg_tax_dossier_appendices_no_{op.ToLowerInvariant()} BEFORE {op} ON tax_dossier_appendices BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_tax_dossier_appendices_window BEFORE INSERT ON tax_dossier_appendices WHEN NOT EXISTS (SELECT 1 FROM tax_dossiers d WHERE d.id = NEW.dossier_id AND d.status IN (2, 3)) BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            foreach (var t in new[] { "cit_incentives", "cit_allocation_units" })
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cit_allocation_units");

            migrationBuilder.DropTable(
                name: "cit_incentives");

            migrationBuilder.DropTable(
                name: "tax_dossier_appendices");
        }
    }
}
