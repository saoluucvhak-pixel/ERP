using Hak.Application.Fx;
using Hak.Data;
using Hak.Domain.Ledger;
using Hak.Domain.Reports;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <summary>
/// Bước chuyển từ tài khoản đánh giá lại ngoại tệ (vai trò FX_REVALUATION, 413) sang doanh thu, chi phí tài chính là lúc ghi nhận lãi, lỗ của kỳ chứ không phải kết chuyển xác định kết quả.
/// Chị chốt 25/12/2026: các hàm NET_ của mẫu tính bước này, dù nó nằm trong chứng từ kết chuyển; các bước còn lại của chứng từ vẫn là kết chuyển.
/// </summary>
internal static class RevaluationClosing
{
    /// <summary>Số thứ tự các dòng thuộc bước chuyển tài khoản đánh giá lại; rỗng khi không tách được chắc chắn.</summary>
    public static HashSet<int> Lines(IReadOnlyList<(int No, Guid AccountId, Side Side, decimal Amount)> lines, IReadOnlySet<Guid> revaluation)
    {
        var l = lines.OrderBy(x => x.No).ToList();
        if (l.Count % 2 == 0 && Enumerable.Range(0, l.Count / 2).All(i => l[2 * i].Amount == l[2 * i + 1].Amount && l[2 * i].Side != l[2 * i + 1].Side))
            return Enumerable.Range(0, l.Count / 2).Where(i => revaluation.Contains(l[2 * i].AccountId) || revaluation.Contains(l[2 * i + 1].AccountId)).SelectMany(i => new[] { l[2 * i].No, l[2 * i + 1].No }).ToHashSet();
        // Chứng từ ghi tay: chỉ chắc chắn khi cả một bên đều là tài khoản đánh giá lại.
        return l.GroupBy(x => x.Side).Any(g => g.All(x => revaluation.Contains(x.AccountId))) ? l.Select(x => x.No).ToHashSet() : [];
    }

    /// <summary>Phát sinh thuần cộng thêm cho các hàm NET_; số dư, MOV_, PS_ đã có đủ các dòng này nên giữ nguyên.</summary>
    public static async Task<List<AccountFact>> FactsAsync(HakDbContext db, IQueryable<JournalEntry> entries, Guid companyId, DateOnly from, DateOnly to, Func<Guid, string> codeOf)
    {
        var revaluation = (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == FxService.RevaluationRole).Select(m => m.AccountId).ToListAsync()).ToHashSet();
        if (revaluation.Count == 0) return [];
        var rows = await (from e in entries.AsNoTracking()
                          join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id
                          where e.CompanyId == companyId && e.PostingDate >= @from && e.PostingDate <= to
                              && (e.VoucherType == VoucherTypes.Closing || db.Vouchers.Any(o => o.Id == v.ReversesVoucherId && o.VoucherType == VoucherTypes.Closing))
                              && e.Lines.Any(l => revaluation.Contains(l.AccountId))
                          select e.Lines.Select(l => new { l.LineNo, l.AccountId, l.PartnerId, l.Side, l.Amount }).ToList()).ToListAsync();
        return rows.SelectMany(lines =>
        {
            var own = Lines(lines.Select(l => (l.LineNo, l.AccountId, l.Side, l.Amount)).ToList(), revaluation);
            return lines.Where(l => own.Contains(l.LineNo)).Select(l => new AccountFact(codeOf(l.AccountId), l.PartnerId, 0, 0, 0, l.Side == Side.Debit ? l.Amount : 0, l.Side == Side.Credit ? l.Amount : 0));
        }).ToList();
    }
}
