using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase74IssueCostAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tài khoản chứng từ nguồn đã ghi phần của hàng đã xuất; dòng ghi trước bản này để trống (không cộng vào lệnh sản xuất, phiếu sửa chữa).
            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                table: "issue_cost_adjustments",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP COLUMN trực tiếp: EF dựng lại bảng trên SQLite sẽ mất trigger chỉ-ghi-thêm của bảng.
            migrationBuilder.Sql("ALTER TABLE issue_cost_adjustments DROP COLUMN account_id;");
        }
    }
}
