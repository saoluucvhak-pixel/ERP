using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase73ContractPaymentVoucher : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "note",
                table: "contract_milestone_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "cancel_reason",
                table: "contract_milestone_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "voucher_id",
                table: "contract_milestone_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_company_id_voucher_id",
                table: "contract_milestone_payments",
                columns: new[] { "company_id", "voucher_id" });

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_contract_id",
                table: "contract_milestone_payments",
                column: "contract_id");

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_milestone_id_paid_date",
                table: "contract_milestone_payments",
                columns: new[] { "milestone_id", "paid_date" });

            migrationBuilder.CreateIndex(
                name: "ix_contract_milestone_payments_voucher_id",
                table: "contract_milestone_payments",
                column: "voucher_id");

            migrationBuilder.AddForeignKey(
                name: "fk_contract_milestone_payments_contract_milestones_milestone_id",
                table: "contract_milestone_payments",
                column: "milestone_id",
                principalTable: "contract_milestones",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_contract_milestone_payments_contracts_contract_id",
                table: "contract_milestone_payments",
                column: "contract_id",
                principalTable: "contracts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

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
                name: "fk_contract_milestone_payments_contract_milestones_milestone_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropForeignKey(
                name: "fk_contract_milestone_payments_contracts_contract_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropForeignKey(
                name: "fk_contract_milestone_payments_vouchers_voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_contract_milestone_payments_company_id_voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_contract_milestone_payments_contract_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_contract_milestone_payments_milestone_id_paid_date",
                table: "contract_milestone_payments");

            migrationBuilder.DropIndex(
                name: "ix_contract_milestone_payments_voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.DropColumn(
                name: "voucher_id",
                table: "contract_milestone_payments");

            migrationBuilder.AlterColumn<string>(
                name: "note",
                table: "contract_milestone_payments",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "cancel_reason",
                table: "contract_milestone_payments",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);
        }
    }
}
