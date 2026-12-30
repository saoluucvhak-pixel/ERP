using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase79CitRelatedPartyYears : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cit_related_party_years",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    year = table.Column<int>(type: "INTEGER", nullable: false),
                    has_related_party = table.Column<bool>(type: "INTEGER", nullable: false),
                    basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_related_party_years", x => x.id);
                    table.ForeignKey(
                        name: "fk_cit_related_party_years_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cit_related_party_years_company_id_year",
                table: "cit_related_party_years",
                columns: new[] { "company_id", "year" },
                unique: true,
                filter: "voided_at IS NULL");

            // Khai có giao dịch liên kết theo năm: chỉ thêm, hủy một lần.
            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            migrationBuilder.Sql($"CREATE TRIGGER trg_cit_related_party_years_no_delete BEFORE DELETE ON cit_related_party_years {Abort}");
            migrationBuilder.Sql("CREATE TRIGGER trg_cit_related_party_years_frozen BEFORE UPDATE ON cit_related_party_years WHEN OLD.voided_at IS NOT NULL OR NEW.company_id IS NOT OLD.company_id OR NEW.year IS NOT OLD.year"
                + $" OR NEW.has_related_party IS NOT OLD.has_related_party OR NEW.basis IS NOT OLD.basis {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var t in new[] { "trg_cit_related_party_years_no_delete", "trg_cit_related_party_years_frozen" }) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t};");
            migrationBuilder.DropTable(
                name: "cit_related_party_years");
        }
    }
}
