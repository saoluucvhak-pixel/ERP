using System.Security.Cryptography;
using System.Text;
using Hak.Application.Accounting;
using Hak.Application.Security;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <summary>
/// Kiểm soát nhập số dư, tồn kho đầu kỳ theo đợt chuyển số (rà soát đợt 23): phân biệt gửi lại đúng cùng yêu cầu (chỉ trả kết quả đã có), nhập trùng nội dung
/// dưới tên tệp khác và lô bổ sung hợp lệ (phải ghi lý do). Dấu nội dung không phụ thuộc thứ tự dòng. Không khóa mọi chứng từ số dư đầu kỳ cùng ngày: chỉ chặn khi
/// có dòng giống hệt chứng từ đã có mà người nhập chưa ghi lý do.
/// </summary>
public sealed partial class CatalogImportService
{
    private static string Hash(IEnumerable<string> parts)
    {
        var text = string.Join("\n", parts.OrderBy(p => p, StringComparer.Ordinal));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    private static string LineKey(VoucherLineInput l)
        => FormattableString.Invariant($"{l.AccountId}|{l.PartnerId}|{(int)l.Side}|{l.Amount:0.####}|{l.ForeignCurrency}|{l.ForeignAmount:0.####}|{l.DueDate:yyyy-MM-dd}");

    private static string LineKey(VoucherLine l)
        => FormattableString.Invariant($"{l.AccountId}|{l.PartnerId}|{(int)l.Side}|{l.Amount:0.####}|{l.ForeignCurrency}|{l.ForeignAmount:0.####}|{l.DueDate:yyyy-MM-dd}");

    /// <summary>Đợt chuyển số chọn khi nhập: cùng công ty, đang khai, không phải đợt xác nhận không có số đầu kỳ, ngày số dư đúng ngày cắt.</summary>
    private async Task<OpeningBatch?> ImportBatchAsync(SessionContext ctx, Guid? batchId, DateOnly date, List<ImportIssue> issues)
    {
        if (batchId is not { } id) return null;
        var batch = await db.OpeningBatches.AsNoTracking().Include(b => b.Totals).Include(b => b.Warehouses).FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == ctx.CompanyId);
        if (batch is null || batch.Status == OpeningBatch.Cancelled) { issues.Add(new(0, "Đợt chuyển số", "Không tìm thấy đợt chuyển số đã chọn.")); return null; }
        if (batch.NoOpening) issues.Add(new(0, "Đợt chuyển số", $"Đợt {batch.Code} xác nhận công ty không có số đầu kỳ: không nhập số vào đợt này."));
        else if (batch.Status != OpeningBatch.Draft) issues.Add(new(0, "Đợt chuyển số", $"Đợt {batch.Code} đã kiểm xong; mở lại đợt (phiên bản mới) trước khi nhập bổ sung."));
        if (batch.Cutoff != date) issues.Add(new(0, "Ngày số dư", $"Ngày số dư {date:dd/MM/yyyy} khác ngày cắt {batch.Cutoff:dd/MM/yyyy} của đợt {batch.Code}."));
        return batch;
    }

    /// <summary>Lần nhập còn hiệu lực cùng đợt, cùng loại, cùng nội dung; lần nhập mà chứng từ, phiếu đã bị hủy hoặc đảo thì trả kèm để đánh dấu hết hiệu lực khi nhập lại.</summary>
    private async Task<(OpeningBatchEntry? Live, OpeningBatchEntry? Stale)> ExistingEntryAsync(Guid batchId, string kind, string hash)
    {
        var entry = await db.OpeningBatchEntries.FirstOrDefaultAsync(e => e.BatchId == batchId && e.Kind == kind && e.ContentHash == hash && e.ReleasedAt == null);
        if (entry is null) return (null, null);
        bool dead;
        if (entry.VoucherId is { } v)
            dead = await db.Vouchers.Where(x => x.Id == v).Select(x => x.Status).FirstAsync() is VoucherStatus.Cancelled or VoucherStatus.Reversed;
        else
        {
            var numbers = (entry.Documents ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries);
            dead = !await db.StockDocuments.AnyAsync(d => d.CompanyId == entry.CompanyId && numbers.Contains(d.Number) && d.Status != StockDocumentStatus.Cancelled && d.Status != StockDocumentStatus.Reversed);
        }
        return dead ? (null, entry) : (entry, null);
    }

    /// <summary>
    /// Chứng từ số dư đầu kỳ khác (còn hiệu lực, cùng năm tài chính) có dòng giống hệt dòng sắp nhập: nêu từng chứng từ, số dòng trùng, và số dư dự kiến sau lần nhập so với
    /// tổng kiểm soát của đợt. Dòng giống nhau ở hai chứng từ khác nhau có thể là lô bổ sung hợp lệ, nên chỉ chặn khi chưa có lý do.
    /// </summary>
    private async Task<(List<string> Suspects, List<string> Projection, List<string> Others)> BalanceSuspectsAsync(SessionContext ctx, DateOnly date, IReadOnlyList<VoucherLineInput> lines,
        Guid? except, OpeningBatch? batch)
    {
        var suspects = new List<string>();
        var projection = new List<string>();
        var year = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId && y.StartDate <= date && y.EndDate >= date).Select(y => (Guid?)y.Id).FirstOrDefaultAsync();
        var others = await db.Vouchers.AsNoTracking().Include(v => v.Lines)
            .Where(v => v.CompanyId == ctx.CompanyId && v.VoucherType == VoucherTypes.OpeningBalance && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
                        && (year == null || v.FiscalYearId == year) && v.Id != except)
            .OrderBy(v => v.PostingDate).ThenBy(v => v.Number).ToListAsync();
        var mine = lines.Select(LineKey).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var plain = new List<string>();
        foreach (var v in others)
        {
            var theirs = v.Lines.Select(LineKey).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var same = mine.Sum(m => Math.Min(m.Value, theirs.GetValueOrDefault(m.Key)));
            if (same == 0) { plain.Add(v.Number); continue; }
            var whole = same == lines.Count && same == v.Lines.Count;
            suspects.Add(whole ? $"{v.Number} ngày {v.PostingDate:dd/MM/yyyy} ({StatusVi(v.Status)}): trùng toàn bộ {same} dòng với tệp này."
                               : $"{v.Number} ngày {v.PostingDate:dd/MM/yyyy} ({StatusVi(v.Status)}): có {same}/{lines.Count} dòng giống hệt (cùng TK, đối tượng, bên, số tiền).");
        }
        if (batch is { Totals.Count: > 0 })
        {
            var accounts = lines.Select(l => l.AccountId).Distinct().ToHashSet();
            var all = others.SelectMany(v => v.Lines).Where(l => accounts.Contains(l.AccountId)).Select(l => (l.AccountId, l.PartnerId, l.Side, l.Amount))
                .Concat(lines.Select(l => (l.AccountId, l.PartnerId, l.Side, l.Amount))).ToList();
            var codes = await db.Accounts.AsNoTracking().Where(a => accounts.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
            foreach (var account in accounts.OrderBy(a => codes.GetValueOrDefault(a), StringComparer.Ordinal))
            {
                decimal dr = 0, cr = 0;
                foreach (var g in all.Where(x => x.AccountId == account).GroupBy(x => x.PartnerId))
                {
                    var net = g.Sum(x => x.Side == Side.Debit ? x.Amount : -x.Amount);
                    if (net > 0) dr += net; else cr -= net;
                }
                var total = batch.Totals.FirstOrDefault(t => t.AccountId == account);
                var code = codes.GetValueOrDefault(account);
                if (total is null) projection.Add($"TK {code} không có trong tổng kiểm soát của đợt {batch.Code}.");
                else if (total.Debit != dr || total.Credit != cr)
                    projection.Add($"Dự kiến sau lần nhập, chứng từ số dư đầu kỳ của năm ghi TK {code} dư Nợ {VietnameseNumber(dr)}, dư Có {VietnameseNumber(cr)}; tổng kiểm soát của đợt {batch.Code} là dư Nợ {VietnameseNumber(total.Debit)}, dư Có {VietnameseNumber(total.Credit)}.");
            }
        }
        return (suspects, projection, plain);
    }

    private static string StatusVi(VoucherStatus s) => s switch
    {
        VoucherStatus.Draft => "nháp", VoucherStatus.Submitted => "chờ duyệt", VoucherStatus.Approved => "đã duyệt", VoucherStatus.Posted => "đã ghi sổ", _ => s.ToString(),
    };

    private static string? Reason(string? reason)
    {
        var r = reason?.Trim();
        return string.IsNullOrEmpty(r) ? null : r[..Math.Min(r.Length, 500)];
    }
}
