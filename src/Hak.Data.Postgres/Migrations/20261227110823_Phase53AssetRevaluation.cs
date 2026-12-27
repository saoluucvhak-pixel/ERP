using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<int>(type: "integer", nullable: false),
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

            foreach (var sql in ImmutabilityTriggers.RevaluationStatements()) migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_revaluations");
        }
    }
}
