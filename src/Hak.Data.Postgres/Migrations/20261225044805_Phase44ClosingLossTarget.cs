using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Phase44ClosingLossTarget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "debit_target_account_id",
                table: "closing_steps",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_closing_steps_debit_target_account_id",
                table: "closing_steps",
                column: "debit_target_account_id");

            migrationBuilder.AddForeignKey(
                name: "fk_closing_steps_accounts_debit_target_account_id",
                table: "closing_steps",
                column: "debit_target_account_id",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_closing_steps_accounts_debit_target_account_id",
                table: "closing_steps");

            migrationBuilder.DropIndex(
                name: "ix_closing_steps_debit_target_account_id",
                table: "closing_steps");

            migrationBuilder.DropColumn(
                name: "debit_target_account_id",
                table: "closing_steps");
        }
    }
}
