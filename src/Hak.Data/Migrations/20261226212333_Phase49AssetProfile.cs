using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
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
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "capacity",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "handover_date",
                table: "long_term_assets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "handover_no",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "made_year",
                table: "long_term_assets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origin",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "specs",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "suspend_reason",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "suspended_on",
                table: "long_term_assets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "document_no",
                table: "asset_assignments",
                type: "TEXT",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP COLUMN của SQLite, không để EF dựng lại bảng: dựng lại sẽ mất trigger bất biến của thẻ tài sản.
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN accessories_json;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN capacity;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN handover_date;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN handover_no;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN made_year;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN origin;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN specs;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN suspend_reason;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN suspended_on;");
            migrationBuilder.Sql("ALTER TABLE asset_assignments DROP COLUMN document_no;");
        }
    }
}
