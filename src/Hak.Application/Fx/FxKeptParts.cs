using System.Text.Json;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

/// <summary>
/// Khoản nợ được thanh toán một phần sau khi đã giữ nguyên phần dự phòng: tiền thu trừ vào phần nào trước. Mặc định theo tỷ lệ; kế toán đổi được cho từng khoản và ghi căn cứ.
/// Proportional: trừ đều theo tỷ lệ. UnprovisionedFirst: trừ phần chưa dự phòng trước. ProvisionedFirst: trừ phần đã dự phòng trước.
/// </summary>
public enum FxKeptAllocation { Proportional = 1, UnprovisionedFirst = 2, ProvisionedFirst = 3 }

/// <summary>Vì sao chưa biết phần giữ nguyên còn bao nhiêu. Payment: khoản nợ đã thu một phần, tính theo cách trừ (mặc định theo tỷ lệ). Verify: hồ sơ cũ không đủ cơ sở, phải nhập lại số nguyên tệ và giá trị ghi sổ gốc.</summary>
public enum FxKeptIssue { None = 0, Payment = 1, Verify = 2 }

public sealed record FxKeptOption(FxKeptAllocation Allocation, decimal Foreign, decimal Book);

/// <summary>Phần giữ nguyên của một khoản nợ sau một lần đánh giá lại. LineForeign: nguyên tệ còn mở của cả khoản lúc đó. Revision tăng mỗi lần căn cứ hoặc số giữ được đổi.</summary>
internal sealed record FxKeptBasis(decimal Foreign, decimal Book, decimal LineForeign, DateOnly Since, int Revision, string? Reason, string? Problem = null);

/// <summary>
/// Theo dấu phần nợ phải thu đã trích lập dự phòng (không đánh giá lại) qua các lần chạy. Mỗi lần đánh giá lại tất toán dòng cũ và mở dòng mới, nên phần giữ nguyên phải đi theo
/// từ dòng cũ sang dòng mới với đúng giá trị ghi sổ gốc; tính lại theo tỷ lệ trên giá trị đã đánh giá sẽ cho số sai. Quan hệ dòng cũ → dòng mới đọc từ bút toán đánh giá lại
/// (dòng tất toán và dòng mở lại luôn liền nhau), nên dùng được cho cả lần chạy cũ. Chỉ đọc lần còn hiệu lực: hủy lần sau thì tự trở về căn cứ của lần trước.
/// </summary>
internal sealed class FxKeptParts
{
    private readonly Dictionary<Guid, List<FxKeptBasis>> _history = [];
    private readonly HashSet<Guid> _replaced = [];
    private readonly Dictionary<Guid, Guid> _next = [];

    /// <summary>Lần chạy đầu tiên làm sai căn cứ của từng khoản: dùng cho báo cáo chỉ đọc về dữ liệu cũ.</summary>
    public List<(FxRevaluationRun Run, FxRunRow Row, FxKeptBasis Basis)> Suspects { get; } = [];

    public bool Tracks(Guid lineId) => _history.ContainsKey(lineId);

    /// <summary>Dòng đang mở thay cho <paramref name="lineId"/> sau các lần đánh giá lại; chính nó khi chưa bị thay.</summary>
    public Guid Current(Guid lineId)
    {
        while (_next.TryGetValue(lineId, out var n)) lineId = n;
        return lineId;
    }

    /// <summary>Căn cứ đang áp dụng cho khoản còn mở <paramref name="openForeign"/>; null khi khoản này không có phần giữ nguyên.</summary>
    public (FxKeptBasis Basis, FxKeptIssue Issue)? At(Guid lineId, decimal openForeign)
    {
        if (!_history.TryGetValue(lineId, out var list)) return null;
        var last = list[^1];
        if (last.Problem is not null) return (last, FxKeptIssue.Verify);
        if (_replaced.Contains(lineId))
            return last.Foreign == 0 ? null : (last with { Problem = "khoản nợ mở lại do đảo thanh toán sau khi đã đánh giá lại phần còn lại" }, FxKeptIssue.Verify);
        // Đảo thanh toán trả khoản nợ về số cũ: dùng lại căn cứ của đúng lúc đó.
        if (list.LastOrDefault(b => b.LineForeign == openForeign && b.Problem is null) is { } same) return (same, FxKeptIssue.None);
        if (last.Foreign == 0) return (last with { LineForeign = openForeign }, FxKeptIssue.None);
        return openForeign < last.LineForeign ? (last, FxKeptIssue.Payment) : (last with { Problem = "số nguyên tệ còn mở lớn hơn lúc lưu căn cứ" }, FxKeptIssue.Verify);
    }

    /// <summary>Giá trị ghi sổ của phần giữ nguyên khi số giữ đổi từ căn cứ <paramref name="b"/> thành <paramref name="foreign"/>: giảm thì bớt theo tỷ lệ của chính phần giữ; tăng thì phần thêm mang giá trị ghi sổ hiện tại của phần chưa dự phòng.</summary>
    public static decimal BookFor(FxKeptBasis b, decimal foreign, decimal openForeign, decimal open, int dp)
        => foreign == 0 ? 0 : foreign == b.Foreign ? b.Book : foreign < b.Foreign ? MoneyMath.Round(b.Book * foreign / b.Foreign, dp)
            : foreign == openForeign ? open : b.Book + MoneyMath.Round((open - b.Book) * (foreign - b.Foreign) / (openForeign - b.Foreign), dp);

    public static IReadOnlyList<FxKeptOption> Options(FxKeptBasis b, decimal openForeign, int dp, int foreignDecimals)
    {
        FxKeptOption Of(FxKeptAllocation a, decimal f) => new(a, f, BookFor(b, f, openForeign, 0, dp));
        return [Of(FxKeptAllocation.Proportional, MoneyMath.Round(b.Foreign * openForeign / b.LineForeign, foreignDecimals)),
            Of(FxKeptAllocation.UnprovisionedFirst, Math.Min(b.Foreign, openForeign)), Of(FxKeptAllocation.ProvisionedFirst, Math.Max(0, b.Foreign - (b.LineForeign - openForeign)))];
    }

    public static async Task<FxKeptParts> LoadAsync(HakDbContext db, Guid companyId, DateOnly date, int dp)
    {
        var x = new FxKeptParts();
        var runs = (await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Active && r.RevaluationDate <= date).ToListAsync())
            .OrderBy(r => r.RevaluationDate).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).ToList();
        if (runs.Count == 0) return x;
        var vouchers = runs.Where(r => r.VoucherId != null).Select(r => r.VoucherId!.Value).ToList();
        var closing = await db.VoucherLines.AsNoTracking().Where(l => vouchers.Contains(l.VoucherId) && l.SettleJournalLineId != null)
            .Select(l => new { l.VoucherId, l.LineNo, l.AccountId, l.PartnerId, Target = l.SettleJournalLineId!.Value }).ToListAsync();
        var booked = (await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                             where vouchers.Contains(e.VoucherId) && l.ForeignAmount != null select new { e.VoucherId, l.LineNo, l.Id, l.AccountId, l.PartnerId }).ToListAsync()).ToDictionary(l => (l.VoucherId, l.LineNo));
        var reopened = new Dictionary<(Guid Voucher, Guid Line), Guid>();
        foreach (var c in closing)
            if (booked.TryGetValue((c.VoucherId, c.LineNo + 1), out var n) && n.AccountId == c.AccountId && n.PartnerId == c.PartnerId) reopened[(c.VoucherId, c.Target)] = n.Id;

        foreach (var run in runs)
            foreach (var r in string.IsNullOrEmpty(run.ResultJson) ? [] : JsonSerializer.Deserialize<List<FxRunRow>>(run.ResultJson) ?? [])
            {
                if (r.LineId is not { } line) continue;
                var moved = run.VoucherId is { } v && reopened.TryGetValue((v, line), out var to) ? to : line;
                var basis = r.IsAdvance ? null : x.After(run, r, line, dp);
                if (moved != line) { x._next[line] = moved; x._replaced.Add(line); }
                if (basis is null) continue;
                if (!x._history.TryGetValue(moved, out var list)) x._history[moved] = list = [];
                list.Add(basis);
            }
        return x;
    }

    private FxKeptBasis? After(FxRevaluationRun run, FxRunRow r, Guid line, int dp)
    {
        decimal foreign = Math.Abs(r.ForeignBalance), book = Math.Abs(r.Book);
        if (r.KeptBook is { } saved) return new(r.ExcludedForeign, saved, foreign, r.KeptSince ?? run.RevaluationDate, r.KeptRevision, r.Reason);

        // Lần chạy trước khi có cột giữ riêng giá trị: phần giữ nguyên tính theo tỷ lệ trên giá trị ghi sổ lúc đó. Chỉ đúng ở lần đầu, khi khoản nợ chưa mang phần giữ nguyên nào.
        var kept = book == 0 || foreign == 0 ? 0 : r.Excluded ? foreign : r.ExcludedForeign;
        var keptBook = kept == 0 ? 0 : FxSettlementMath.BookValue(foreign, book, kept, dp);
        if (At(line, foreign) is not { } before || before.Basis is { Foreign: 0, Problem: null })
            return kept == 0 ? null : new(kept, keptBook, foreign, run.RevaluationDate, 1, r.Reason);
        var (b, issue) = before;
        if (issue == FxKeptIssue.None && kept == b.Foreign && keptBook == b.Book) return b with { LineForeign = foreign };
        var wrong = b with
        {
            LineForeign = foreign,
            Problem = b.Problem ?? $"lần đánh giá lại ngày {run.RevaluationDate.Vn()} tính phần giữ nguyên {kept.Vn(2)} {r.Currency} theo {keptBook.Vn()}, không theo căn cứ ban đầu",
        };
        if (b.Problem is null) Suspects.Add((run, r, wrong));
        return wrong;
    }
}
