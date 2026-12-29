using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase73ContractPaymentVoucher : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "voucher_id",
                table: "contract_milestone_payments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_company_id_voucher_id",
                table: "contract_milestone_payments",
                columns: new[] { "company_id", "voucher_id" });

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_voucher_id",
                table: "contract_milestone_payments",
                column: "voucher_id");

            migrationBuilder.AddForeignKey(
                name: "fk_contract_milestone_payments_vouchers_voucher_id",
                table: "contract_milestone_payments",
                column: "voucher_id",
                principalTable: "vouchers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_contract_milestone_payments_vouchers_voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_contract_milestone_payments_company_id_voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_contract_milestone_payments_voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropColumn(
                name: "voucher_id",
                table: "contract_milestone_payments");
        }
    }
}
