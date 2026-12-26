using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Chứng từ nghi trùng với nội dung sắp lưu. Chỉ để nhắc: hai khoản cùng tiền, cùng ngày vẫn có thể đều đúng nên không chặn, không gộp, không xóa.</summary>
public sealed record VoucherSuspect(Guid Id, string Number, DateOnly PostingDate, string Description, VoucherStatus Status, decimal Amount);

/// <summary>Hóa đơn hoặc phiếu kho nghi trùng. Amount null khi phiếu chưa có giá trị (phiếu xuất, chuyển kho).</summary>
public sealed record DocumentSuspect(Guid Id, string Number, DateOnly PostingDate, string Description, string Status, decimal? Amount);

public static class VoucherSuspects
{
    /// <summary>Chênh lệch ngày hạch toán tối đa để coi là cùng một nghiệp vụ được nhập hai lần.</summary>
    public const int Days = 3;
    internal const int Max = 20;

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

    /// <summary>Kiểm cả một tệp trong một lần đọc: với từng chứng từ sắp nhập (theo thứ tự), số của chứng từ đã có trên sổ, hoặc thứ tự của chứng từ khác trong chính tệp, giống nội dung của nó.</summary>
    public static async Task<List<(int Index, VoucherSuspect? Existing, int? SameFileIndex)>> FindManyAsync(HakDbContext db, SessionContext ctx, IReadOnlyList<(DateOnly Date, IReadOnlyList<VoucherLineInput> Lines)> inputs)
    {
        ctx.Require(Permissions.VoucherView);
        if (inputs.Count == 0) return [];
        var (first, last) = (inputs.Min(i => i.Date).AddDays(-Days), inputs.Max(i => i.Date).AddDays(Days));
        var rows = await (from l in db.VoucherLines.AsNoTracking() join v in db.Vouchers.AsNoTracking() on l.VoucherId equals v.Id
                          where v.CompanyId == ctx.CompanyId && v.PostingDate >= first && v.PostingDate <= last && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed && v.ReversesVoucherId == null
                          select new { v.Id, v.Number, v.PostingDate, v.Description, v.Status, l.AccountId, l.Side, l.PartnerId, l.Amount }).ToListAsync();
        var known = rows.GroupBy(r => r.Id).Select(g => (Row: g.First(), Total: g.Where(x => x.Side == Side.Debit).Sum(x => x.Amount), Key: Key(g.Select(x => (x.AccountId, x.Side, x.PartnerId))))).ToLookup(x => x.Total);
        var own = inputs.Select((x, i) => (Index: i, x.Date, Total: x.Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), Key: Key(x.Lines.Select(l => (l.AccountId, l.Side, l.PartnerId))))).ToList();
        var byTotal = own.ToLookup(x => x.Total);
        var found = new List<(int, VoucherSuspect?, int?)>();
        foreach (var x in own)
        {
            bool Near(DateOnly d) => Math.Abs(d.DayNumber - x.Date.DayNumber) <= Days;
            foreach (var k in known[x.Total].Where(k => Near(k.Row.PostingDate) && k.Key.SetEquals(x.Key)).OrderBy(k => k.Row.Number))
                found.Add((x.Index, new VoucherSuspect(k.Row.Id, k.Row.Number, k.Row.PostingDate, k.Row.Description, k.Row.Status, x.Total), null));
            foreach (var o in byTotal[x.Total].Where(o => o.Index < x.Index && Near(o.Date) && o.Key.SetEquals(x.Key))) found.Add((x.Index, null, o.Index));
        }
        return found;
    }

    private static HashSet<(Guid, Side, Guid?)> Key(IEnumerable<(Guid, Side, Guid?)> lines) => [.. lines];
}
