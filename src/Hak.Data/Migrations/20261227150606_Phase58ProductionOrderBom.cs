using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase58ProductionOrderBom : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "production_order_bom_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    order_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    raw_item_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    quantity_per_unit = table.Column<long>(type: "INTEGER", nullable: false),
                    scrap_rate = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_order_bom_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_production_order_bom_lines_items_raw_item_id",
                        column: x => x.raw_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_order_bom_lines_production_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "production_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_production_order_bom_lines_order_id_raw_item_id",
                table: "production_order_bom_lines",
                columns: new[] { "order_id", "raw_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_production_order_bom_lines_raw_item_id",
                table: "production_order_bom_lines",
                column: "raw_item_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "production_order_bom_lines");
        }
    }
}
