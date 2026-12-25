using System.Text.Json;
using Hak.Data;
using Hak.Domain.Fx;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

/// <summary>Tỷ giá mới nhất phần mềm biết của một loại tiền tại một ngày, và lấy từ đâu.</summary>
public sealed record CurrentRate(string Currency, decimal ReceivableRate, decimal PayableRate, DateOnly? Date, string Source);

/// <summary>
/// Tỷ giá hiện hành để dự báo (không dùng để ghi sổ). Phần mềm không có bảng tỷ giá và không lấy tỷ giá từ mạng, nên dùng tỷ giá có ngày mới nhất trong hai nguồn:
/// lần đánh giá lại còn hiệu lực và hóa đơn ngoại tệ đã ghi sổ. Không lấy tỷ giá trên dòng thu, chi vì đó có thể là tỷ giá ghi sổ hoặc bình quân. Cùng ngày thì ưu tiên đánh giá lại.
/// </summary>
public static class CurrentRates
{
    public static async Task<Dictionary<string, CurrentRate>> AtAsync(HakDbContext db, Guid companyId, DateOnly asOf)
    {
        var result = new Dictionary<string, CurrentRate>(StringComparer.OrdinalIgnoreCase);
        void Offer(CurrentRate r) { if (!result.TryGetValue(r.Currency, out var old) || r.Date > old.Date) result[r.Currency] = r; }
        var runs = await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Active && r.RevaluationDate <= asOf)
            .OrderByDescending(r => r.RevaluationDate).Select(r => new { r.RevaluationDate, r.RatesJson }).ToListAsync();
        foreach (var run in runs)
            foreach (var x in (JsonSerializer.Deserialize<List<FxRate>>(run.RatesJson) ?? []).Where(x => x.AccountId is null)) Offer(new(x.Currency, x.DebitBalanceRate, x.CreditBalanceRate, run.RevaluationDate, "đánh giá lại ngoại tệ"));
        var invoices = await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == companyId && i.Status == InvoiceStatus.Posted && i.Purpose == InvoicePurpose.Normal && i.Currency != null && i.ExchangeRate != null && i.PostingDate <= asOf)
            .Select(i => new { Currency = i.Currency!, Rate = i.ExchangeRate!.Value, i.PostingDate, i.Number }).ToListAsync();
        foreach (var i in invoices.GroupBy(i => i.Currency).Select(g => g.OrderByDescending(i => i.PostingDate).ThenByDescending(i => i.Number, StringComparer.Ordinal).First()))
            Offer(new(i.Currency, i.Rate, i.Rate, i.PostingDate, $"hóa đơn {i.Number}"));
        return result;
    }
}
