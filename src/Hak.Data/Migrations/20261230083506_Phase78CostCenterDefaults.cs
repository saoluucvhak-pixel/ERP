using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase78CostCenterDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "warehouses",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "stock_movements",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "stock_document_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "production_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "payroll_sheet_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "internal_payroll_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "employee_compensations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "asset_repairs",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Xóa cột tại chỗ, không dựng lại bảng: giữ trigger bất biến của stock_movements, payroll_sheet_lines.
            migrationBuilder.Sql("ALTER TABLE warehouses DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE stock_movements DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE stock_document_lines DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE production_orders DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE payroll_sheet_lines DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE internal_payroll_lines DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE employee_compensations DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE asset_repairs DROP COLUMN cost_center_id;");
        }
    }
}
