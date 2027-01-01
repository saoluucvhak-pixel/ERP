using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase80OpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "opening_batches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    code = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    version = table.Column<int>(type: "INTEGER", nullable: false),
                    cutoff = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    fiscal_year_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    currency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    source_system = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    no_opening = table.Column<bool>(type: "INTEGER", nullable: false),
                    no_opening_reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    modules = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    clearing_account_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    expected_lines = table.Column<int>(type: "INTEGER", nullable: true),
                    note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    checked_by = table.Column<Guid>(type: "TEXT", nullable: true),
                    checked_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    row_version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opening_batches", x => x.id);
                    table.ForeignKey(
                        name: "fk_opening_batches_accounts_clearing_account_id",
                        column: x => x.clearing_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_opening_batches_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_opening_batches_fiscal_years_fiscal_year_id",
                        column: x => x.fiscal_year_id,
                        principalTable: "fiscal_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "opening_batch_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    batch_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    content_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    documents = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    released_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opening_batch_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_opening_batch_entries_opening_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "opening_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_opening_batch_entries_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "opening_batch_totals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    batch_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    debit = table.Column<long>(type: "INTEGER", nullable: false),
                    credit = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opening_batch_totals", x => x.id);
                    table.ForeignKey(
                        name: "fk_opening_batch_totals_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_opening_batch_totals_opening_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "opening_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "opening_batch_warehouses",
                columns: table => new
                {
                    batch_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opening_batch_warehouses", x => new { x.batch_id, x.warehouse_id });
                    table.ForeignKey(
                        name: "fk_opening_batch_warehouses_opening_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "opening_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_opening_batch_warehouses_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_opening_batch_entries_batch_id_kind_content_hash",
                table: "opening_batch_entries",
                columns: new[] { "batch_id", "kind", "content_hash" },
                unique: true,
                filter: "released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_opening_batch_entries_company_id_batch_id",
                table: "opening_batch_entries",
                columns: new[] { "company_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_opening_batch_entries_voucher_id",
                table: "opening_batch_entries",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_batch_totals_account_id",
                table: "opening_batch_totals",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_batch_totals_batch_id_account_id",
                table: "opening_batch_totals",
                columns: new[] { "batch_id", "account_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_opening_batch_warehouses_warehouse_id",
                table: "opening_batch_warehouses",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_batches_clearing_account_id",
                table: "opening_batches",
                column: "clearing_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_opening_batches_company_id_code",
                table: "opening_batches",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_opening_batches_company_id_cutoff",
                table: "opening_batches",
                columns: new[] { "company_id", "cutoff" });

            migrationBuilder.CreateIndex(
                name: "ix_opening_batches_fiscal_year_id",
                table: "opening_batches",
                column: "fiscal_year_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "opening_batch_entries");

            migrationBuilder.DropTable(
                name: "opening_batch_totals");

            migrationBuilder.DropTable(
                name: "opening_batch_warehouses");

            migrationBuilder.DropTable(
                name: "opening_batches");
        }
    }
}
