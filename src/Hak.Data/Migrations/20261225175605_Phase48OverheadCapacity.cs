using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase48OverheadCapacity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "capacity_percent",
                table: "production_cost_runs",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "fixed_overhead",
                table: "production_cost_runs",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "normal_output",
                table: "production_cost_runs",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "unabsorbed_overhead",
                table: "production_cost_runs",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP COLUMN trực tiếp: EF dựng lại bảng trên SQLite sẽ làm hỏng trigger tham chiếu chéo.
            migrationBuilder.Sql("ALTER TABLE production_cost_runs DROP COLUMN capacity_percent;");
            migrationBuilder.Sql("ALTER TABLE production_cost_runs DROP COLUMN fixed_overhead;");
            migrationBuilder.Sql("ALTER TABLE production_cost_runs DROP COLUMN normal_output;");
            migrationBuilder.Sql("ALTER TABLE production_cost_runs DROP COLUMN unabsorbed_overhead;");
        }
    }
}
