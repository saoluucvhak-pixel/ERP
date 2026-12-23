using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "regime_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    from_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fiscal_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                    basis = table.Column<string>(type: "text", nullable: false),
                    notice_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notice_date = table.Column<DateOnly>(type: "date", nullable: true),
                    explanation = table.Column<string>(type: "text", nullable: false),
                    input_json = table.Column<string>(type: "text", nullable: false),
                    result_json = table.Column<string>(type: "text", nullable: true),
                    result_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    applied_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    applied_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "text", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: false)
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

            foreach (var sql in ImmutabilityTriggers.RegimeStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var sql in ImmutabilityTriggers.RegimeDownStatements()) migrationBuilder.Sql(sql);

            migrationBuilder.DropTable(
                name: "account_code_histories");

            migrationBuilder.DropTable(
                name: "regime_changes");

            migrationBuilder.DropColumn(
                name: "regime_version_id",
                table: "fiscal_years");
        }
    }
}
