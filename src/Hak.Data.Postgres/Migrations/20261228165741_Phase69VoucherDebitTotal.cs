using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase69VoucherDebitTotal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "total_debit_stored",
                table: "vouchers",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            // Viết tay: điền tổng Nợ cho chứng từ đã có, khóa cột khi đã ghi sổ.
            foreach (var sql in ImmutabilityTriggers.VoucherTotalStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var sql in ImmutabilityTriggers.VoucherTotalDownStatements()) migrationBuilder.Sql(sql);

            migrationBuilder.DropColumn(
                name: "total_debit_stored",
                table: "vouchers");
        }
    }
}
