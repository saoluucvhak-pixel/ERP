using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase49AssetProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "accessories_json",
                table: "long_term_assets",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "capacity",
                table: "long_term_assets",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "handover_date",
                table: "long_term_assets",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "handover_no",
                table: "long_term_assets",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "made_year",
                table: "long_term_assets",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origin",
                table: "long_term_assets",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "specs",
                table: "long_term_assets",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "suspend_reason",
                table: "long_term_assets",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "suspended_on",
                table: "long_term_assets",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "document_no",
                table: "asset_assignments",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "accessories_json",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "capacity",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "handover_date",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "handover_no",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "made_year",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "origin",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "specs",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "suspend_reason",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "suspended_on",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "document_no",
                table: "asset_assignments");
        }
    }
}
