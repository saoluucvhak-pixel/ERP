using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase76LotsSerials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "lots_json",
                table: "stock_document_lines",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "costing_method",
                table: "items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "tracks_lot",
                table: "items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "tracks_serial",
                table: "items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "lots_json",
                table: "inventory_count_lines",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stock_lots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    is_serial = table.Column<bool>(type: "boolean", nullable: false),
                    manufactured_date = table.Column<DateOnly>(type: "date", nullable: true),
                    expiry_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_lots", x => x.id);
                    table.CheckConstraint("ck_stock_lots_dates", "expiry_date IS NULL OR manufactured_date IS NULL OR expiry_date >= manufactured_date");
                    table.ForeignKey(
                        name: "fk_stock_lots_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_lot_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    adjustment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_lot_entries", x => x.id);
                    table.CheckConstraint("ck_stock_lot_entries_source", "(movement_id IS NOT NULL AND quantity <> 0) OR (adjustment_id IS NOT NULL AND quantity = 0)");
                    table.ForeignKey(
                        name: "fk_stock_lot_entries_stock_lots_lot_id",
                        column: x => x.lot_id,
                        principalTable: "stock_lots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lot_entries_stock_movements_movement_id",
                        column: x => x.movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lot_entries_stock_value_adjustments_adjustment_id",
                        column: x => x.adjustment_id,
                        principalTable: "stock_value_adjustments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_lot_entries_adjustment_id",
                table: "stock_lot_entries",
                column: "adjustment_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lot_entries_company_id_item_id_warehouse_id_lot_id_se~",
                table: "stock_lot_entries",
                columns: new[] { "company_id", "item_id", "warehouse_id", "lot_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_lot_entries_lot_id",
                table: "stock_lot_entries",
                column: "lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lot_entries_movement_id",
                table: "stock_lot_entries",
                column: "movement_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_company_id_expiry_date",
                table: "stock_lots",
                columns: new[] { "company_id", "expiry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_company_id_item_id_code",
                table: "stock_lots",
                columns: new[] { "company_id", "item_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_item_id",
                table: "stock_lots",
                column: "item_id");

            // Lô và sổ lô: chỉ thêm, không sửa, không xóa.
            foreach (var t in new[] { "stock_lots", "stock_lot_entries" })
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var t in new[] { "stock_lots", "stock_lot_entries" }) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS trg_{t}_append_only ON {t};");
            migrationBuilder.DropTable(
                name: "stock_lot_entries");

            migrationBuilder.DropTable(
                name: "stock_lots");

            migrationBuilder.DropColumn(
                name: "lots_json",
                table: "stock_document_lines");

            migrationBuilder.DropColumn(
                name: "costing_method",
                table: "items");

            migrationBuilder.DropColumn(
                name: "tracks_lot",
                table: "items");

            migrationBuilder.DropColumn(
                name: "tracks_serial",
                table: "items");

            migrationBuilder.DropColumn(
                name: "lots_json",
                table: "inventory_count_lines");
        }
    }
}
