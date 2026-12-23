using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase31AllocationKindAndSplitDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_asset_id_expense_account_id_label",
                table: "asset_expense_splits");

            migrationBuilder.AddColumn<int>(
                name: "allocation_kind",
                table: "long_term_assets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contract_ref",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "quantity",
                table: "long_term_assets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "quantity_unit",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "supplier_id",
                table: "long_term_assets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "effective_from",
                table: "asset_expense_splits",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_account_id_label",
                table: "asset_expense_splits",
                columns: new[] { "asset_id", "effective_from", "expense_account_id", "label" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Bản cũ chỉ giữ một bộ tỷ lệ cho mỗi thẻ: giữ bộ có ngày hiệu lực muộn nhất.
            migrationBuilder.Sql("DELETE FROM asset_expense_splits WHERE effective_from < (SELECT MAX(o.effective_from) FROM asset_expense_splits o WHERE o.asset_id = asset_expense_splits.asset_id);");

            migrationBuilder.DropIndex(
                name: "ix_asset_expense_splits_asset_id_effective_from_expense_account_id_label",
                table: "asset_expense_splits");

            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN allocation_kind;");

            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN contract_ref;");

            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN quantity;");

            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN quantity_unit;");

            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN supplier_id;");

            migrationBuilder.Sql("ALTER TABLE asset_expense_splits DROP COLUMN effective_from;");

            migrationBuilder.CreateIndex(
                name: "ix_asset_expense_splits_asset_id_expense_account_id_label",
                table: "asset_expense_splits",
                columns: new[] { "asset_id", "expense_account_id", "label" },
                unique: true);
        }
    }
}
