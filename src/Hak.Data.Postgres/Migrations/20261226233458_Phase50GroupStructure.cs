using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_inventory_account_id",
                table: "catalog_groups",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_revenue_account_id",
                table: "catalog_groups",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "default_unit",
                table: "catalog_groups",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "asset_kind",
                table: "catalog_groups");

            migrationBuilder.DropColumn(
                name: "default_inventory_account_id",
                table: "catalog_groups");

            migrationBuilder.DropColumn(
                name: "default_revenue_account_id",
                table: "catalog_groups");

            migrationBuilder.DropColumn(
                name: "default_unit",
                table: "catalog_groups");
        }
    }
}
