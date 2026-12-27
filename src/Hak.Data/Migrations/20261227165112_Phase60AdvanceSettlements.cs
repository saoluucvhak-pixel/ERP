using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase60AdvanceSettlements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "invoice_series",
                table: "advance_settlement_lines",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "kind",
                table: "advance_settlement_lines",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "partner_id",
                table: "advance_settlement_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "seller_name",
                table: "advance_settlement_lines",
                type: "TEXT",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "seller_tax_code",
                table: "advance_settlement_lines",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "settle_journal_line_id",
                table: "advance_settlement_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "settlement_id",
                table: "advance_settlement_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "vat_account_id",
                table: "advance_settlement_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "vat_amount",
                table: "advance_settlement_lines",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "vat_rate",
                table: "advance_settlement_lines",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "department",
                table: "advance_requests",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "overdue_override",
                table: "advance_requests",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payment_order_id",
                table: "advance_requests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "row_version",
                table: "advance_requests",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "advance_settlements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    advance_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    round_no = table.Column<int>(type: "INTEGER", nullable: false),
                    settlement_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    spent = table.Column<long>(type: "INTEGER", nullable: false),
                    refund = table.Column<long>(type: "INTEGER", nullable: false),
                    payroll = table.Column<long>(type: "INTEGER", nullable: false),
                    extra = table.Column<long>(type: "INTEGER", nullable: false),
                    handling = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    is_final = table.Column<bool>(type: "INTEGER", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    cash_voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    payment_order_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    cash_account_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_advance_settlements", x => x.id);
                    table.ForeignKey(
                        name: "fk_advance_settlements_advance_requests_advance_id",
                        column: x => x.advance_id,
                        principalTable: "advance_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_advance_settlement_lines_settlement_id",
                table: "advance_settlement_lines",
                column: "settlement_id");

            migrationBuilder.CreateIndex(
                name: "ix_advance_settlements_advance_id_round_no",
                table: "advance_settlements",
                columns: new[] { "advance_id", "round_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_advance_settlements_company_id_settlement_date",
                table: "advance_settlements",
                columns: new[] { "company_id", "settlement_date" });

            migrationBuilder.AddForeignKey(
                name: "fk_advance_settlement_lines_advance_settlements_settlement_id",
                table: "advance_settlement_lines",
                column: "settlement_id",
                principalTable: "advance_settlements",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_advance_settlement_lines_advance_settlements_settlement_id",
                table: "advance_settlement_lines");

            migrationBuilder.DropTable(
                name: "advance_settlements");

            migrationBuilder.DropIndex(
                name: "ix_advance_settlement_lines_settlement_id",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "invoice_series",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "partner_id",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "seller_name",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "seller_tax_code",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "settle_journal_line_id",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "settlement_id",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "vat_account_id",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "vat_amount",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "vat_rate",
                table: "advance_settlement_lines");

            migrationBuilder.DropColumn(
                name: "department",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "overdue_override",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "payment_order_id",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "advance_requests");
        }
    }
}
