using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase55NativePayroll : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "construction_project_id",
                table: "payroll_sheet_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_object_id",
                table: "payroll_sheet_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "settle_journal_line_id",
                table: "payroll_sheet_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "payroll_deduction_per_employee",
                table: "companies",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "construction_handovers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    project_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    work_item = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_construction_handovers", x => x.id);
                    table.ForeignKey(
                        name: "fk_construction_handovers_construction_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "construction_projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_construction_handovers_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "employee_compensations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    employee_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    agreed_salary = table.Column<long>(type: "INTEGER", nullable: false),
                    insurance_salary = table.Column<long>(type: "INTEGER", nullable: false),
                    taxable_allowance = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_allowance = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    allowance_by_days = table.Column<bool>(type: "INTEGER", nullable: false),
                    joins_social_health = table.Column<bool>(type: "INTEGER", nullable: false),
                    joins_unemployment = table.Column<bool>(type: "INTEGER", nullable: false),
                    expense_group = table.Column<int>(type: "INTEGER", nullable: false),
                    cost_object_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    construction_project_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_compensations", x => x.id);
                    table.ForeignKey(
                        name: "fk_employee_compensations_business_partners_employee_id",
                        column: x => x.employee_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_compensations_construction_projects_construction_project_id",
                        column: x => x.construction_project_id,
                        principalTable: "construction_projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_compensations_cost_objects_cost_object_id",
                        column: x => x.cost_object_id,
                        principalTable: "cost_objects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "internal_payroll_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    version = table.Column<int>(type: "INTEGER", nullable: false),
                    period_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_to = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    pay_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    description = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    standard_days = table.Column<long>(type: "INTEGER", nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    sheet_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    confirmed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    confirmed_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_internal_payroll_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_internal_payroll_runs_payroll_sheets_sheet_id",
                        column: x => x.sheet_id,
                        principalTable: "payroll_sheets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payroll_insurance_policies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    employee_social_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    employee_health_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    employee_unemployment_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_social_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_health_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_unemployment_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_union_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    social_health_cap = table.Column<long>(type: "INTEGER", nullable: false),
                    unemployment_cap = table.Column<long>(type: "INTEGER", nullable: false),
                    flat_tax_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    flat_tax_threshold = table.Column<long>(type: "INTEGER", nullable: false),
                    non_resident_tax_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    hours_per_day = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_weekday_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_weekend_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_holiday_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    night_extra_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_monthly_limit = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_yearly_limit = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_exemption = table.Column<int>(type: "INTEGER", nullable: false),
                    legal_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    overtime_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_insurance_policies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "construction_handover_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    handover_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    asset_no = table.Column<int>(type: "INTEGER", nullable: false),
                    asset_name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    asset_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    cost_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_construction_handover_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_construction_handover_lines_accounts_asset_account_id",
                        column: x => x.asset_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_construction_handover_lines_accounts_cost_account_id",
                        column: x => x.cost_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_construction_handover_lines_construction_handovers_handover_id",
                        column: x => x.handover_id,
                        principalTable: "construction_handovers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "internal_payroll_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    run_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    employee_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    expense_group = table.Column<int>(type: "INTEGER", nullable: false),
                    cost_object_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    construction_project_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    actual_days = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_weekday_hours = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_weekend_hours = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_holiday_hours = table.Column<long>(type: "INTEGER", nullable: false),
                    night_hours = table.Column<long>(type: "INTEGER", nullable: false),
                    bonus = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_other = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_other_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    deduction = table.Column<long>(type: "INTEGER", nullable: false),
                    settle_journal_line_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    insurance_base_override = table.Column<long>(type: "INTEGER", nullable: true),
                    tax_override = table.Column<long>(type: "INTEGER", nullable: true),
                    adjust_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    salary = table.Column<long>(type: "INTEGER", nullable: false),
                    allowance = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_allowance = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_pay = table.Column<long>(type: "INTEGER", nullable: false),
                    overtime_exempt = table.Column<long>(type: "INTEGER", nullable: false),
                    gross = table.Column<long>(type: "INTEGER", nullable: false),
                    insurance_base = table.Column<long>(type: "INTEGER", nullable: false),
                    social_insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    health_insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    unemployment_insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_social_insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_health_insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_unemployment_insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    employer_union_fee = table.Column<long>(type: "INTEGER", nullable: false),
                    dependants = table.Column<int>(type: "INTEGER", nullable: false),
                    taxable_income = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_method = table.Column<int>(type: "INTEGER", nullable: false),
                    personal_income_tax = table.Column<long>(type: "INTEGER", nullable: false),
                    net = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_internal_payroll_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_internal_payroll_lines_business_partners_employee_id",
                        column: x => x.employee_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_internal_payroll_lines_construction_projects_construction_project_id",
                        column: x => x.construction_project_id,
                        principalTable: "construction_projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_internal_payroll_lines_cost_objects_cost_object_id",
                        column: x => x.cost_object_id,
                        principalTable: "cost_objects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_internal_payroll_lines_internal_payroll_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "internal_payroll_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_construction_handover_lines_asset_account_id",
                table: "construction_handover_lines",
                column: "asset_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_construction_handover_lines_cost_account_id",
                table: "construction_handover_lines",
                column: "cost_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_construction_handover_lines_handover_id_line_no",
                table: "construction_handover_lines",
                columns: new[] { "handover_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_construction_handovers_company_id_number",
                table: "construction_handovers",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_construction_handovers_project_id",
                table: "construction_handovers",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_construction_handovers_voucher_id",
                table: "construction_handovers",
                column: "voucher_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employee_compensations_company_id_employee_id_effective_from",
                table: "employee_compensations",
                columns: new[] { "company_id", "employee_id", "effective_from" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_compensations_construction_project_id",
                table: "employee_compensations",
                column: "construction_project_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_compensations_cost_object_id",
                table: "employee_compensations",
                column: "cost_object_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_compensations_employee_id",
                table: "employee_compensations",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_lines_construction_project_id",
                table: "internal_payroll_lines",
                column: "construction_project_id");

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_lines_cost_object_id",
                table: "internal_payroll_lines",
                column: "cost_object_id");

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_lines_employee_id",
                table: "internal_payroll_lines",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_lines_run_id_employee_id",
                table: "internal_payroll_lines",
                columns: new[] { "run_id", "employee_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_runs_company_id_number",
                table: "internal_payroll_runs",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_runs_company_id_period_from",
                table: "internal_payroll_runs",
                columns: new[] { "company_id", "period_from" });

            migrationBuilder.CreateIndex(
                name: "ix_internal_payroll_runs_sheet_id",
                table: "internal_payroll_runs",
                column: "sheet_id");

            migrationBuilder.CreateIndex(
                name: "ix_payroll_insurance_policies_company_id_effective_from",
                table: "payroll_insurance_policies",
                columns: new[] { "company_id", "effective_from" });

            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            foreach (var t in new[] { "construction_handovers", "construction_handover_lines" })
                foreach (var op in new[] { "UPDATE", "DELETE" }) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_{op.ToLowerInvariant()} BEFORE {op} ON {t} {Abort}");
            foreach (var t in new[] { "payroll_insurance_policies", "employee_compensations", "internal_payroll_runs" })
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} {Abort}");
            foreach (var (t, columns) in new (string, string[])[]
                     {
                         ("payroll_insurance_policies", ["effective_from", "employee_social_percent", "employee_health_percent", "employee_unemployment_percent", "employer_social_percent", "employer_health_percent", "employer_unemployment_percent",
                             "employer_union_percent", "social_health_cap", "unemployment_cap", "flat_tax_percent", "flat_tax_threshold", "non_resident_tax_percent", "overtime_exemption", "legal_basis"]),
                         ("employee_compensations", ["employee_id", "effective_from", "agreed_salary", "insurance_salary", "taxable_allowance", "exempt_allowance", "expense_group", "cost_object_id", "construction_project_id"]),
                     })
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_frozen BEFORE UPDATE ON {t} WHEN OLD.voided_at IS NOT NULL OR {string.Join(" OR ", System.Linq.Enumerable.Select(columns, c => $"NEW.{c} IS NOT OLD.{c}"))} {Abort}");
            migrationBuilder.Sql($"CREATE TRIGGER trg_internal_payroll_runs_frozen BEFORE UPDATE ON internal_payroll_runs WHEN OLD.status = 3 OR (OLD.status = 2 AND NOT (NEW.status = 3 OR (NEW.status = 1 AND NEW.version = OLD.version + 1))) {Abort}");
            foreach (var (op, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "OLD"), ("DELETE", "OLD") })
                migrationBuilder.Sql($"CREATE TRIGGER trg_internal_payroll_lines_draft_only_{op.ToLowerInvariant()} BEFORE {op} ON internal_payroll_lines WHEN (SELECT status FROM internal_payroll_runs WHERE id = {row}.run_id) <> 1 {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "construction_handover_lines");

            migrationBuilder.DropTable(
                name: "employee_compensations");

            migrationBuilder.DropTable(
                name: "internal_payroll_lines");

            migrationBuilder.DropTable(
                name: "payroll_insurance_policies");

            migrationBuilder.DropTable(
                name: "construction_handovers");

            migrationBuilder.DropTable(
                name: "internal_payroll_runs");

            // DROP COLUMN của SQLite, không để EF dựng lại bảng: dựng lại sẽ mất trigger bất biến của bảng lương.
            migrationBuilder.Sql("ALTER TABLE payroll_sheet_lines DROP COLUMN construction_project_id;");
            migrationBuilder.Sql("ALTER TABLE payroll_sheet_lines DROP COLUMN cost_object_id;");
            migrationBuilder.Sql("ALTER TABLE payroll_sheet_lines DROP COLUMN settle_journal_line_id;");
            migrationBuilder.Sql("ALTER TABLE companies DROP COLUMN payroll_deduction_per_employee;");
        }
    }
}
