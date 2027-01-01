using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase82AssetInfoHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_accoun~",
                table: "asset_expense_splits");

            migrationBuilder.AddColumn<int>(
                name: "allocation_kind",
                table: "depreciation_entry_splits",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "center_recorded",
                table: "depreciation_entry_splits",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "depreciation_entry_splits",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_info_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    allocation_kind = table.Column<int>(type: "integer", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    quantity_unit = table.Column<string>(type: "text", nullable: true),
                    contract_ref = table.Column<string>(type: "text", nullable: true),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    parent_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_repair_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_baseline = table.Column<bool>(type: "boolean", nullable: false),
                    is_correction = table.Column<bool>(type: "boolean", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_info_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_info_versions_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_accoun~",
                table: "asset_expense_splits",
                columns: new[] { "asset_id", "effective_from", "expense_account_id", "label", "cost_center_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_info_versions_asset_id_sequence",
                table: "asset_info_versions",
                columns: new[] { "asset_id", "sequence" },
                unique: true);

            // Phiên bản thông tin thẻ chỉ được thêm.
            migrationBuilder.Sql("CREATE TRIGGER trg_asset_info_versions_append_only BEFORE UPDATE OR DELETE ON asset_info_versions FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_info_versions");

            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_accoun~",
                table: "asset_expense_splits");

            migrationBuilder.DropColumn(
                name: "allocation_kind",
                table: "depreciation_entry_splits");

            migrationBuilder.DropColumn(
                name: "center_recorded",
                table: "depreciation_entry_splits");

            migrationBuilder.DropColumn(
                name: "cost_center_id",
                table: "depreciation_entry_splits");

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_accoun~",
                table: "asset_expense_splits",
                columns: new[] { "asset_id", "effective_from", "expense_account_id", "label" },
                unique: true);
        }
    }
}
