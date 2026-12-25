using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase42PrintLogos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "print_logos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    content_type = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    data = table.Column<byte[]>(type: "BLOB", nullable: false),
                    sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_print_logos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "print_preferences",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    choice_json = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_print_preferences", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_print_logos_company_id_sha256",
                table: "print_logos",
                columns: new[] { "company_id", "sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_print_preferences_company_id_user_id_kind",
                table: "print_preferences",
                columns: new[] { "company_id", "user_id", "kind" },
                unique: true);

            // Tệp logo là một phần của bản in đã phát hành: chỉ thêm, không sửa, không xóa. Tùy chọn in riêng của từng người thì sửa, bỏ tự do.
            migrationBuilder.Sql("CREATE TRIGGER trg_print_logos_no_update BEFORE UPDATE ON print_logos BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_print_logos_no_delete BEFORE DELETE ON print_logos BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "print_logos");

            migrationBuilder.DropTable(
                name: "print_preferences");
        }
    }
}
