using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase40FirstPassword : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "must_change_password",
                table: "users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "account_tag_histories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    company_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    account_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    tags = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    valid_to = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_by = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_tag_histories", x => x.id);
                    table.ForeignKey(
                        name: "fk_account_tag_histories_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_tag_histories_account_id_valid_to",
                table: "account_tag_histories",
                columns: new[] { "account_id", "valid_to" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_account_tag_histories_company_id_valid_to",
                table: "account_tag_histories",
                columns: new[] { "company_id", "valid_to" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_tag_histories");

            migrationBuilder.Sql("ALTER TABLE users DROP COLUMN must_change_password;");   // DropColumn dựng lại bảng, làm hỏng trigger tham chiếu bảng này
        }
    }
}
