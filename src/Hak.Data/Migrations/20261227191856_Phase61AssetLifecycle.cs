using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase61AssetLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "parent_asset_id",
                table: "long_term_assets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_repair_id",
                table: "long_term_assets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "tax_original_cost_cap",
                table: "long_term_assets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tax_useful_life_months",
                table: "long_term_assets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_note",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_provider",
                table: "long_term_assets",
                type: "TEXT",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "warranty_until",
                table: "long_term_assets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "nature",
                table: "asset_repairs",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_improvements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    repair_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    document_no = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    description = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    voided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    voided_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    void_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    old_cost = table.Column<long>(type: "INTEGER", nullable: false),
                    old_wear = table.Column<long>(type: "INTEGER", nullable: false),
                    new_cost = table.Column<long>(type: "INTEGER", nullable: false),
                    new_wear = table.Column<long>(type: "INTEGER", nullable: false),
                    schedule_start = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    remaining_months = table.Column<int>(type: "INTEGER", nullable: true),
                    schedule_end = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    remaining_units = table.Column<long>(type: "INTEGER", nullable: true),
                    declining_factor = table.Column<long>(type: "INTEGER", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_improvements", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_improvements_asset_repairs_repair_id",
                        column: x => x.repair_id,
                        principalTable: "asset_repairs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_improvements_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_inspection_certs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    cert_no = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    issuer = table.Column<string>(type: "TEXT", maxLength: 250, nullable: true),
                    issued_on = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    expires_on = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_inspection_certs", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_inspection_certs_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_insurance_policies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    policy_no = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    insurer_partner_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    insurer_name = table.Column<string>(type: "TEXT", maxLength: 250, nullable: true),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    from_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    to_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    sum_insured = table.Column<long>(type: "INTEGER", nullable: false),
                    premium = table.Column<long>(type: "INTEGER", nullable: false),
                    prepaid_asset_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_insurance_policies", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_insurance_policies_business_partners_insurer_partner_id",
                        column: x => x.insurer_partner_id,
                        principalTable: "business_partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_insurance_policies_long_term_assets_prepaid_asset_id",
                        column: x => x.prepaid_asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_insurance_policies_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_repair_cost_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    repair_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_repair_cost_sources", x => x.id);
                    table.CheckConstraint("ck_asset_repair_cost_sources_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_asset_repair_cost_sources_asset_repairs_repair_id",
                        column: x => x.repair_id,
                        principalTable: "asset_repairs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_repair_cost_sources_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_suspensions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    from_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    resumed_date = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    pause_depreciation = table.Column<bool>(type: "INTEGER", nullable: false),
                    document_no = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    reason = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_suspensions", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_suspensions_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "overhead_allocations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    period_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    basis = table.Column<int>(type: "INTEGER", nullable: false),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_overhead_allocations", x => x.id);
                    table.ForeignKey(
                        name: "fk_overhead_allocations_accounting_periods_period_id",
                        column: x => x.period_id,
                        principalTable: "accounting_periods",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_improvement_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    improvement_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_improvement_sources", x => x.id);
                    table.CheckConstraint("ck_asset_improvement_sources_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_asset_improvement_sources_asset_improvements_improvement_id",
                        column: x => x.improvement_id,
                        principalTable: "asset_improvements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_improvement_sources_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_insurance_claims",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    policy_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    repair_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    claimed_on = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    claim_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    approved_amount = table.Column<long>(type: "INTEGER", nullable: true),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_insurance_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_insurance_claims_asset_insurance_policies_policy_id",
                        column: x => x.policy_id,
                        principalTable: "asset_insurance_policies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_insurance_claims_asset_repairs_repair_id",
                        column: x => x.repair_id,
                        principalTable: "asset_repairs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_insurance_claims_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_insurance_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    policy_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    sum_insured = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_insurance_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_insurance_items_asset_insurance_policies_policy_id",
                        column: x => x.policy_id,
                        principalTable: "asset_insurance_policies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_asset_insurance_items_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "overhead_allocation_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    allocation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    is_basis = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_overhead_allocation_accounts", x => x.id);
                    table.ForeignKey(
                        name: "fk_overhead_allocation_accounts_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_overhead_allocation_accounts_overhead_allocations_allocation_id",
                        column: x => x.allocation_id,
                        principalTable: "overhead_allocations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "overhead_allocation_shares",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    allocation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    cost_object_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    weight = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_overhead_allocation_shares", x => x.id);
                    table.ForeignKey(
                        name: "fk_overhead_allocation_shares_cost_objects_cost_object_id",
                        column: x => x.cost_object_id,
                        principalTable: "cost_objects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_overhead_allocation_shares_overhead_allocations_allocation_id",
                        column: x => x.allocation_id,
                        principalTable: "overhead_allocations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_improvement_sources_company_id_journal_line_id",
                table: "asset_improvement_sources",
                columns: new[] { "company_id", "journal_line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_improvement_sources_improvement_id_journal_line_id",
                table: "asset_improvement_sources",
                columns: new[] { "improvement_id", "journal_line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_improvement_sources_journal_line_id",
                table: "asset_improvement_sources",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_improvements_asset_id",
                table: "asset_improvements",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_improvements_company_id_asset_id_date",
                table: "asset_improvements",
                columns: new[] { "company_id", "asset_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_improvements_repair_id",
                table: "asset_improvements",
                column: "repair_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_inspection_certs_asset_id",
                table: "asset_inspection_certs",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_inspection_certs_company_id_asset_id_expires_on",
                table: "asset_inspection_certs",
                columns: new[] { "company_id", "asset_id", "expires_on" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_claims_company_id_repair_id",
                table: "asset_insurance_claims",
                columns: new[] { "company_id", "repair_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_claims_journal_line_id",
                table: "asset_insurance_claims",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_claims_policy_id",
                table: "asset_insurance_claims",
                column: "policy_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_claims_repair_id",
                table: "asset_insurance_claims",
                column: "repair_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_items_asset_id",
                table: "asset_insurance_items",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_items_policy_id_asset_id",
                table: "asset_insurance_items",
                columns: new[] { "policy_id", "asset_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_policies_company_id_policy_no",
                table: "asset_insurance_policies",
                columns: new[] { "company_id", "policy_no" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_policies_company_id_to_date",
                table: "asset_insurance_policies",
                columns: new[] { "company_id", "to_date" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_policies_insurer_partner_id",
                table: "asset_insurance_policies",
                column: "insurer_partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_policies_prepaid_asset_id",
                table: "asset_insurance_policies",
                column: "prepaid_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_insurance_policies_voucher_id",
                table: "asset_insurance_policies",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_repair_cost_sources_company_id_journal_line_id",
                table: "asset_repair_cost_sources",
                columns: new[] { "company_id", "journal_line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_repair_cost_sources_journal_line_id",
                table: "asset_repair_cost_sources",
                column: "journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_repair_cost_sources_repair_id_journal_line_id",
                table: "asset_repair_cost_sources",
                columns: new[] { "repair_id", "journal_line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_suspensions_asset_id",
                table: "asset_suspensions",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_suspensions_company_id_asset_id_from_date",
                table: "asset_suspensions",
                columns: new[] { "company_id", "asset_id", "from_date" });

            migrationBuilder.CreateIndex(
                name: "ix_overhead_allocation_accounts_account_id",
                table: "overhead_allocation_accounts",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_overhead_allocation_accounts_allocation_id_account_id_is_basis",
                table: "overhead_allocation_accounts",
                columns: new[] { "allocation_id", "account_id", "is_basis" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_overhead_allocation_shares_allocation_id_cost_object_id",
                table: "overhead_allocation_shares",
                columns: new[] { "allocation_id", "cost_object_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_overhead_allocation_shares_cost_object_id",
                table: "overhead_allocation_shares",
                column: "cost_object_id");

            migrationBuilder.CreateIndex(
                name: "ix_overhead_allocations_company_id_period_id",
                table: "overhead_allocations",
                columns: new[] { "company_id", "period_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_overhead_allocations_period_id",
                table: "overhead_allocations",
                column: "period_id");
            // Ngày đình chỉ đã khai trên thẻ thành một lần tạm dừng vẫn trích khấu hao, đúng như số đã ghi sổ.
            migrationBuilder.Sql("INSERT INTO asset_suspensions (id, company_id, asset_id, from_date, pause_depreciation, reason, created_at, created_by) SELECT id, company_id, id, suspended_on, 0, COALESCE(suspend_reason, 'Đình chỉ sử dụng'), created_at, created_by FROM long_term_assets WHERE suspended_on IS NOT NULL;");

            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            static string Changed(params string[] columns) => string.Join(" OR ", columns.Select(c => $"NEW.{c} IS NOT OLD.{c}"));
            foreach (var t in new[] { "asset_improvements", "asset_suspensions" }) migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} {Abort}");
            foreach (var op in new[] { "UPDATE", "DELETE" }) migrationBuilder.Sql($"CREATE TRIGGER trg_asset_improvement_sources_no_{op.ToLowerInvariant()} BEFORE {op} ON asset_improvement_sources {Abort}");
            // Lần nâng cấp chỉ được hủy một lần; lần tạm dừng chỉ được ghi ngày dùng lại hoặc hủy.
            migrationBuilder.Sql($"CREATE TRIGGER trg_asset_improvements_frozen BEFORE UPDATE ON asset_improvements WHEN OLD.voided_at IS NOT NULL OR {Changed("company_id", "asset_id", "date", "old_cost", "old_wear", "new_cost", "new_wear", "schedule_start", "remaining_months", "schedule_end", "remaining_units", "declining_factor", "repair_id", "document_no", "description")} {Abort}");
            migrationBuilder.Sql($"CREATE TRIGGER trg_asset_suspensions_frozen BEFORE UPDATE ON asset_suspensions WHEN OLD.cancelled_at IS NOT NULL OR {Changed("company_id", "asset_id", "from_date", "pause_depreciation", "document_no", "reason")} {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_improvement_sources");

            migrationBuilder.DropTable(
                name: "asset_inspection_certs");

            migrationBuilder.DropTable(
                name: "asset_insurance_claims");

            migrationBuilder.DropTable(
                name: "asset_insurance_items");

            migrationBuilder.DropTable(
                name: "asset_repair_cost_sources");

            migrationBuilder.DropTable(
                name: "asset_suspensions");

            migrationBuilder.DropTable(
                name: "overhead_allocation_accounts");

            migrationBuilder.DropTable(
                name: "overhead_allocation_shares");

            migrationBuilder.DropTable(
                name: "asset_improvements");

            migrationBuilder.DropTable(
                name: "asset_insurance_policies");

            migrationBuilder.DropTable(
                name: "overhead_allocations");

            // DROP COLUMN của SQLite, không để EF dựng lại bảng: dựng lại sẽ mất trigger bất biến của thẻ tài sản.
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN parent_asset_id;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN source_repair_id;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN tax_original_cost_cap;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN tax_useful_life_months;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN warranty_note;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN warranty_provider;");
            migrationBuilder.Sql("ALTER TABLE long_term_assets DROP COLUMN warranty_until;");
            migrationBuilder.Sql("ALTER TABLE asset_repairs DROP COLUMN nature;");
        }
    }
}
