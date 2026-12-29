using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase70ImportBatchHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "issues_json",
                table: "voucher_import_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "line_count",
                table: "voucher_import_batches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "voucher_import_batches",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Committed");

            migrationBuilder.AddColumn<decimal>(
                name: "total_debit",
                table: "voucher_import_batches",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "line_count",
                table: "voucher_import_batch_links",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "source_line",
                table: "voucher_import_batch_links",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "issues_json",
                table: "voucher_import_batches");

            migrationBuilder.DropColumn(
                name: "line_count",
                table: "voucher_import_batches");

            migrationBuilder.DropColumn(
                name: "status",
                table: "voucher_import_batches");

            migrationBuilder.DropColumn(
                name: "total_debit",
                table: "voucher_import_batches");

            migrationBuilder.DropColumn(
                name: "line_count",
                table: "voucher_import_batch_links");

            migrationBuilder.DropColumn(
                name: "source_line",
                table: "voucher_import_batch_links");
        }
    }
}
