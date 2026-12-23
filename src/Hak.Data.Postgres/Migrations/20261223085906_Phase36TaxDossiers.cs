using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase36TaxDossiers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cit_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    indicator = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    legal_basis = table.Column<string>(type: "text", nullable: false),
                    evidence = table.Column<string>(type: "text", nullable: true),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_adjustments", x => x.id);
                    table.ForeignKey(
                        name: "fk_cit_adjustments_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cit_losses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    loss_year = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reference = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_losses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pit_dependants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    tax_code = table.Column<string>(type: "text", nullable: true),
                    relationship = table.Column<string>(type: "text", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    evidence = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pit_dependants", x => x.id);
                    table.ForeignKey(
                        name: "fk_pit_dependants_business_partners_employee_id",
                        column: x => x.employee_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pit_income_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    paid_date = table.Column<DateOnly>(type: "date", nullable: false),
                    sheet_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    insurance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_withheld = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    legal_basis = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pit_income_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_pit_income_items_business_partners_employee_id",
                        column: x => x.employee_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pit_income_items_payroll_sheets_sheet_id",
                        column: x => x.sheet_id,
                        principalTable: "payroll_sheets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pit_profiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    resident = table.Column<bool>(type: "boolean", nullable: false),
                    has_contract = table.Column<bool>(type: "boolean", nullable: false),
                    authorizes_settlement = table.Column<bool>(type: "boolean", nullable: false),
                    tax_code = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pit_profiles", x => x.id);
                    table.ForeignKey(
                        name: "fk_pit_profiles_business_partners_employee_id",
                        column: x => x.employee_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_dossiers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    form_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    form_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    form_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    form_reason = table.Column<string>(type: "text", nullable: true),
                    period_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    unit_scope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    supplement_no = table.Column<int>(type: "integer", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    previous_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplement_reason = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    data_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: false),
                    prepared_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    submission_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    submitted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    receipt_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    received_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "text", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_dossiers", x => x.id);
                    table.ForeignKey(
                        name: "fk_tax_dossiers_tax_dossiers_previous_id",
                        column: x => x.previous_id,
                        principalTable: "tax_dossiers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_form_verifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    form_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    form_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    legal_reference = table.Column<string>(type: "text", nullable: false),
                    verified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    verified_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_form_verifications", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tax_obligations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    authority = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    unit_scope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_obligations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "cit_loss_uses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    loss_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_loss_uses", x => x.id);
                    table.ForeignKey(
                        name: "fk_cit_loss_uses_cit_losses_loss_id",
                        column: x => x.loss_id,
                        principalTable: "cit_losses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_dossier_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dossier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    data_hash = table.Column<string>(type: "text", nullable: false),
                    reference = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_dossier_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_tax_dossier_events_tax_dossiers_dossier_id",
                        column: x => x.dossier_id,
                        principalTable: "tax_dossiers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_dossier_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dossier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    computed = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    entered = table.Column<bool>(type: "boolean", nullable: false),
                    override_reason = table.Column<string>(type: "text", nullable: true),
                    override_by = table.Column<Guid>(type: "uuid", nullable: true),
                    source_note = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_dossier_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_tax_dossier_lines_tax_dossiers_dossier_id",
                        column: x => x.dossier_id,
                        principalTable: "tax_dossiers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_obligation_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    obligation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    dossier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    counter_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reverses_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reference = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_obligation_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_tax_obligation_entries_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tax_obligation_entries_tax_dossiers_dossier_id",
                        column: x => x.dossier_id,
                        principalTable: "tax_dossiers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tax_obligation_entries_tax_obligations_obligation_id",
                        column: x => x.obligation_id,
                        principalTable: "tax_obligations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cit_adjustments_company_id_year",
                table: "cit_adjustments",
                columns: new[] { "company_id", "year" });

            migrationBuilder.CreateIndex(
                name: "ix_cit_adjustments_voucher_id",
                table: "cit_adjustments",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_cit_loss_uses_company_id_year",
                table: "cit_loss_uses",
                columns: new[] { "company_id", "year" });

            migrationBuilder.CreateIndex(
                name: "ix_cit_loss_uses_loss_id",
                table: "cit_loss_uses",
                column: "loss_id");

            migrationBuilder.CreateIndex(
                name: "ix_cit_losses_company_id_loss_year",
                table: "cit_losses",
                columns: new[] { "company_id", "loss_year" });

            migrationBuilder.CreateIndex(
                name: "ix_pit_dependants_company_id_employee_id",
                table: "pit_dependants",
                columns: new[] { "company_id", "employee_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pit_dependants_employee_id",
                table: "pit_dependants",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_pit_income_items_company_id_paid_date",
                table: "pit_income_items",
                columns: new[] { "company_id", "paid_date" });

            migrationBuilder.CreateIndex(
                name: "ix_pit_income_items_employee_id",
                table: "pit_income_items",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_pit_income_items_sheet_id",
                table: "pit_income_items",
                column: "sheet_id");

            migrationBuilder.CreateIndex(
                name: "ix_pit_profiles_company_id_employee_id_effective_from",
                table: "pit_profiles",
                columns: new[] { "company_id", "employee_id", "effective_from" });

            migrationBuilder.CreateIndex(
                name: "ix_pit_profiles_employee_id",
                table: "pit_profiles",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_tax_dossier_events_dossier_id_at",
                table: "tax_dossier_events",
                columns: new[] { "dossier_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_tax_dossier_lines_dossier_id_code",
                table: "tax_dossier_lines",
                columns: new[] { "dossier_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tax_dossiers_company_id_form_code_period_from_period_to_uni~",
                table: "tax_dossiers",
                columns: new[] { "company_id", "form_code", "period_from", "period_to", "unit_scope", "supplement_no", "attempt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tax_dossiers_previous_id",
                table: "tax_dossiers",
                column: "previous_id");

            migrationBuilder.CreateIndex(
                name: "ix_tax_form_verifications_company_id_form_key_form_hash",
                table: "tax_form_verifications",
                columns: new[] { "company_id", "form_key", "form_hash" });

            migrationBuilder.CreateIndex(
                name: "ix_tax_obligation_entries_dossier_id",
                table: "tax_obligation_entries",
                column: "dossier_id");

            migrationBuilder.CreateIndex(
                name: "ix_tax_obligation_entries_journal_line_id",
                table: "tax_obligation_entries",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_tax_obligation_entries_obligation_id",
                table: "tax_obligation_entries",
                column: "obligation_id");

            migrationBuilder.CreateIndex(
                name: "ix_tax_obligation_entries_reverses_entry_id",
                table: "tax_obligation_entries",
                column: "reverses_entry_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tax_obligations_company_id_tax_type_authority_unit_scope_pe~",
                table: "tax_obligations",
                columns: new[] { "company_id", "tax_type", "authority", "unit_scope", "period_from", "period_to", "code" },
                unique: true);

            foreach (var sql in ImmutabilityTriggers.TaxStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var sql in ImmutabilityTriggers.TaxDownStatements()) migrationBuilder.Sql(sql);

            migrationBuilder.DropTable(
                name: "cit_adjustments");

            migrationBuilder.DropTable(
                name: "cit_loss_uses");

            migrationBuilder.DropTable(
                name: "pit_dependants");

            migrationBuilder.DropTable(
                name: "pit_income_items");

            migrationBuilder.DropTable(
                name: "pit_profiles");

            migrationBuilder.DropTable(
                name: "tax_dossier_events");

            migrationBuilder.DropTable(
                name: "tax_dossier_lines");

            migrationBuilder.DropTable(
                name: "tax_form_verifications");

            migrationBuilder.DropTable(
                name: "tax_obligation_entries");

            migrationBuilder.DropTable(
                name: "cit_losses");

            migrationBuilder.DropTable(
                name: "tax_dossiers");

            migrationBuilder.DropTable(
                name: "tax_obligations");
        }
    }
}
