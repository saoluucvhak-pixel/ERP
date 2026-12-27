using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "kind",
                table: "advance_settlement_lines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "partner_id",
                table: "advance_settlement_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "seller_name",
                table: "advance_settlement_lines",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "seller_tax_code",
                table: "advance_settlement_lines",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "settle_journal_line_id",
                table: "advance_settlement_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "settlement_id",
                table: "advance_settlement_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "vat_account_id",
                table: "advance_settlement_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_amount",
                table: "advance_settlement_lines",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_rate",
                table: "advance_settlement_lines",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "department",
                table: "advance_requests",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "overdue_override",
                table: "advance_requests",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payment_order_id",
                table: "advance_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "row_version",
                table: "advance_requests",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "advance_settlements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    round_no = table.Column<int>(type: "integer", nullable: false),
                    settlement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    spent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    refund = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    payroll = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    extra = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    handling = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_final = table.Column<bool>(type: "boolean", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cash_voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cash_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
