using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase39ReportPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "kind",
                table: "production_order_issues",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "report_packages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    package_type = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    to_tax_office = table.Column<bool>(type: "INTEGER", nullable: false),
                    regime = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    from_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    to_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    narratives_json = table.Column<string>(type: "TEXT", nullable: false),
                    narratives_sha256 = table.Column<string>(type: "TEXT", nullable: false),
                    gaps_json = table.Column<string>(type: "TEXT", nullable: false),
                    note = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_report_packages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_report_packages_company_id_to_date",
                table: "report_packages",
                columns: new[] { "company_id", "to_date" });

            // Bộ báo cáo đã chốt bất biến như từng bản chốt bên trong; muốn sửa thì chốt bộ mới.
            migrationBuilder.Sql("CREATE TRIGGER trg_report_packages_no_update BEFORE UPDATE ON report_packages BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_report_packages_no_delete BEFORE DELETE ON report_packages BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "report_packages");

            // DROP COLUMN trực tiếp: EF dựng lại bảng trên SQLite sẽ làm hỏng trigger tham chiếu chéo.
            migrationBuilder.Sql("ALTER TABLE production_order_issues DROP COLUMN kind;");
        }
    }
}
