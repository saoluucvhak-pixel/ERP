using Hak.Application.Common;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary>Số thuế phải nộp phát sinh trên sổ cái, dùng để so với bảng kê của từng tờ khai.</summary>
internal static class TaxAccrual
{
    public static async Task<List<Guid>> AccountsAsync(HakDbContext db, Guid companyId, params string[] roles)
    {
        var roots = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && roles.Contains(m.RoleCode)).Select(m => m.AccountId).ToListAsync();
        if (roots.Count == 0) return [];
        var all = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToListAsync();
        return roots.SelectMany(r => VatOffsetService.Subtree(all, r)).Select(a => a.Id).Distinct().ToList();
    }

    /// <summary>Phát sinh Có trừ Nợ trong khoảng ngày; bỏ số dư đầu kỳ và chứng từ có dòng tiền (nộp thuế, hoàn thuế). Null khi chưa khai tài khoản cho các vai trò.</summary>
    public static async Task<decimal?> AmountAsync(HakDbContext db, Guid companyId, DateOnly from, DateOnly to, params string[] roles)
    {
        var accounts = await AccountsAsync(db, companyId, roles);
        if (accounts.Count == 0) return null;
        const string equity = Hak.Application.Equity.EquityService.Source;   // thuế khấu trừ ngay trên chứng từ chi cổ tức là phát sinh, không phải nộp thuế
        var sums = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                          where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate >= @from && l.PostingDate <= to && v.VoucherType != VoucherTypes.OpeningBalance && v.VoucherType != VoucherTypes.RegimeConversion
                                && (v.SourceSystem == equity || db.Vouchers.Any(o => o.Id == v.ReversesVoucherId && o.SourceSystem == equity) || !db.JournalLines.Any(c => c.JournalEntryId == e.Id && db.Accounts.Any(a => a.Id == c.AccountId && a.CashKind != CashKind.None)))
                          group l by l.Side into g select new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync();
        return sums.Where(s => s.Key == Side.Credit).Sum(s => s.T) - sums.Where(s => s.Key == Side.Debit).Sum(s => s.T);
    }

    public static async Task<Guid> RoleAsync(HakDbContext db, Guid companyId, string role, string what)
        => await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa khai tài khoản cho vai trò {role} ({what}) ở Thiết lập → Vai trò tài khoản.");

    /// <summary>Tài khoản chi phí nhận thuế: của công ty, đang dùng, ghi sổ trực tiếp được, không theo dõi theo đối tượng.</summary>
    public static async Task<Account> ExpenseAsync(HakDbContext db, Guid companyId, Guid id)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Chọn tài khoản chi phí nhận thuế.");
        return a.IsPostable && a.IsActive && !a.RequiresPartner && a.CashKind == CashKind.None ? a
            : throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {a.Code} không nhận chi phí thuế được: phải là tài khoản chi tiết đang dùng, không phải tài khoản tiền và không theo dõi theo đối tượng.");
    }

    public static string Problem(decimal? books, decimal listed) => books is null ? "Chưa khai tài khoản thuế nên chưa so được với sổ cái."
        : books == listed ? "Khớp sổ cái." : $"Sổ cái ghi {books.Value.Vn()}, bảng kê {listed.Vn()}, lệch {(books.Value - listed).Vn()}: còn chứng từ chưa ghi sổ hoặc bút toán ghi ngoài màn này.";
}
