using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase55InvoiceAdvanceDifference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "advance_difference",
                table: "commercial_invoice_lines",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP COLUMN trực tiếp: để EF dựng lại bảng sẽ làm mất trigger bất biến của dòng hóa đơn.
            migrationBuilder.Sql("ALTER TABLE commercial_invoice_lines DROP COLUMN advance_difference;");
        }
    }
}
