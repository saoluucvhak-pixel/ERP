using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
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
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sales_contract_id",
                table: "journal_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sales_contract_id",
                table: "commercial_invoice_lines",
                type: "TEXT",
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

            // DROP COLUMN của SQLite, không để EF dựng lại bảng: dựng lại sẽ mất trigger bất biến của sổ cái và hóa đơn.
            migrationBuilder.Sql("ALTER TABLE voucher_lines DROP COLUMN sales_contract_id;");
            migrationBuilder.Sql("ALTER TABLE journal_lines DROP COLUMN sales_contract_id;");
            migrationBuilder.Sql("ALTER TABLE commercial_invoice_lines DROP COLUMN sales_contract_id;");
        }
    }
}
