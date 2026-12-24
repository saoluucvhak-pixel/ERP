using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Chứng từ nghi trùng với nội dung sắp lưu. Chỉ để nhắc: hai khoản cùng tiền, cùng ngày vẫn có thể đều đúng nên không chặn, không gộp, không xóa.</summary>
public sealed record VoucherSuspect(Guid Id, string Number, DateOnly PostingDate, string Description, VoucherStatus Status, decimal Amount);

public static class VoucherSuspects
{
    /// <summary>Chênh lệch ngày hạch toán tối đa để coi là cùng một nghiệp vụ được nhập hai lần.</summary>
    public const int Days = 3;
    private const int Max = 20;

    /// <summary>Cùng tổng Nợ, ngày hạch toán cách nhau không quá <see cref="Days"/> ngày và dùng cùng tập tài khoản theo từng bên, cùng tập đối tượng.
    /// Bỏ qua chứng từ đã hủy, đã đảo và chính bút toán đảo.</summary>
    public static async Task<List<VoucherSuspect>> FindAsync(HakDbContext db, SessionContext ctx, VoucherInput input, Guid? excludeId = null)
    {
        ctx.Require(Permissions.VoucherView);
        var total = input.Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount);
        if (total == 0) return [];
        var (from, to) = (input.PostingDate.AddDays(-Days), input.PostingDate.AddDays(Days));
        var amounts = input.Lines.Select(l => l.Amount).Distinct().ToList();
        var near = await db.Vouchers.AsNoTracking().Include(v => v.Lines)
            .Where(v => v.CompanyId == ctx.CompanyId && v.PostingDate >= from && v.PostingDate <= to
                && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed && v.ReversesVoucherId == null
                && v.Lines.Any(l => amounts.Contains(l.Amount)))
            .ToListAsync();
        var key = Key(input.Lines.Select(l => (l.AccountId, l.Side, l.PartnerId)));
        return near.Where(v => v.Id != excludeId && v.Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount) == total && Key(v.Lines.Select(l => (l.AccountId, l.Side, l.PartnerId))).SetEquals(key))
            .OrderBy(v => Math.Abs(v.PostingDate.DayNumber - input.PostingDate.DayNumber)).ThenBy(v => v.Number).Take(Max)
            .Select(v => new VoucherSuspect(v.Id, v.Number, v.PostingDate, v.Description, v.Status, total)).ToList();
    }

    private static HashSet<(Guid, Side, Guid?)> Key(IEnumerable<(Guid, Side, Guid?)> lines) => [.. lines];
}
