using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase61TaxBudget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "voucher_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "journal_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_pass_through_fee",
                table: "items",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "liability_account_id",
                table: "items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "fee_amount",
                table: "e_invoice_records",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "budget_control",
                table: "companies",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_center_id",
                table: "commercial_invoice_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_pass_through_fee",
                table: "commercial_invoice_lines",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "budgets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    fiscal_year_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    version = table.Column<int>(type: "INTEGER", nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    submitted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    submitted_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    approved_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    approved_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    close_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budgets", x => x.id);
                    table.ForeignKey(
                        name: "fk_budgets_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budgets_fiscal_years_fiscal_year_id",
                        column: x => x.fiscal_year_id,
                        principalTable: "fiscal_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_payment_thresholds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    legal_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_payment_thresholds", x => x.id);
                    table.ForeignKey(
                        name: "fk_cash_payment_thresholds_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cost_centers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    parent_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    code = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_centers", x => x.id);
                    table.ForeignKey(
                        name: "fk_cost_centers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cost_centers_cost_centers_parent_id",
                        column: x => x.parent_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deferred_schedule_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_start = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_end = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    reversed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    reversed_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    reverse_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deferred_schedule_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_deferred_schedule_runs_accounting_periods_period_id",
                        column: x => x.period_id,
                        principalTable: "accounting_periods",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedule_runs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedule_runs_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_line_marks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_line_marks", x => x.id);
                    table.ForeignKey(
                        name: "fk_tax_line_marks_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tax_line_marks_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vat_apportionments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_to = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    annual = table.Column<bool>(type: "INTEGER", nullable: false),
                    taxable_revenue = table.Column<long>(type: "INTEGER", nullable: false),
                    total_revenue = table.Column<long>(type: "INTEGER", nullable: false),
                    shared_vat = table.Column<long>(type: "INTEGER", nullable: false),
                    exempt_vat = table.Column<long>(type: "INTEGER", nullable: false),
                    non_deductible = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vat_apportionments", x => x.id);
                    table.ForeignKey(
                        name: "fk_vat_apportionments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vat_apportionments_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "budget_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    budget_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    cost_center_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    period_no = table.Column<int>(type: "INTEGER", nullable: true),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budget_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_budget_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budget_lines_budgets_budget_id",
                        column: x => x.budget_id,
                        principalTable: "budgets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budget_lines_cost_centers_cost_center_id",
                        column: x => x.cost_center_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deferred_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    direction = table.Column<int>(type: "INTEGER", nullable: false),
                    method = table.Column<int>(type: "INTEGER", nullable: false),
                    description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    contract_ref = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    total_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    start_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    end_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    deferred_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    target_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    cost_center_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deferred_schedules", x => x.id);
                    table.ForeignKey(
                        name: "fk_deferred_schedules_accounts_deferred_account_id",
                        column: x => x.deferred_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedules_accounts_target_account_id",
                        column: x => x.target_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedules_business_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedules_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedules_cost_centers_cost_center_id",
                        column: x => x.cost_center_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedules_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resource_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    kind = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    tax_code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    unit = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    license_no = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    basis = table.Column<int>(type: "INTEGER", nullable: false),
                    expense_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    cost_center_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_resource_sources", x => x.id);
                    table.ForeignKey(
                        name: "fk_resource_sources_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_resource_sources_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_resource_sources_cost_centers_cost_center_id",
                        column: x => x.cost_center_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "withholding_tax_terms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    contract_no = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    contract_date = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    method = table.Column<int>(type: "INTEGER", nullable: false),
                    vat_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    cit_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    vat_deductible = table.Column<bool>(type: "INTEGER", nullable: false),
                    expense_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    cost_center_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    legal_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_withholding_tax_terms", x => x.id);
                    table.ForeignKey(
                        name: "fk_withholding_tax_terms_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_terms_business_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_terms_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_terms_cost_centers_cost_center_id",
                        column: x => x.cost_center_id,
                        principalTable: "cost_centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deferred_schedule_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    schedule_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    run_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_end = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deferred_schedule_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_deferred_schedule_entries_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedule_entries_deferred_schedule_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "deferred_schedule_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deferred_schedule_entries_deferred_schedules_schedule_id",
                        column: x => x.schedule_id,
                        principalTable: "deferred_schedules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resource_tax_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    source_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_start = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_end = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    extracted_quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    commercial_quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    taxable_quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    unit_price = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    gross_tax = table.Column<long>(type: "INTEGER", nullable: false),
                    relief = table.Column<long>(type: "INTEGER", nullable: false),
                    tax = table.Column<long>(type: "INTEGER", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_resource_tax_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_resource_tax_entries_accounting_periods_period_id",
                        column: x => x.period_id,
                        principalTable: "accounting_periods",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_resource_tax_entries_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_resource_tax_entries_resource_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "resource_sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resource_tax_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    source_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    unit_price = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    legal_basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_resource_tax_rates", x => x.id);
                    table.ForeignKey(
                        name: "fk_resource_tax_rates_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_resource_tax_rates_resource_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "resource_sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "withholding_tax_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    term_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    invoice_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    tax_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    method = table.Column<int>(type: "INTEGER", nullable: false),
                    vat_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    cit_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    currency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    foreign_amount = table.Column<long>(type: "INTEGER", nullable: true),
                    exchange_rate = table.Column<decimal>(type: "TEXT", nullable: true),
                    contract_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    vat_revenue = table.Column<long>(type: "INTEGER", nullable: false),
                    cit_revenue = table.Column<long>(type: "INTEGER", nullable: false),
                    vat_tax = table.Column<long>(type: "INTEGER", nullable: false),
                    cit_tax = table.Column<long>(type: "INTEGER", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_withholding_tax_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_withholding_tax_entries_business_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_entries_commercial_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "commercial_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_entries_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_entries_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_tax_entries_withholding_tax_terms_term_id",
                        column: x => x.term_id,
                        principalTable: "withholding_tax_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_company_id_cost_center_id_posting_date",
                table: "journal_lines",
                columns: new[] { "company_id", "cost_center_id", "posting_date" });

            migrationBuilder.CreateIndex(
                name: "ix_budget_lines_account_id",
                table: "budget_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_lines_budget_id_line_no",
                table: "budget_lines",
                columns: new[] { "budget_id", "line_no" });

            migrationBuilder.CreateIndex(
                name: "ix_budget_lines_company_id_account_id",
                table: "budget_lines",
                columns: new[] { "company_id", "account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_budget_lines_cost_center_id",
                table: "budget_lines",
                column: "cost_center_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_company_id_fiscal_year_id_version",
                table: "budgets",
                columns: new[] { "company_id", "fiscal_year_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_budgets_fiscal_year_id",
                table: "budgets",
                column: "fiscal_year_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_one_approved",
                table: "budgets",
                columns: new[] { "company_id", "fiscal_year_id" },
                unique: true,
                filter: "status = 3");

            migrationBuilder.CreateIndex(
                name: "ix_cash_payment_thresholds_company_id_effective_from",
                table: "cash_payment_thresholds",
                columns: new[] { "company_id", "effective_from" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cost_centers_company_id_code",
                table: "cost_centers",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cost_centers_parent_id",
                table: "cost_centers",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedule_entries_company_id_schedule_id_period_end",
                table: "deferred_schedule_entries",
                columns: new[] { "company_id", "schedule_id", "period_end" });

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedule_entries_run_id_schedule_id",
                table: "deferred_schedule_entries",
                columns: new[] { "run_id", "schedule_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedule_entries_schedule_id",
                table: "deferred_schedule_entries",
                column: "schedule_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_runs_one_active",
                table: "deferred_schedule_runs",
                columns: new[] { "company_id", "period_id" },
                unique: true,
                filter: "status = 1");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedule_runs_period_id",
                table: "deferred_schedule_runs",
                column: "period_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedule_runs_voucher_id",
                table: "deferred_schedule_runs",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_company_id_journal_line_id",
                table: "deferred_schedules",
                columns: new[] { "company_id", "journal_line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_company_id_number",
                table: "deferred_schedules",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_cost_center_id",
                table: "deferred_schedules",
                column: "cost_center_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_deferred_account_id",
                table: "deferred_schedules",
                column: "deferred_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_journal_line_id",
                table: "deferred_schedules",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_partner_id",
                table: "deferred_schedules",
                column: "partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_deferred_schedules_target_account_id",
                table: "deferred_schedules",
                column: "target_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_resource_sources_company_id_code",
                table: "resource_sources",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_resource_sources_cost_center_id",
                table: "resource_sources",
                column: "cost_center_id");

            migrationBuilder.CreateIndex(
                name: "ix_resource_sources_expense_account_id",
                table: "resource_sources",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_resource_tax_entries_company_id_period_end",
                table: "resource_tax_entries",
                columns: new[] { "company_id", "period_end" });

            migrationBuilder.CreateIndex(
                name: "ix_resource_tax_entries_period_id",
                table: "resource_tax_entries",
                column: "period_id");

            migrationBuilder.CreateIndex(
                name: "ix_resource_tax_entries_source_id_period_id",
                table: "resource_tax_entries",
                columns: new[] { "source_id", "period_id" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_resource_tax_rates_company_id",
                table: "resource_tax_rates",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_resource_tax_rates_source_id_effective_from",
                table: "resource_tax_rates",
                columns: new[] { "source_id", "effective_from" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tax_line_marks_company_id_kind",
                table: "tax_line_marks",
                columns: new[] { "company_id", "kind" });

            migrationBuilder.CreateIndex(
                name: "ix_tax_line_marks_journal_line_id_kind",
                table: "tax_line_marks",
                columns: new[] { "journal_line_id", "kind" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vat_apportionments_company_id_period_to",
                table: "vat_apportionments",
                columns: new[] { "company_id", "period_to" });

            migrationBuilder.CreateIndex(
                name: "ix_vat_apportionments_voucher_id",
                table: "vat_apportionments",
                column: "voucher_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_entries_company_id_tax_date",
                table: "withholding_tax_entries",
                columns: new[] { "company_id", "tax_date" });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_entries_invoice_id",
                table: "withholding_tax_entries",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_entries_partner_id",
                table: "withholding_tax_entries",
                column: "partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_entries_term_id",
                table: "withholding_tax_entries",
                column: "term_id");

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_entries_voucher_id",
                table: "withholding_tax_entries",
                column: "voucher_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_terms_company_id_partner_id",
                table: "withholding_tax_terms",
                columns: new[] { "company_id", "partner_id" });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_terms_cost_center_id",
                table: "withholding_tax_terms",
                column: "cost_center_id");

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_terms_expense_account_id",
                table: "withholding_tax_terms",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_withholding_tax_terms_partner_id",
                table: "withholding_tax_terms",
                column: "partner_id");

            // Bảng mới: chỉ thêm, hủy một lần, khoản phân bổ không sửa số, dòng ngân sách chỉ sửa khi còn nháp.
            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            foreach (var t in new[] { "withholding_tax_entries", "vat_apportionments" })
                foreach (var op in new[] { "UPDATE", "DELETE" }) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_{op.ToLowerInvariant()} BEFORE {op} ON {t} {Abort}");
            foreach (var (t, columns) in new (string, string[])[]
                     {
                         ("resource_tax_rates", ["company_id", "source_id", "effective_from", "unit_price", "tax_percent", "legal_basis"]),
                         ("resource_tax_entries", ["company_id", "source_id", "period_id", "extracted_quantity", "commercial_quantity", "taxable_quantity", "unit_price", "tax_percent", "gross_tax", "relief", "tax"]),
                         ("withholding_tax_terms", ["company_id", "partner_id", "contract_no", "method", "vat_percent", "cit_percent", "vat_deductible", "expense_account_id"]),
                         ("cash_payment_thresholds", ["company_id", "effective_from", "amount", "legal_basis"]),
                         ("tax_line_marks", ["company_id", "journal_line_id", "kind"]),
                         ("deferred_schedule_entries", ["company_id", "schedule_id", "run_id", "period_end", "amount"]),
                     })
            {
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} {Abort}");
                migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_frozen BEFORE UPDATE ON {t} WHEN OLD.voided_at IS NOT NULL OR {string.Join(" OR ", System.Linq.Enumerable.Select(columns, c => $"NEW.{c} IS NOT OLD.{c}"))} {Abort}");
            }
            foreach (var t in new[] { "deferred_schedules", "deferred_schedule_runs", "budgets" }) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} {Abort}");
            migrationBuilder.Sql("CREATE TRIGGER trg_deferred_schedules_frozen BEFORE UPDATE ON deferred_schedules WHEN OLD.status = 2 OR " + string.Join(" OR ", System.Linq.Enumerable.Select(
                new[] { "company_id", "number", "direction", "method", "journal_line_id", "total_amount", "start_date", "end_date", "deferred_account_id", "target_account_id", "cost_center_id" }, c => $"NEW.{c} IS NOT OLD.{c}")) + $" {Abort}");
            migrationBuilder.Sql($"CREATE TRIGGER trg_deferred_schedule_runs_frozen BEFORE UPDATE ON deferred_schedule_runs WHEN OLD.status = 2 OR NEW.company_id IS NOT OLD.company_id OR NEW.period_id IS NOT OLD.period_id OR (OLD.voucher_id IS NOT NULL AND NEW.voucher_id IS NOT OLD.voucher_id) {Abort}");
            foreach (var (op, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "OLD"), ("DELETE", "OLD") })
                migrationBuilder.Sql($"CREATE TRIGGER trg_budget_lines_draft_only_{op.ToLowerInvariant()} BEFORE {op} ON budget_lines WHEN (SELECT status FROM budgets WHERE id = {row}.budget_id) <> 1 {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "budget_lines");

            migrationBuilder.DropTable(
                name: "cash_payment_thresholds");

            migrationBuilder.DropTable(
                name: "deferred_schedule_entries");

            migrationBuilder.DropTable(
                name: "resource_tax_entries");

            migrationBuilder.DropTable(
                name: "resource_tax_rates");

            migrationBuilder.DropTable(
                name: "tax_line_marks");

            migrationBuilder.DropTable(
                name: "vat_apportionments");

            migrationBuilder.DropTable(
                name: "withholding_tax_entries");

            migrationBuilder.DropTable(
                name: "budgets");

            migrationBuilder.DropTable(
                name: "deferred_schedule_runs");

            migrationBuilder.DropTable(
                name: "deferred_schedules");

            migrationBuilder.DropTable(
                name: "resource_sources");

            migrationBuilder.DropTable(
                name: "withholding_tax_terms");

            migrationBuilder.DropTable(
                name: "cost_centers");

            migrationBuilder.DropIndex(
                name: "ix_journal_lines_company_id_cost_center_id_posting_date",
                table: "journal_lines");

            // DROP COLUMN của SQLite, không để EF dựng lại bảng: dựng lại sẽ mất trigger bất biến của sổ cái và hóa đơn.
            migrationBuilder.Sql("ALTER TABLE voucher_lines DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE journal_lines DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE items DROP COLUMN is_pass_through_fee;");
            migrationBuilder.Sql("ALTER TABLE items DROP COLUMN liability_account_id;");
            migrationBuilder.Sql("ALTER TABLE e_invoice_records DROP COLUMN fee_amount;");
            migrationBuilder.Sql("ALTER TABLE companies DROP COLUMN budget_control;");
            migrationBuilder.Sql("ALTER TABLE commercial_invoice_lines DROP COLUMN cost_center_id;");
            migrationBuilder.Sql("ALTER TABLE commercial_invoice_lines DROP COLUMN is_pass_through_fee;");
        }
    }
}
