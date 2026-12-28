using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hak.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase65VoucherDebitTotal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "total_debit_stored",
                table: "vouchers",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            // Viết tay: điền tổng Nợ cho chứng từ đã có. Trigger khóa sổ chặn mọi cột của chứng từ đã đảo nên bỏ tạm rồi tạo lại, lần này khóa cả cột tổng.
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vouchers_posted_frozen;");
            migrationBuilder.Sql("UPDATE vouchers SET total_debit_stored = COALESCE((SELECT SUM(l.amount) FROM voucher_lines l WHERE l.voucher_id = vouchers.id AND l.side = 1), 0);");
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_vouchers_posted_frozen BEFORE UPDATE ON vouchers
                WHEN OLD.status IN (4, 5) AND NOT (
                    OLD.status = 4 AND NEW.status IN (4, 5)
                    AND NEW.company_id IS OLD.company_id AND NEW.number IS OLD.number
                    AND NEW.voucher_type IS OLD.voucher_type AND NEW.posting_date IS OLD.posting_date
                    AND NEW.voucher_date IS OLD.voucher_date AND NEW.description IS OLD.description
                    AND NEW.currency_code IS OLD.currency_code AND NEW.fiscal_year_id IS OLD.fiscal_year_id
                    AND NEW.posted_by IS OLD.posted_by AND NEW.posted_at IS OLD.posted_at
                    AND NEW.business_event IS OLD.business_event AND NEW.posting_rule_id IS OLD.posting_rule_id
                    AND NEW.posting_rule_version IS OLD.posting_rule_version AND NEW.main_account_id IS OLD.main_account_id
                    AND NEW.partner_id IS OLD.partner_id
                    AND NEW.total_debit_stored IS OLD.total_debit_stored)
                BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vouchers_posted_frozen;");
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_vouchers_posted_frozen BEFORE UPDATE ON vouchers
                WHEN OLD.status IN (4, 5) AND NOT (
                    OLD.status = 4 AND NEW.status IN (4, 5)
                    AND NEW.company_id IS OLD.company_id AND NEW.number IS OLD.number
                    AND NEW.voucher_type IS OLD.voucher_type AND NEW.posting_date IS OLD.posting_date
                    AND NEW.voucher_date IS OLD.voucher_date AND NEW.description IS OLD.description
                    AND NEW.currency_code IS OLD.currency_code AND NEW.fiscal_year_id IS OLD.fiscal_year_id
                    AND NEW.posted_by IS OLD.posted_by AND NEW.posted_at IS OLD.posted_at
                    AND NEW.business_event IS OLD.business_event AND NEW.posting_rule_id IS OLD.posting_rule_id
                    AND NEW.posting_rule_version IS OLD.posting_rule_version AND NEW.main_account_id IS OLD.main_account_id
                    AND NEW.partner_id IS OLD.partner_id)
                BEGIN SELECT RAISE(ABORT, 'LEDGER_IMMUTABLE'); END;
                """);
            // DROP COLUMN trực tiếp: EF dựng lại bảng trên SQLite sẽ làm hỏng trigger tham chiếu chéo.
            migrationBuilder.Sql("ALTER TABLE vouchers DROP COLUMN total_debit_stored;");
        }
    }
}
