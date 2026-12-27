using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    form = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    record_date = table.Column<DateOnly>(type: "date", nullable: false),
                    period_from = table.Column<DateOnly>(type: "date", nullable: true),
                    period_to = table.Column<DateOnly>(type: "date", nullable: true),
                    department = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    partner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payroll_sheet_id = table.Column<Guid>(type: "uuid", nullable: true),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    values_json = table.Column<string>(type: "text", nullable: false),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    confirmed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    partner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    values_json = table.Column<string>(type: "text", nullable: false)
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

            foreach (var sql in ImmutabilityTriggers.FormRecordStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "form_record_lines");

            migrationBuilder.DropTable(
                name: "form_records");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS hak_form_record_lines_draft();");
        }
    }
}
