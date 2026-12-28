using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

public sealed record FxQuoteInput(string Currency, DateOnly Date, string Source, FxQuoteKind Kind, decimal ExchangeRate, string? Note = null);
public sealed record FxQuoteView(Guid Id, string Currency, DateOnly Date, string Source, FxQuoteKind Kind, decimal ExchangeRate, string? Note, long RowVersion);
/// <summary>Gợi ý tỷ giá cho một chứng từ: loại tỷ giá dùng, ngày công bố gần nhất không sau ngày chứng từ và các nguồn có số ngày đó.</summary>
public sealed record FxSuggestion(string Currency, DateOnly AsOf, FxQuoteKind Kind, IReadOnlyList<FxQuoteView> Quotes);

/// <summary>
/// Bảng tỷ giá theo ngày, nguồn (ngân hàng) và loại tỷ giá (chị duyệt 28/12/2026). Chỉ để gợi ý: hóa đơn bán, phải thu gợi ý tỷ giá mua; hóa đơn mua, phải trả gợi ý tỷ giá bán;
/// người lập vẫn sửa được. Chứng từ lưu tỷ giá của chính nó nên sửa, xóa dòng ở đây không đổi chứng từ đã lập, đã ghi sổ.
/// </summary>
public sealed class FxQuoteService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<IReadOnlyList<FxQuoteView>> ListAsync(SessionContext ctx, string? currency, DateOnly? from, DateOnly? to)
    {
        var q = db.FxQuotes.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId);
        if (!string.IsNullOrWhiteSpace(currency)) { var c = currency.Trim().ToUpperInvariant(); q = q.Where(x => x.Currency == c); }
        if (from is { } f) q = q.Where(x => x.Date >= f);
        if (to is { } t) q = q.Where(x => x.Date <= t);
        return (await q.OrderByDescending(x => x.Date).ThenBy(x => x.Currency).ThenBy(x => x.Source).ThenBy(x => x.Kind).Take(2000).ToListAsync()).Select(View).ToList();
    }

    /// <summary>Lưu tỷ giá; cùng loại tiền, ngày, nguồn, loại đã có thì thay số (ghi nhật ký số cũ, số mới).</summary>
    public async Task<FxQuote> SaveAsync(SessionContext ctx, FxQuoteInput input)
    {
        ctx.Require(Permissions.CatalogManage);
        var cur = (input.Currency ?? "").Trim().ToUpperInvariant();
        var source = (input.Source ?? "").Trim();
        if (cur is "" or "VND") throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ngoại tệ (khác VND).");
        if (source.Length is 0 or > 60) throw new DomainException(ErrorCodes.ValidationFailed, "Nguồn tỷ giá (ngân hàng) bắt buộc, tối đa 60 ký tự.");
        if (!Enum.IsDefined(input.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Loại tỷ giá không hợp lệ.");
        if (input.ExchangeRate <= 0 || !MoneyMath.HasAtMostDecimals(input.ExchangeRate, MoneyMath.RateScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ giá phải lớn hơn 0, tối đa {MoneyMath.RateScale} chữ số lẻ.");
        if (input.Note is { Length: > 200 }) throw new DomainException(ErrorCodes.ValidationFailed, "Ghi chú tối đa 200 ký tự.");
        if (!await db.Currencies.AnyAsync(c => c.Code == cur)) throw new DomainException(ErrorCodes.ValidationFailed, $"Đồng tiền {cur} chưa khai báo.");
        return await db.InTransactionAsync(async () =>
        {
            var q = await db.FxQuotes.FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.Currency == cur && x.Kind == input.Kind && x.Date == input.Date && x.Source == source);
            if (q is null)
            {
                q = new FxQuote { Id = Ids.New(), CompanyId = ctx.CompanyId, Currency = cur, Date = input.Date, Source = source, Kind = input.Kind, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 };
                db.FxQuotes.Add(q);
            }
            else q.RowVersion++;
            var before = q.ExchangeRate;
            q.ExchangeRate = input.ExchangeRate; q.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
            await audit.AppendAsync(ctx.CompanyId, ctx, "fx_quote.save", "fx_quote", q.Id.ToString(), new { q.Currency, q.Date, q.Source, kind = q.Kind.ToString(), before, after = q.ExchangeRate }, q.RowVersion);
            await db.SaveChangesAsync();
            return q;
        });
    }

    public async Task DeleteAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        ctx.Require(Permissions.CatalogManage);
        await db.InTransactionAsync(async () =>
        {
            var q = await db.FxQuotes.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Tỷ giá không tồn tại.");
            if (q.RowVersion != rowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Tỷ giá vừa được người khác sửa. Tải lại rồi xóa.");
            db.FxQuotes.Remove(q);
            await audit.AppendAsync(ctx.CompanyId, ctx, "fx_quote.delete", "fx_quote", q.Id.ToString(), new { q.Currency, q.Date, q.Source, kind = q.Kind.ToString(), q.ExchangeRate });
            await db.SaveChangesAsync();
            return 0;
        });
    }

    /// <summary>Loại tỷ giá gợi ý theo chiều nghiệp vụ: bán, phải thu dùng tỷ giá mua; mua, phải trả dùng tỷ giá bán.</summary>
    public static FxQuoteKind KindFor(InvoiceKind side) => side == InvoiceKind.Sales ? FxQuoteKind.Buy : FxQuoteKind.Sell;

    /// <summary>Tỷ giá gợi ý cho chứng từ ngày <paramref name="date"/>: ngày công bố gần nhất không sau ngày chứng từ, mọi nguồn của ngày đó. Không có thì trả danh sách rỗng, không lấy loại khác thay.</summary>
    public async Task<FxSuggestion> SuggestAsync(SessionContext ctx, string currency, DateOnly date, InvoiceKind side)
    {
        var cur = (currency ?? "").Trim().ToUpperInvariant();
        var kind = KindFor(side);
        var at = await db.FxQuotes.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Currency == cur && x.Kind == kind && x.Date <= date)
            .OrderByDescending(x => x.Date).Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync();
        if (at is null) return new FxSuggestion(cur, date, kind, []);
        var quotes = await db.FxQuotes.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Currency == cur && x.Kind == kind && x.Date == at).OrderBy(x => x.Source).ToListAsync();
        return new FxSuggestion(cur, at.Value, kind, quotes.Select(View).ToList());
    }

    private static FxQuoteView View(FxQuote x) => new(x.Id, x.Currency, x.Date, x.Source, x.Kind, x.ExchangeRate, x.Note, x.RowVersion);
}
