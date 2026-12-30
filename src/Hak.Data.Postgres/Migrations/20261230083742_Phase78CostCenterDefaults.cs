using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "stock_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "stock_document_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "production_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "payroll_sheet_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "internal_payroll_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "employee_compensations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "asset_repairs",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "warehouses");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "stock_document_lines");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "payroll_sheet_lines");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "internal_payroll_lines");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "employee_compensations");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "asset_repairs");
        }
    }
}
