using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase34AccessMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "access_modes",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false),
                    direct = table.Column<bool>(type: "INTEGER", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    direct_key_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    owner_has_password = table.Column<bool>(type: "INTEGER", nullable: false),
                    solo = table.Column<bool>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_access_modes", x => x.id);
                    table.ForeignKey(
                        name: "fk_access_modes_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_access_modes_owner_user_id",
                table: "access_modes",
                column: "owner_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "access_modes");
        }
    }
}
