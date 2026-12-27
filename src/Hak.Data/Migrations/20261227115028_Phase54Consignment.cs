using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase54Consignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "consignment_costs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    record_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    item_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    value = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consignment_costs", x => x.id);
                    table.ForeignKey(
                        name: "fk_consignment_costs_business_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consignment_costs_form_records_record_id",
                        column: x => x.record_id,
                        principalTable: "form_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consignment_costs_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consignment_costs_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "consignment_invoices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    record_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    step = table.Column<int>(type: "INTEGER", nullable: false),
                    invoice_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consignment_invoices", x => x.id);
                    table.ForeignKey(
                        name: "fk_consignment_invoices_commercial_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "commercial_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consignment_invoices_form_records_record_id",
                        column: x => x.record_id,
                        principalTable: "form_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_consignment_costs_company_id_partner_id_item_id_date",
                table: "consignment_costs",
                columns: new[] { "company_id", "partner_id", "item_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_consignment_costs_item_id",
                table: "consignment_costs",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_consignment_costs_partner_id",
                table: "consignment_costs",
                column: "partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_consignment_costs_record_id",
                table: "consignment_costs",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_consignment_costs_voucher_id_item_id",
                table: "consignment_costs",
                columns: new[] { "voucher_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_consignment_invoices_company_id_record_id",
                table: "consignment_invoices",
                columns: new[] { "company_id", "record_id" });

            migrationBuilder.CreateIndex(
                name: "ix_consignment_invoices_invoice_id",
                table: "consignment_invoices",
                column: "invoice_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_consignment_invoices_record_id",
                table: "consignment_invoices",
                column: "record_id");

            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            foreach (var t in new[] { "consignment_costs", "consignment_invoices" })
                foreach (var op in new[] { "UPDATE", "DELETE" }) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_{op.ToLowerInvariant()} BEFORE {op} ON {t} {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consignment_costs");

            migrationBuilder.DropTable(
                name: "consignment_invoices");
        }
    }
}
