using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_repair_id",
                table: "long_term_assets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tax_original_cost_cap",
                table: "long_term_assets",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tax_useful_life_months",
                table: "long_term_assets",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_note",
                table: "long_term_assets",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_provider",
                table: "long_term_assets",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "warranty_until",
                table: "long_term_assets",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "nature",
                table: "asset_repairs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_improvements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repair_id = table.Column<Guid>(type: "uuid", nullable: true),
                    document_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    description = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    voided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    old_cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    old_wear = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    new_cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    new_wear = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    schedule_start = table.Column<DateOnly>(type: "date", nullable: false),
                    remaining_months = table.Column<int>(type: "integer", nullable: true),
                    schedule_end = table.Column<DateOnly>(type: "date", nullable: true),
                    remaining_units = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    declining_factor = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    cert_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    issuer = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    issued_on = table.Column<DateOnly>(type: "date", nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    insurer_partner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    insurer_name = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    sum_insured = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    premium = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    prepaid_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repair_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    resumed_date = table.Column<DateOnly>(type: "date", nullable: true),
                    pause_depreciation = table.Column<bool>(type: "boolean", nullable: false),
                    document_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    reason = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    basis = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    improvement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repair_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    claimed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    claim_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    approved_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sum_insured = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_basis = table.Column<bool>(type: "boolean", nullable: false)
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
                        name: "fk_overhead_allocation_accounts_overhead_allocations_allocatio~",
                        column: x => x.allocation_id,
                        principalTable: "overhead_allocations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "overhead_allocation_shares",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_object_id = table.Column<Guid>(type: "uuid", nullable: false),
                    weight = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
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
                        name: "fk_overhead_allocation_shares_overhead_allocations_allocation_~",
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
                name: "ix_overhead_allocation_accounts_allocation_id_account_id_is_ba~",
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
            migrationBuilder.Sql("INSERT INTO asset_suspensions (id, company_id, asset_id, from_date, pause_depreciation, reason, created_at, created_by) SELECT id, company_id, id, suspended_on, FALSE, COALESCE(suspend_reason, 'Đình chỉ sử dụng'), created_at, created_by FROM long_term_assets WHERE suspended_on IS NOT NULL;");

            foreach (var sql in ImmutabilityTriggers.AssetLifecycleStatements()) migrationBuilder.Sql(sql);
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

            migrationBuilder.DropColumn(
                name: "parent_asset_id",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "source_repair_id",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "tax_original_cost_cap",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "tax_useful_life_months",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "warranty_note",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "warranty_provider",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "warranty_until",
                table: "long_term_assets");

            migrationBuilder.DropColumn(
                name: "nature",
                table: "asset_repairs");
        }
    }
}
