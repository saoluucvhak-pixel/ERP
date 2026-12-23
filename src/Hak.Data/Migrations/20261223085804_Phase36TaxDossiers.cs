using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase36TaxDossiers : Migration
    {
        private static readonly string[] AppendOnly = ["tax_dossier_events", "tax_form_verifications", "tax_obligation_entries"];
        private static readonly string[] NoDelete = ["tax_dossiers", "tax_obligations", "cit_adjustments", "cit_losses", "cit_loss_uses", "pit_profiles", "pit_dependants", "pit_income_items"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cit_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    year = table.Column<int>(type: "INTEGER", nullable: false),
                    indicator = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: false),
                    legal_basis = table.Column<string>(type: "TEXT", nullable: false),
                    evidence = table.Column<string>(type: "TEXT", nullable: true),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    loss_year = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    reference = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cit_losses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pit_dependants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    employee_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    full_name = table.Column<string>(type: "TEXT", nullable: false),
                    tax_code = table.Column<string>(type: "TEXT", nullable: true),
                    relationship = table.Column<string>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    evidence = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    employee_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    paid_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    sheet_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    insurance = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_withheld = table.Column<long>(type: "INTEGER", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: false),
                    legal_basis = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    employee_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    resident = table.Column<bool>(type: "INTEGER", nullable: false),
                    has_contract = table.Column<bool>(type: "INTEGER", nullable: false),
                    authorizes_settlement = table.Column<bool>(type: "INTEGER", nullable: false),
                    tax_code = table.Column<string>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    tax_type = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    form_key = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    form_code = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    form_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    form_reason = table.Column<string>(type: "TEXT", nullable: true),
                    period_kind = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    period_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_to = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    unit_scope = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    supplement_no = table.Column<int>(type: "INTEGER", nullable: false),
                    attempt = table.Column<int>(type: "INTEGER", nullable: false),
                    previous_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    supplement_reason = table.Column<string>(type: "TEXT", nullable: true),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    data_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    source_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    prepared_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    prepared_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    approved_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    approved_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    submission_reference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    submitted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    submitted_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    receipt_reference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    received_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    decided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    decision_note = table.Column<string>(type: "TEXT", nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    form_key = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    form_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    legal_reference = table.Column<string>(type: "TEXT", nullable: false),
                    verified_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    verified_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_form_verifications", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tax_obligations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    tax_type = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    authority = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    unit_scope = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    period_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    period_to = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    due_date = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_obligations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "cit_loss_uses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    loss_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    year = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    dossier_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    action = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    data_hash = table.Column<string>(type: "TEXT", nullable: false),
                    reference = table.Column<string>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    by = table.Column<Guid>(type: "TEXT", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    dossier_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    label = table.Column<string>(type: "TEXT", nullable: false),
                    computed = table.Column<long>(type: "INTEGER", nullable: true),
                    amount = table.Column<long>(type: "INTEGER", nullable: true),
                    entered = table.Column<bool>(type: "INTEGER", nullable: false),
                    override_reason = table.Column<string>(type: "TEXT", nullable: true),
                    override_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    source_note = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    obligation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    dossier_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    counter_entry_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    reverses_entry_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    reference = table.Column<string>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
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
                name: "ix_tax_dossiers_company_id_form_code_period_from_period_to_unit_scope_supplement_no_attempt",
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
                name: "ix_tax_obligations_company_id_tax_type_authority_unit_scope_period_from_period_to_code",
                table: "tax_obligations",
                columns: new[] { "company_id", "tax_type", "authority", "unit_scope", "period_from", "period_to", "code" },
                unique: true);

            // Tầng thứ hai của bất biến hồ sơ thuế (tầng một: LedgerImmutabilityInterceptor); cùng phạm vi với ImmutabilityTriggers.TaxStatements() của PostgreSQL.
            foreach (var t in AppendOnly) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_update BEFORE UPDATE ON {t} BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            foreach (var t in AppendOnly.Concat(NoDelete)) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            migrationBuilder.Sql("CREATE TRIGGER trg_tax_dossiers_filed_frozen BEFORE UPDATE ON tax_dossiers WHEN OLD.status >= 6 OR (OLD.status >= 4 AND (NEW.status < OLD.status OR NEW.status = 8 OR NEW.company_id IS NOT OLD.company_id OR NEW.tax_type IS NOT OLD.tax_type OR NEW.form_key IS NOT OLD.form_key OR NEW.form_code IS NOT OLD.form_code OR NEW.form_hash IS NOT OLD.form_hash OR NEW.period_from IS NOT OLD.period_from OR NEW.period_to IS NOT OLD.period_to OR NEW.unit_scope IS NOT OLD.unit_scope OR NEW.kind IS NOT OLD.kind OR NEW.supplement_no IS NOT OLD.supplement_no OR NEW.attempt IS NOT OLD.attempt OR NEW.previous_id IS NOT OLD.previous_id OR NEW.data_hash IS NOT OLD.data_hash OR NEW.source_hash IS NOT OLD.source_hash OR NEW.prepared_by IS NOT OLD.prepared_by OR NEW.reviewed_by IS NOT OLD.reviewed_by OR NEW.approved_by IS NOT OLD.approved_by OR NEW.submission_reference IS NOT OLD.submission_reference OR NEW.submitted_at IS NOT OLD.submitted_at OR NEW.submitted_by IS NOT OLD.submitted_by)) BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
            foreach (var (op, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "OLD"), ("DELETE", "OLD") })
                migrationBuilder.Sql($"CREATE TRIGGER trg_tax_dossier_lines_draft_{op.ToLowerInvariant()} BEFORE {op} ON tax_dossier_lines WHEN (SELECT status FROM tax_dossiers WHERE id = {row}.dossier_id) <> 1 BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var t in AppendOnly) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS trg_{t}_no_update;");
            foreach (var t in AppendOnly.Concat(NoDelete)) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS trg_{t}_no_delete;");
            foreach (var t in new[] { "trg_tax_dossiers_filed_frozen", "trg_tax_dossier_lines_draft_insert", "trg_tax_dossier_lines_draft_update", "trg_tax_dossier_lines_draft_delete" }) migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t};");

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
