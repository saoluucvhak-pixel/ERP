using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase55StockControls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_reconciliation_matches_company_id_journal_line_id",
                table: "reconciliation_matches");

            migrationBuilder.DropIndex(
                name: "ix_reconciliation_matches_company_id_statement_line_id",
                table: "reconciliation_matches");

            migrationBuilder.AddColumn<Guid>(
                name: "inventory_count_id",
                table: "stock_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "match_group_id",
                table: "reconciliation_matches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "payment_orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tracking_years",
                table: "debt_write_offs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "debt_write_off_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "foreign_amount",
                table: "debt_write_off_items",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                table: "costing_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "book_value",
                table: "cash_counts",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "cash_counts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "counter_account_id",
                table: "capital_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "capital_movements",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "evidence",
                table: "capital_movements",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "capital_movements",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "foreign_amount",
                table: "capital_movements",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "bank_statements",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "allowance_policies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    brackets_json = table.Column<string>(type: "text", nullable: false),
                    basis = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allowance_policies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "allowance_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    required = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    existing = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    provision_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expense_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allowance_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_allowance_runs_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "debt_recoveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    write_off_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "text", nullable: true),
                    foreign_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debt_recoveries", x => x.id);
                    table.ForeignKey(
                        name: "fk_debt_recoveries_debt_write_offs_write_off_id",
                        column: x => x.write_off_id,
                        principalTable: "debt_write_offs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_debt_recoveries_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_counts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    count_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    members_json = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "text", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_counts", x => x.id);
                    table.ForeignKey(
                        name: "fk_inventory_counts_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "allowance_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    partner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    overdue_months = table.Column<int>(type: "integer", nullable: true),
                    percent = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    net_realizable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    required = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    evidence = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allowance_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_allowance_lines_allowance_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "allowance_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_count_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    count_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    book_quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    book_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    counted_quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    damaged_quantity = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    surplus_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    counter_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cause = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_count_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_inventory_count_lines_inventory_counts_count_id",
                        column: x => x.count_id,
                        principalTable: "inventory_counts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inventory_count_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_inventory_count_id",
                table: "stock_documents",
                column: "inventory_count_id",
                filter: "inventory_count_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_matches_company_id_journal_line_id",
                table: "reconciliation_matches",
                columns: new[] { "company_id", "journal_line_id" },
                unique: true,
                filter: "voided_at IS NULL AND match_group_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_matches_company_id_statement_line_id",
                table: "reconciliation_matches",
                columns: new[] { "company_id", "statement_line_id" },
                unique: true,
                filter: "voided_at IS NULL AND match_group_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_matches_match_group_id_statement_line_id_jou~",
                table: "reconciliation_matches",
                columns: new[] { "match_group_id", "statement_line_id", "journal_line_id" },
                unique: true,
                filter: "match_group_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_allowance_lines_run_id_line_no",
                table: "allowance_lines",
                columns: new[] { "run_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_allowance_policies_company_id_effective_from_created_at",
                table: "allowance_policies",
                columns: new[] { "company_id", "effective_from", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_allowance_runs_company_id_kind_as_of",
                table: "allowance_runs",
                columns: new[] { "company_id", "kind", "as_of" });

            migrationBuilder.CreateIndex(
                name: "ix_allowance_runs_company_id_number",
                table: "allowance_runs",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_allowance_runs_voucher_id",
                table: "allowance_runs",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_debt_recoveries_voucher_id",
                table: "debt_recoveries",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_debt_recoveries_write_off_id",
                table: "debt_recoveries",
                column: "write_off_id");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_count_lines_count_id_item_id",
                table: "inventory_count_lines",
                columns: new[] { "count_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_count_lines_count_id_line_no",
                table: "inventory_count_lines",
                columns: new[] { "count_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_count_lines_item_id",
                table: "inventory_count_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_counts_company_id_number",
                table: "inventory_counts",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_counts_company_id_warehouse_id_count_date",
                table: "inventory_counts",
                columns: new[] { "company_id", "warehouse_id", "count_date" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_counts_warehouse_id",
                table: "inventory_counts",
                column: "warehouse_id");

            foreach (var sql in ImmutabilityTriggers.StockControlStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Bản trước không có khớp nhóm: bỏ các lần khớp nhóm, dòng sao kê trở lại trạng thái chưa khớp.
            migrationBuilder.Sql("UPDATE bank_statement_lines SET status = 0 WHERE id IN (SELECT statement_line_id FROM reconciliation_matches WHERE match_group_id IS NOT NULL AND voided_at IS NULL);");
            migrationBuilder.Sql("UPDATE reconciliation_matches SET voided_at = created_at, voided_by = created_by, void_reason = 'Hạ phiên bản: bỏ khớp nhóm' WHERE match_group_id IS NOT NULL AND voided_at IS NULL;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_reconciliation_matches_group_frozen ON reconciliation_matches;");
            migrationBuilder.DropTable(
                name: "allowance_lines");

            migrationBuilder.DropTable(
                name: "allowance_policies");

            migrationBuilder.DropTable(
                name: "debt_recoveries");

            migrationBuilder.DropTable(
                name: "inventory_count_lines");

            migrationBuilder.DropTable(
                name: "allowance_runs");

            migrationBuilder.DropTable(
                name: "inventory_counts");

            migrationBuilder.DropIndex(
                name: "ix_stock_documents_inventory_count_id",
                table: "stock_documents");

            migrationBuilder.DropIndex(
                name: "ix_reconciliation_matches_company_id_journal_line_id",
                table: "reconciliation_matches");

            migrationBuilder.DropIndex(
                name: "ix_reconciliation_matches_company_id_statement_line_id",
                table: "reconciliation_matches");

            migrationBuilder.DropIndex(
                name: "ix_reconciliation_matches_match_group_id_statement_line_id_jou~",
                table: "reconciliation_matches");

            migrationBuilder.DropColumn(
                name: "inventory_count_id",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "match_group_id",
                table: "reconciliation_matches");

            migrationBuilder.DropColumn(
                name: "currency",
                table: "payment_orders");

            migrationBuilder.DropColumn(
                name: "tracking_years",
                table: "debt_write_offs");

            migrationBuilder.DropColumn(
                name: "currency",
                table: "debt_write_off_items");

            migrationBuilder.DropColumn(
                name: "foreign_amount",
                table: "debt_write_off_items");

            migrationBuilder.DropColumn(
                name: "group_id",
                table: "costing_runs");

            migrationBuilder.DropColumn(
                name: "book_value",
                table: "cash_counts");

            migrationBuilder.DropColumn(
                name: "currency",
                table: "cash_counts");

            migrationBuilder.DropColumn(
                name: "counter_account_id",
                table: "capital_movements");

            migrationBuilder.DropColumn(
                name: "currency",
                table: "capital_movements");

            migrationBuilder.DropColumn(
                name: "evidence",
                table: "capital_movements");

            migrationBuilder.DropColumn(
                name: "exchange_rate",
                table: "capital_movements");

            migrationBuilder.DropColumn(
                name: "foreign_amount",
                table: "capital_movements");

            migrationBuilder.DropColumn(
                name: "currency",
                table: "bank_statements");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_matches_company_id_journal_line_id",
                table: "reconciliation_matches",
                columns: new[] { "company_id", "journal_line_id" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_matches_company_id_statement_line_id",
                table: "reconciliation_matches",
                columns: new[] { "company_id", "statement_line_id" },
                unique: true,
                filter: "voided_at IS NULL");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS hak_inventory_count_lines_draft();");
        }
    }
}
