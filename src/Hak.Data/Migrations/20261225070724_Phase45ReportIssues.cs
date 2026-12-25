using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase45ReportIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "report_issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    package_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    issue_no = table.Column<int>(type: "INTEGER", nullable: false),
                    package_type = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    from_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    to_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    content_sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    replaces_issue_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    points_json = table.Column<string>(type: "TEXT", nullable: false),
                    explanation = table.Column<string>(type: "TEXT", nullable: false),
                    issued_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    issued_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_report_issues", x => x.id);
                    table.ForeignKey(
                        name: "fk_report_issues_report_issues_replaces_issue_id",
                        column: x => x.replaces_issue_id,
                        principalTable: "report_issues",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_report_issues_report_packages_package_id",
                        column: x => x.package_id,
                        principalTable: "report_packages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_report_issues_company_id_package_type_from_date_to_date_issue_no",
                table: "report_issues",
                columns: new[] { "company_id", "package_type", "from_date", "to_date", "issue_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_report_issues_package_id",
                table: "report_issues",
                column: "package_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_report_issues_replaces_issue_id",
                table: "report_issues",
                column: "replaces_issue_id",
                unique: true);

            // Bản phát hành chỉ ghi thêm; đính chính bằng bản thay thế.
            migrationBuilder.Sql("CREATE TRIGGER trg_report_issues_no_update BEFORE UPDATE ON report_issues BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_report_issues_no_delete BEFORE DELETE ON report_issues BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "report_issues");
        }
    }
}
