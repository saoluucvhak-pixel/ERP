using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase48OverheadCapacity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "capacity_percent",
                table: "production_cost_runs",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "fixed_overhead",
                table: "production_cost_runs",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "normal_output",
                table: "production_cost_runs",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "unabsorbed_overhead",
                table: "production_cost_runs",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "capacity_percent",
                table: "production_cost_runs");

            migrationBuilder.DropColumn(
                name: "fixed_overhead",
                table: "production_cost_runs");

            migrationBuilder.DropColumn(
                name: "normal_output",
                table: "production_cost_runs");

            migrationBuilder.DropColumn(
                name: "unabsorbed_overhead",
                table: "production_cost_runs");
        }
    }
}
