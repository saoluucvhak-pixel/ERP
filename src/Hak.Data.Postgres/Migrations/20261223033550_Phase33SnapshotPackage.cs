using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase33SnapshotPackage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "package_id",
                table: "report_snapshots",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "periods_locked",
                table: "report_snapshots",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "package_id",
                table: "report_snapshots");

            migrationBuilder.DropColumn(
                name: "periods_locked",
                table: "report_snapshots");
        }
    }
}
