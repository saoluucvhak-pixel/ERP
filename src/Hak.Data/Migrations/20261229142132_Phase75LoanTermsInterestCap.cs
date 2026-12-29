using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase75LoanTermsInterestCap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "capitalized_amount",
                table: "loan_interest_entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "capitalization_account_id",
                table: "loan_contracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "capitalization_percent",
                table: "loan_contracts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "capitalize_from",
                table: "loan_contracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "capitalize_to",
                table: "loan_contracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "construction_project_id",
                table: "loan_contracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_related_party",
                table: "loan_contracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "interest_cap_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    cap_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    carry_forward_years = table.Column<int>(type: "INTEGER", nullable: false),
                    legal_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_interest_cap_rules", x => x.id);
                    table.CheckConstraint("ck_interest_cap_rules_values", "cap_percent > 0 AND carry_forward_years >= 0 AND carry_forward_years <= 20");
                    table.ForeignKey(
                        name: "fk_interest_cap_rules_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_loan_contracts_construction_project_id",
                table: "loan_contracts",
                column: "construction_project_id");

            migrationBuilder.CreateIndex(
                name: "ix_interest_cap_rules_company_id_effective_from",
                table: "interest_cap_rules",
                columns: new[] { "company_id", "effective_from" },
                unique: true,
                filter: "voided_at IS NULL");

            // Trần lãi vay: chỉ thêm, hủy một lần. Phần vốn hóa của số trích lãi bất biến như số tiền.
            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            migrationBuilder.Sql($"CREATE TRIGGER trg_interest_cap_rules_no_delete BEFORE DELETE ON interest_cap_rules {Abort}");
            migrationBuilder.Sql("CREATE TRIGGER trg_interest_cap_rules_frozen BEFORE UPDATE ON interest_cap_rules WHEN OLD.voided_at IS NOT NULL OR NEW.company_id IS NOT OLD.company_id OR NEW.effective_from IS NOT OLD.effective_from"
                + $" OR NEW.cap_percent IS NOT OLD.cap_percent OR NEW.carry_forward_years IS NOT OLD.carry_forward_years OR NEW.legal_basis IS NOT OLD.legal_basis {Abort}");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_loan_interest_entries_void_once;");
            migrationBuilder.Sql(VoidOnce(true));
        }

        private static string VoidOnce(bool capitalized) => $"""
            CREATE TRIGGER trg_loan_interest_entries_void_once BEFORE UPDATE ON loan_interest_entries
            WHEN OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL OR NEW.amount IS NOT OLD.amount OR NEW.foreign_amount IS NOT OLD.foreign_amount
              OR NEW.loan_id IS NOT OLD.loan_id OR NEW.run_id IS NOT OLD.run_id OR NEW.period_end IS NOT OLD.period_end{(capitalized ? " OR NEW.capitalized_amount IS NOT OLD.capitalized_amount" : "")}
            BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var t in new[] { "trg_interest_cap_rules_no_delete", "trg_interest_cap_rules_frozen", "trg_loan_interest_entries_void_once" }) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t};");
            migrationBuilder.DropTable(
                name: "interest_cap_rules");

            migrationBuilder.DropIndex(
                name: "ix_loan_contracts_construction_project_id",
                table: "loan_contracts");

            migrationBuilder.Sql("ALTER TABLE loan_interest_entries DROP COLUMN capitalized_amount;");

            migrationBuilder.Sql("ALTER TABLE loan_contracts DROP COLUMN capitalization_account_id;");

            migrationBuilder.Sql("ALTER TABLE loan_contracts DROP COLUMN capitalization_percent;");

            migrationBuilder.Sql("ALTER TABLE loan_contracts DROP COLUMN capitalize_from;");

            migrationBuilder.Sql("ALTER TABLE loan_contracts DROP COLUMN capitalize_to;");

            migrationBuilder.Sql("ALTER TABLE loan_contracts DROP COLUMN construction_project_id;");

            migrationBuilder.Sql("ALTER TABLE loan_contracts DROP COLUMN is_related_party;");
            migrationBuilder.Sql(VoidOnce(false));
        }
    }
}
