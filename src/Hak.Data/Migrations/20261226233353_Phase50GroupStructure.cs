using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase50GroupStructure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "asset_kind",
                table: "catalog_groups",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_inventory_account_id",
                table: "catalog_groups",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_revenue_account_id",
                table: "catalog_groups",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "default_unit",
                table: "catalog_groups",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP COLUMN của SQLite, không để EF dựng lại bảng.
            migrationBuilder.Sql("ALTER TABLE catalog_groups DROP COLUMN asset_kind;");
            migrationBuilder.Sql("ALTER TABLE catalog_groups DROP COLUMN default_inventory_account_id;");
            migrationBuilder.Sql("ALTER TABLE catalog_groups DROP COLUMN default_revenue_account_id;");
            migrationBuilder.Sql("ALTER TABLE catalog_groups DROP COLUMN default_unit;");
        }
    }
}
