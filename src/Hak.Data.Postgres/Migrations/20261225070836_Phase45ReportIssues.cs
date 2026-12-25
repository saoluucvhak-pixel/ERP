using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    package_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_no = table.Column<int>(type: "integer", nullable: false),
                    package_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    replaces_issue_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    points_json = table.Column<string>(type: "text", nullable: false),
                    explanation = table.Column<string>(type: "text", nullable: false),
                    issued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: false)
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
                name: "ix_report_issues_company_id_package_type_from_date_to_date_iss~",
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

            foreach (var sql in ImmutabilityTriggers.ReportIssueStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_report_issues_append_only ON report_issues;");

            migrationBuilder.DropTable(
                name: "report_issues");
        }
    }
}
