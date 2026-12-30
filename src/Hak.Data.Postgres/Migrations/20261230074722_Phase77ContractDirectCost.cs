using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase77ContractDirectCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "sales_contract_id",
                table: "voucher_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sales_contract_id",
                table: "journal_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sales_contract_id",
                table: "commercial_invoice_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_company_id_sales_contract_id_posting_date",
                table: "journal_lines",
                columns: new[] { "company_id", "sales_contract_id", "posting_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_journal_lines_company_id_sales_contract_id_posting_date",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "sales_contract_id",
                table: "voucher_lines");

            migrationBuilder.DropColumn(
                name: "sales_contract_id",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "sales_contract_id",
                table: "commercial_invoice_lines");
        }
    }
}
