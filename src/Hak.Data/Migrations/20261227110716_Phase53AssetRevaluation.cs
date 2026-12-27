using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase53AssetRevaluation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "asset_revaluations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    record_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    asset_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    voucher_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    reason = table.Column<int>(type: "INTEGER", nullable: false),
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
                    table.PrimaryKey("pk_asset_revaluations", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_revaluations_form_records_record_id",
                        column: x => x.record_id,
                        principalTable: "form_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_revaluations_long_term_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "long_term_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_revaluations_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_revaluations_asset_id",
                table: "asset_revaluations",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_revaluations_company_id_asset_id_date",
                table: "asset_revaluations",
                columns: new[] { "company_id", "asset_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_revaluations_record_id",
                table: "asset_revaluations",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_revaluations_voucher_id_asset_id",
                table: "asset_revaluations",
                columns: new[] { "voucher_id", "asset_id" },
                unique: true);

            const string Abort = "BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;";
            foreach (var op in new[] { "UPDATE", "DELETE" }) migrationBuilder.Sql($"CREATE TRIGGER trg_asset_revaluations_no_{op.ToLowerInvariant()} BEFORE {op} ON asset_revaluations {Abort}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_revaluations");
        }
    }
}
