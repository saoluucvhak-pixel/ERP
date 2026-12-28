using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase67ResultGroupsCostCenterHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "result_group",
                table: "closing_steps",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cost_center_parent_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_center_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    assumed = table.Column<bool>(type: "boolean", nullable: false),
                    recorded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_center_parent_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_cost_center_parent_changes_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cost_center_parent_changes_cost_centers_cost_center_id",
                        column: x => x.cost_center_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cost_center_parent_changes_cost_centers_parent_id",
                        column: x => x.parent_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cost_center_parent_changes_company_id_cost_center_id_effect~",
                table: "cost_center_parent_changes",
                columns: new[] { "company_id", "cost_center_id", "effective_from" });

            migrationBuilder.CreateIndex(
                name: "ix_cost_center_parent_changes_cost_center_id",
                table: "cost_center_parent_changes",
                column: "cost_center_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_center_parent_changes_parent_id",
                table: "cost_center_parent_changes",
                column: "parent_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cost_center_parent_changes");

            migrationBuilder.DropColumn(
                name: "result_group",
                table: "closing_steps");
        }
    }
}
