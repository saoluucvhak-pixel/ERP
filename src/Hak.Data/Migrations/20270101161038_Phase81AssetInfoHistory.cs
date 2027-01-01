using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase81AssetInfoHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_account_id_label",
                table: "asset_expense_splits");

            migrationBuilder.AddColumn<int>(
                name: "allocation_kind",
                table: "depreciation_entry_splits",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "center_recorded",
                table: "depreciation_entry_splits",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "depreciation_entry_splits",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_info_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    allocation_kind = table.Column<int>(type: "INTEGER", nullable: true),
                    quantity = table.Column<long>(type: "INTEGER", nullable: true),
                    quantity_unit = table.Column<string>(type: "TEXT", nullable: true),
                    contract_ref = table.Column<string>(type: "TEXT", nullable: true),
                    supplier_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    parent_asset_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    source_repair_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    is_baseline = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_correction = table.Column<bool>(type: "INTEGER", nullable: false),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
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
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_account_id_label_cost_center_id",
                table: "asset_expense_splits",
                columns: new[] { "asset_id", "effective_from", "expense_account_id", "label", "cost_center_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_info_versions_asset_id_sequence",
                table: "asset_info_versions",
                columns: new[] { "asset_id", "sequence" },
                unique: true);

            // Phiên bản thông tin thẻ chỉ được thêm.
            foreach (var op in new[] { "UPDATE", "DELETE" })
                migrationBuilder.Sql($"CREATE TRIGGER trg_asset_info_versions_no_{op.ToLowerInvariant()} BEFORE {op} ON asset_info_versions BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_info_versions");

            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_account_id_label_cost_center_id",
                table: "asset_expense_splits");

            // Bỏ cột trực tiếp: EF dựng lại bảng trên SQLite sẽ làm mất trigger chỉ-thêm.
            foreach (var column in new[] { "allocation_kind", "center_recorded", "cost_center_id" })
                migrationBuilder.Sql($"ALTER TABLE depreciation_entry_splits DROP COLUMN {column};");

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_account_id_label",
                table: "asset_expense_splits",
                columns: new[] { "asset_id", "effective_from", "expense_account_id", "label" },
                unique: true);
        }
    }
}
