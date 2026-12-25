using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase43CostEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "quantity_in_stock",
                table: "stock_value_adjustments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "restores_layers",
                table: "stock_movements",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "result_json",
                table: "production_cost_runs",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP COLUMN trực tiếp: EF dựng lại bảng trên SQLite sẽ làm hỏng trigger tham chiếu chéo.
            migrationBuilder.Sql("ALTER TABLE stock_value_adjustments DROP COLUMN quantity_in_stock;");
            migrationBuilder.Sql("ALTER TABLE stock_movements DROP COLUMN restores_layers;");
            migrationBuilder.Sql("ALTER TABLE production_cost_runs DROP COLUMN result_json;");
        }
    }
}
