using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase55StockControls : Migration
    {
        private const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";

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
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "match_group_id",
                table: "reconciliation_matches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "payment_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tracking_years",
                table: "debt_write_offs",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "debt_write_off_items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "foreign_amount",
                table: "debt_write_off_items",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                table: "costing_runs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "book_value",
                table: "cash_counts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "cash_counts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "counter_account_id",
                table: "capital_movements",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "capital_movements",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "evidence",
                table: "capital_movements",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "capital_movements",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "foreign_amount",
                table: "capital_movements",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "bank_statements",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "allowance_policies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    brackets_json = table.Column<string>(type: "TEXT", nullable: false),
                    basis = table.Column<string>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allowance_policies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "allowance_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    as_of = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    required = table.Column<long>(type: "INTEGER", nullable: false),
                    existing = table.Column<long>(type: "INTEGER", nullable: false),
                    provision_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    expense_account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    fingerprint = table.Column<string>(type: "TEXT", nullable: false),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    write_off_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    currency = table.Column<string>(type: "TEXT", nullable: true),
                    foreign_amount = table.Column<long>(type: "INTEGER", nullable: true),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    count_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    status = table.Column<int>(type: "INTEGER", nullable: false),
                    members_json = table.Column<string>(type: "TEXT", nullable: false),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    confirmed_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    confirmed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    cancel_reason = table.Column<string>(type: "TEXT", nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    run_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    partner_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    item_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    quantity = table.Column<long>(type: "INTEGER", nullable: true),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    overdue_months = table.Column<int>(type: "INTEGER", nullable: true),
                    percent = table.Column<long>(type: "INTEGER", nullable: true),
                    net_realizable = table.Column<long>(type: "INTEGER", nullable: true),
                    required = table.Column<long>(type: "INTEGER", nullable: false),
                    evidence = table.Column<string>(type: "TEXT", nullable: true)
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    count_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    line_no = table.Column<int>(type: "INTEGER", nullable: false),
                    item_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    book_quantity = table.Column<long>(type: "INTEGER", nullable: true),
                    book_value = table.Column<long>(type: "INTEGER", nullable: true),
                    counted_quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    damaged_quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    surplus_value = table.Column<long>(type: "INTEGER", nullable: true),
                    counter_account_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    cause = table.Column<string>(type: "TEXT", nullable: true)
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
                name: "ix_reconciliation_matches_match_group_id_statement_line_id_journal_line_id",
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

            // Bậc trích, lần trích dự phòng và khoản thu hồi nợ đã xóa chỉ được thêm.
            foreach (var t in new[] { "allowance_policies", "allowance_runs", "allowance_lines", "debt_recoveries" })
                foreach (var op in new[] { "UPDATE", "DELETE" })
                    migrationBuilder.Sql($"CREATE TRIGGER trg_{t}_no_{op.ToLowerInvariant()} BEFORE {op} ON {t} {Abort}");
            migrationBuilder.Sql($"CREATE TRIGGER trg_reconciliation_matches_group_frozen BEFORE UPDATE ON reconciliation_matches WHEN NEW.match_group_id IS NOT OLD.match_group_id {Abort}");
            // Biên bản kiểm kê kho: đã xác nhận thì chỉ đổi trạng thái, đã hủy (4) không đổi nữa; dòng chỉ sửa khi còn nháp (1).
            migrationBuilder.Sql($"CREATE TRIGGER trg_inventory_counts_no_delete BEFORE DELETE ON inventory_counts {Abort}");
            migrationBuilder.Sql($"CREATE TRIGGER trg_inventory_counts_frozen BEFORE UPDATE ON inventory_counts WHEN OLD.status = 4 OR (OLD.status <> 1 AND (NEW.status = 1 OR NEW.number IS NOT OLD.number OR NEW.warehouse_id IS NOT OLD.warehouse_id OR NEW.count_date IS NOT OLD.count_date OR NEW.members_json IS NOT OLD.members_json OR NEW.note IS NOT OLD.note OR NEW.created_by IS NOT OLD.created_by OR NEW.created_at IS NOT OLD.created_at OR NEW.confirmed_by IS NOT OLD.confirmed_by OR NEW.confirmed_at IS NOT OLD.confirmed_at)) {Abort}");
            foreach (var (op, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "OLD"), ("DELETE", "OLD") })
                migrationBuilder.Sql($"CREATE TRIGGER trg_inventory_count_lines_draft_only_{op.ToLowerInvariant()} BEFORE {op} ON inventory_count_lines WHEN (SELECT status FROM inventory_counts WHERE id = {row}.count_id) <> 1 {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Bản trước không có khớp nhóm: bỏ các lần khớp nhóm, dòng sao kê trở lại trạng thái chưa khớp.
            migrationBuilder.Sql("UPDATE bank_statement_lines SET status = 0 WHERE id IN (SELECT statement_line_id FROM reconciliation_matches WHERE match_group_id IS NOT NULL AND voided_at IS NULL);");
            migrationBuilder.Sql("UPDATE reconciliation_matches SET voided_at = created_at, voided_by = created_by, void_reason = 'Hạ phiên bản: bỏ khớp nhóm' WHERE match_group_id IS NOT NULL AND voided_at IS NULL;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_reconciliation_matches_group_frozen;");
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
                name: "ix_reconciliation_matches_match_group_id_statement_line_id_journal_line_id",
                table: "reconciliation_matches");

            migrationBuilder.Sql("ALTER TABLE stock_documents DROP COLUMN inventory_count_id;");

            migrationBuilder.Sql("ALTER TABLE reconciliation_matches DROP COLUMN match_group_id;");

            migrationBuilder.Sql("ALTER TABLE payment_orders DROP COLUMN currency;");

            migrationBuilder.Sql("ALTER TABLE debt_write_offs DROP COLUMN tracking_years;");

            migrationBuilder.Sql("ALTER TABLE debt_write_off_items DROP COLUMN currency;");

            migrationBuilder.Sql("ALTER TABLE debt_write_off_items DROP COLUMN foreign_amount;");

            migrationBuilder.Sql("ALTER TABLE costing_runs DROP COLUMN group_id;");

            migrationBuilder.Sql("ALTER TABLE cash_counts DROP COLUMN book_value;");

            migrationBuilder.Sql("ALTER TABLE cash_counts DROP COLUMN currency;");

            migrationBuilder.Sql("ALTER TABLE capital_movements DROP COLUMN counter_account_id;");

            migrationBuilder.Sql("ALTER TABLE capital_movements DROP COLUMN currency;");

            migrationBuilder.Sql("ALTER TABLE capital_movements DROP COLUMN evidence;");

            migrationBuilder.Sql("ALTER TABLE capital_movements DROP COLUMN exchange_rate;");

            migrationBuilder.Sql("ALTER TABLE capital_movements DROP COLUMN foreign_amount;");

            migrationBuilder.Sql("ALTER TABLE bank_statements DROP COLUMN currency;");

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
        }
    }
}
