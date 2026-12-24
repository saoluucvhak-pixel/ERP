using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase37RegimeChange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "regime_version_id",
                table: "fiscal_years",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "regime_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    from_version_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    to_version_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    fiscal_year_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    basis = table.Column<string>(type: "TEXT", nullable: false),
                    notice_no = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    notice_date = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    explanation = table.Column<string>(type: "TEXT", nullable: false),
                    input_json = table.Column<string>(type: "TEXT", nullable: false),
                    result_json = table.Column<string>(type: "TEXT", nullable: true),
                    result_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    applied_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    applied_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_regime_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_regime_changes_accounting_regime_versions_from_version_id",
                        column: x => x.from_version_id,
                        principalTable: "accounting_regime_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_regime_changes_accounting_regime_versions_to_version_id",
                        column: x => x.to_version_id,
                        principalTable: "accounting_regime_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_regime_changes_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_regime_changes_fiscal_years_fiscal_year_id",
                        column: x => x.fiscal_year_id,
                        principalTable: "fiscal_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_regime_changes_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "account_code_histories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    change_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    parent_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    valid_to = table.Column<DateOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_code_histories", x => x.id);
                    table.ForeignKey(
                        name: "fk_account_code_histories_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_account_code_histories_regime_changes_change_id",
                        column: x => x.change_id,
                        principalTable: "regime_changes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_code_histories_account_id",
                table: "account_code_histories",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_account_code_histories_change_id_account_id",
                table: "account_code_histories",
                columns: new[] { "change_id", "account_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_account_code_histories_company_id_valid_to",
                table: "account_code_histories",
                columns: new[] { "company_id", "valid_to" });

            migrationBuilder.CreateIndex(
                name: "ix_regime_changes_company_id_effective_date",
                table: "regime_changes",
                columns: new[] { "company_id", "effective_date" });

            migrationBuilder.CreateIndex(
                name: "ix_regime_changes_fiscal_year_id",
                table: "regime_changes",
                column: "fiscal_year_id");

            migrationBuilder.CreateIndex(
                name: "ix_regime_changes_from_version_id",
                table: "regime_changes",
                column: "from_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_regime_changes_to_version_id",
                table: "regime_changes",
                column: "to_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_regime_changes_voucher_id",
                table: "regime_changes",
                column: "voucher_id");

            // Số hiệu tài khoản cũ chỉ thêm; hồ sơ chuyển chế độ chỉ sửa khi còn là bản nháp (1). Cùng phạm vi với ImmutabilityTriggers.RegimeStatements() của PostgreSQL.
            migrationBuilder.Sql("CREATE TRIGGER trg_account_code_histories_no_update BEFORE UPDATE ON account_code_histories BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_account_code_histories_no_delete BEFORE DELETE ON account_code_histories BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_regime_changes_no_delete BEFORE DELETE ON regime_changes BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_regime_changes_frozen BEFORE UPDATE ON regime_changes WHEN OLD.status <> 1 BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var trigger in new[] { "trg_account_code_histories_no_update", "trg_account_code_histories_no_delete", "trg_regime_changes_no_delete", "trg_regime_changes_frozen" })
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {trigger};");

            migrationBuilder.DropTable(
                name: "account_code_histories");

            migrationBuilder.DropTable(
                name: "regime_changes");

            // DROP COLUMN gốc của SQLite: tránh EF dựng lại bảng fiscal_years.
            migrationBuilder.Sql("ALTER TABLE fiscal_years DROP COLUMN regime_version_id;");
        }
    }
}
