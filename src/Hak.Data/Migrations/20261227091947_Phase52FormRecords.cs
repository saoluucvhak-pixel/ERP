using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase52FormRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "form_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    form = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    number = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    record_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_from = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    period_to = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    department = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    payroll_sheet_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    values_json = table.Column<string>(type: "TEXT", nullable: false),
                    total = table.Column<long>(type: "INTEGER", nullable: true),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    confirmed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    confirmed_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_records", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_records_business_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_records_payroll_sheets_payroll_sheet_id",
                        column: x => x.payroll_sheet_id,
                        principalTable: "payroll_sheets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_records_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "form_record_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    record_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    item_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    values_json = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_record_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_record_lines_business_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_record_lines_form_records_record_id",
                        column: x => x.record_id,
                        principalTable: "form_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_record_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_record_lines_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_form_record_lines_asset_id",
                table: "form_record_lines",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_record_lines_item_id",
                table: "form_record_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_record_lines_partner_id",
                table: "form_record_lines",
                column: "partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_record_lines_record_id_line_no",
                table: "form_record_lines",
                columns: new[] { "record_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_form_records_company_id_form_number",
                table: "form_records",
                columns: new[] { "company_id", "form", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_form_records_company_id_record_date",
                table: "form_records",
                columns: new[] { "company_id", "record_date" });

            migrationBuilder.CreateIndex(
                name: "ix_form_records_partner_id",
                table: "form_records",
                column: "partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_records_payroll_sheet_id",
                table: "form_records",
                column: "payroll_sheet_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_records_voucher_id",
                table: "form_records",
                column: "voucher_id");

            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            migrationBuilder.Sql($"CREATE TRIGGER trg_form_records_no_delete BEFORE DELETE ON form_records {Abort}");
            migrationBuilder.Sql($"CREATE TRIGGER trg_form_records_frozen BEFORE UPDATE ON form_records WHEN OLD.status = 3 OR (OLD.status = 2 AND (NEW.status <> 3 OR NEW.form IS NOT OLD.form OR NEW.number IS NOT OLD.number OR NEW.record_date IS NOT OLD.record_date OR NEW.period_from IS NOT OLD.period_from OR NEW.period_to IS NOT OLD.period_to OR NEW.department IS NOT OLD.department OR NEW.partner_id IS NOT OLD.partner_id OR NEW.payroll_sheet_id IS NOT OLD.payroll_sheet_id OR NEW.voucher_id IS NOT OLD.voucher_id OR NEW.values_json IS NOT OLD.values_json OR NEW.total IS NOT OLD.total OR NEW.confirmed_at IS NOT OLD.confirmed_at)) {Abort}");
            foreach (var (op, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "OLD"), ("DELETE", "OLD") })
                migrationBuilder.Sql($"CREATE TRIGGER trg_form_record_lines_draft_only_{op.ToLowerInvariant()} BEFORE {op} ON form_record_lines WHEN (SELECT status FROM form_records WHERE id = {row}.record_id) <> 1 {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "form_record_lines");

            migrationBuilder.DropTable(
                name: "form_records");
        }
    }
}
