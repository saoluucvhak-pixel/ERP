using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase41PrintTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attached_count",
                table: "vouchers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "companies",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "document_print_facts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    document_type = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    document_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    facts_json = table.Column<string>(type: "TEXT", nullable: false),
                    captured_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    captured_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_print_facts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "print_templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    version = table.Column<int>(type: "INTEGER", nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    layout_json = table.Column<string>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    retired_from = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    approved_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    approved_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    retired_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    retired_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_print_templates", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_document_print_facts_company_id_document_type_document_id",
                table: "document_print_facts",
                columns: new[] { "company_id", "document_type", "document_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_print_templates_company_id_kind_version",
                table: "print_templates",
                columns: new[] { "company_id", "kind", "version" },
                unique: true);

            // Bản chụp thông tin in lúc ghi sổ là chứng cứ; mẫu đã duyệt giữ nguyên bố cục, chỉ được ngừng dùng.
            migrationBuilder.Sql("CREATE TRIGGER trg_document_print_facts_no_update BEFORE UPDATE ON document_print_facts BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_document_print_facts_no_delete BEFORE DELETE ON document_print_facts BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_print_templates_no_delete BEFORE DELETE ON print_templates BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_print_templates_approved_frozen BEFORE UPDATE ON print_templates
                WHEN OLD.status <> 1 AND (NEW.layout_json IS NOT OLD.layout_json OR NEW.name IS NOT OLD.name OR NEW.kind IS NOT OLD.kind
                    OR NEW.version IS NOT OLD.version OR NEW.effective_from IS NOT OLD.effective_from OR NEW.company_id IS NOT OLD.company_id)
                BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;
                """);
            // Các ô in trên phiếu thu, chi chưa có trong trg_vouchers_posted_frozen: khóa thêm khi chứng từ đã ghi sổ.
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_vouchers_print_frozen BEFORE UPDATE ON vouchers
                WHEN OLD.status IN (4, 5) AND (NEW.attached_count IS NOT OLD.attached_count OR NEW.counterparty_name IS NOT OLD.counterparty_name
                    OR NEW.counterparty_unit IS NOT OLD.counterparty_unit)
                BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vouchers_print_frozen;");

            migrationBuilder.DropTable(
                name: "document_print_facts");

            migrationBuilder.DropTable(
                name: "print_templates");

            // DROP COLUMN trực tiếp: EF dựng lại bảng trên SQLite sẽ làm hỏng trigger tham chiếu chéo.
            migrationBuilder.Sql("ALTER TABLE vouchers DROP COLUMN attached_count;");
            migrationBuilder.Sql("ALTER TABLE companies DROP COLUMN address;");
        }
    }
}
