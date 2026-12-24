using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase39ReportPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "kind",
                table: "production_order_issues",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "report_packages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    package_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    to_tax_office = table.Column<bool>(type: "boolean", nullable: false),
                    regime = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    narratives_json = table.Column<string>(type: "text", nullable: false),
                    narratives_sha256 = table.Column<string>(type: "text", nullable: false),
                    gaps_json = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_report_packages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_report_packages_company_id_to_date",
                table: "report_packages",
                columns: new[] { "company_id", "to_date" });

            foreach (var sql in ImmutabilityTriggers.ReportPackageStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_report_packages_append_only ON report_packages;");

            migrationBuilder.DropTable(
                name: "report_packages");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "production_order_issues");
        }
    }
}
