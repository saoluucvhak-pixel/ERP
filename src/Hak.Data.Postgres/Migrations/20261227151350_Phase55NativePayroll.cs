using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_object_id",
                table: "payroll_sheet_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "settle_journal_line_id",
                table: "payroll_sheet_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "payroll_deduction_per_employee",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "construction_handovers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    work_item = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    agreed_salary = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    insurance_salary = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    taxable_allowance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    exempt_allowance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    exempt_basis = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    allowance_by_days = table.Column<bool>(type: "boolean", nullable: false),
                    joins_social_health = table.Column<bool>(type: "boolean", nullable: false),
                    joins_unemployment = table.Column<bool>(type: "boolean", nullable: false),
                    expense_group = table.Column<int>(type: "integer", nullable: false),
                    cost_object_id = table.Column<Guid>(type: "uuid", nullable: true),
                    construction_project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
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
                        name: "fk_employee_compensations_construction_projects_construction_p~",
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    pay_date = table.Column<DateOnly>(type: "date", nullable: false),
                    description = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    standard_days = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    sheet_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    confirmed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    employee_social_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employee_health_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employee_unemployment_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_social_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_health_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_unemployment_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_union_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    social_health_cap = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    unemployment_cap = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    flat_tax_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    flat_tax_threshold = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    non_resident_tax_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    hours_per_day = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_weekday_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_weekend_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_holiday_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    night_extra_percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_monthly_limit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_yearly_limit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_exemption = table.Column<int>(type: "integer", nullable: false),
                    legal_basis = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    overtime_basis = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_insurance_policies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "construction_handover_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    handover_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    asset_no = table.Column<int>(type: "integer", nullable: false),
                    asset_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    asset_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    cost_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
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
                        name: "fk_construction_handover_lines_construction_handovers_handover~",
                        column: x => x.handover_id,
                        principalTable: "construction_handovers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "internal_payroll_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expense_group = table.Column<int>(type: "integer", nullable: false),
                    cost_object_id = table.Column<Guid>(type: "uuid", nullable: true),
                    construction_project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actual_days = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_weekday_hours = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_weekend_hours = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_holiday_hours = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    night_hours = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    bonus = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    exempt_other = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    exempt_other_basis = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    deduction = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    settle_journal_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    insurance_base_override = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    tax_override = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    adjust_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    salary = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    allowance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    exempt_allowance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_pay = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overtime_exempt = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    gross = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    insurance_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    social_insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    health_insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    unemployment_insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_social_insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_health_insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_unemployment_insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    employer_union_fee = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    dependants = table.Column<int>(type: "integer", nullable: false),
                    taxable_income = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_method = table.Column<int>(type: "integer", nullable: false),
                    personal_income_tax = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    net = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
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
                        name: "fk_internal_payroll_lines_construction_projects_construction_p~",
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

            foreach (var sql in ImmutabilityTriggers.NativePayrollStatements()) migrationBuilder.Sql(sql);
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

            migrationBuilder.DropColumn(
                name: "construction_project_id",
                table: "payroll_sheet_lines");

            migrationBuilder.DropColumn(
                name: "cost_object_id",
                table: "payroll_sheet_lines");

            migrationBuilder.DropColumn(
                name: "settle_journal_line_id",
                table: "payroll_sheet_lines");

            migrationBuilder.DropColumn(
                name: "payroll_deduction_per_employee",
                table: "companies");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS hak_internal_payroll_lines_draft();");
        }
    }
}
