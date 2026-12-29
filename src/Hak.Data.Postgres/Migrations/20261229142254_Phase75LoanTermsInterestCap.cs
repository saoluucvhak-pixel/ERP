using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase75LoanTermsInterestCap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "capitalized_amount",
                table: "loan_interest_entries",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "capitalization_account_id",
                table: "loan_contracts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "capitalization_percent",
                table: "loan_contracts",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "capitalize_from",
                table: "loan_contracts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "capitalize_to",
                table: "loan_contracts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "construction_project_id",
                table: "loan_contracts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_related_party",
                table: "loan_contracts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "interest_cap_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    cap_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    carry_forward_years = table.Column<int>(type: "integer", nullable: false),
                    legal_basis = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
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
            migrationBuilder.Sql("CREATE TRIGGER trg_interest_cap_rules_no_delete BEFORE DELETE ON interest_cap_rules FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();");
            migrationBuilder.Sql("CREATE TRIGGER trg_interest_cap_rules_frozen BEFORE UPDATE ON interest_cap_rules FOR EACH ROW WHEN (OLD.voided_at IS NOT NULL OR NEW.company_id IS DISTINCT FROM OLD.company_id"
                + " OR NEW.effective_from IS DISTINCT FROM OLD.effective_from OR NEW.cap_percent IS DISTINCT FROM OLD.cap_percent OR NEW.carry_forward_years IS DISTINCT FROM OLD.carry_forward_years"
                + " OR NEW.legal_basis IS DISTINCT FROM OLD.legal_basis) EXECUTE FUNCTION hak_ledger_immutable();");
            migrationBuilder.Sql(VoidOnce(true));
        }

        private static string VoidOnce(bool capitalized) => $$"""
            CREATE OR REPLACE FUNCTION hak_loan_interest_entries_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL OR NEW.amount IS DISTINCT FROM OLD.amount
                 OR NEW.foreign_amount IS DISTINCT FROM OLD.foreign_amount OR NEW.loan_id IS DISTINCT FROM OLD.loan_id
                 OR NEW.run_id IS DISTINCT FROM OLD.run_id OR NEW.period_end IS DISTINCT FROM OLD.period_end{{(capitalized ? " OR NEW.capitalized_amount IS DISTINCT FROM OLD.capitalized_amount" : "")}} THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var t in new[] { "trg_interest_cap_rules_no_delete", "trg_interest_cap_rules_frozen" }) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t} ON interest_cap_rules;");
            migrationBuilder.Sql(VoidOnce(false));
            migrationBuilder.DropTable(
                name: "interest_cap_rules");

            migrationBuilder.DropIndex(
                name: "ix_loan_contracts_construction_project_id",
                table: "loan_contracts");

            migrationBuilder.DropColumn(
                name: "capitalized_amount",
                table: "loan_interest_entries");

            migrationBuilder.DropColumn(
                name: "capitalization_account_id",
                table: "loan_contracts");

            migrationBuilder.DropColumn(
                name: "capitalization_percent",
                table: "loan_contracts");

            migrationBuilder.DropColumn(
                name: "capitalize_from",
                table: "loan_contracts");

            migrationBuilder.DropColumn(
                name: "capitalize_to",
                table: "loan_contracts");

            migrationBuilder.DropColumn(
                name: "construction_project_id",
                table: "loan_contracts");

            migrationBuilder.DropColumn(
                name: "is_related_party",
                table: "loan_contracts");
        }
    }
}
