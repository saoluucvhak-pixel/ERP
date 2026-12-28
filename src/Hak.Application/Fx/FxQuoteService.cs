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
/// <summary>Ngân hàng mặc định đang chọn và các ngân hàng có thể chọn (nguồn trong bảng tỷ giá, ngân hàng mở tài khoản của công ty).</summary>
public sealed record FxBankSetting(string? Bank, IReadOnlyList<string> Options);
/// <summary>Một tỷ giá lấy từ bảng: số, ngày công bố (có thể trước ngày cần) và nguồn.</summary>
public sealed record FxPickedRate(decimal Rate, DateOnly Date, string Source);
/// <summary>Tỷ giá chung gợi ý cho một loại tiền: số dư Nợ dùng tỷ giá mua, số dư Có dùng tỷ giá bán. Null = bảng chưa có.</summary>
public sealed record FxRevaluationRateSuggestion(string Currency, FxPickedRate? Debit, FxPickedRate? Credit);
/// <summary>Tỷ giá riêng gợi ý cho một tài khoản tiền gửi (TT99): tỷ giá mua của chính ngân hàng mở tài khoản.</summary>
public sealed record FxOwnRateSuggestion(Guid AccountId, string AccountCode, string BankName, string Currency, FxPickedRate? Rate);
/// <summary>Gợi ý tỷ giá cho lần đánh giá lại ngày <see cref="Date"/>. Warnings: thiếu tỷ giá, lấy ngày trước, chưa chọn ngân hàng.</summary>
public sealed record FxRevaluationSuggestion(DateOnly Date, string? Bank, IReadOnlyList<FxRevaluationRateSuggestion> Rates, IReadOnlyList<FxOwnRateSuggestion> OwnRates, IReadOnlyList<string> Warnings);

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

    /// <summary>Ngân hàng mặc định để lấy tỷ giá khi đánh giá lại, dự báo (chị chọn trong app, 28/12/2026).</summary>
    public async Task<FxBankSetting> BankAsync(SessionContext ctx)
    {
        var bank = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.FxQuoteBank).FirstAsync();
        var sources = await db.FxQuotes.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId).Select(x => x.Source).Distinct().ToListAsync();
        var banks = await db.CompanyBankAccounts.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.IsActive).Select(x => x.BankName).Distinct().ToListAsync();
        var options = new List<string>();
        foreach (var o in sources.Concat(banks).Concat(bank is null ? [] : [bank]).Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.Trim()))
            if (!options.Any(x => Key(x) == Key(o))) options.Add(o);
        return new FxBankSetting(bank, options.Order(StringComparer.Ordinal).ToList());
    }

    public async Task SetBankAsync(SessionContext ctx, string? bank)
    {
        ctx.Require(Permissions.ConfigManage);
        var value = string.IsNullOrWhiteSpace(bank) ? null : bank.Trim();
        if (value is { Length: > 60 }) throw new DomainException(ErrorCodes.ValidationFailed, "Tên ngân hàng tối đa 60 ký tự.");
        await db.InTransactionAsync(async () =>
        {
            var c = await db.Companies.FirstAsync(x => x.Id == ctx.CompanyId);
            var before = c.FxQuoteBank;
            if (before == value) return 0;
            c.FxQuoteBank = value;
            await audit.AppendAsync(ctx.CompanyId, ctx, "company.fx_quote_bank", "company", c.Id.ToString(), new { before, after = value });
            await db.SaveChangesAsync();
            return 0;
        });
    }

    /// <summary>
    /// Tỷ giá điền sẵn cho lần đánh giá lại ngày <paramref name="date"/> (chị duyệt 28/12/2026): số dư Nợ (tiền, phải thu) lấy tỷ giá mua, số dư Có (phải trả) lấy tỷ giá bán
    /// của ngân hàng mặc định; tài khoản tiền gửi lấy tỷ giá mua của chính ngân hàng mở tài khoản (chỉ dùng khi chế độ cho phép tỷ giá riêng). Ngày đó chưa có thì lấy ngày công bố gần nhất trước đó
    /// và báo. Chỉ là số gợi ý: người làm vẫn sửa, cách hạch toán không đổi.
    /// </summary>
    public async Task<FxRevaluationSuggestion> RevaluationRatesAsync(SessionContext ctx, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        var bank = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.FxQuoteBank).FirstAsync();
        var quotes = await db.FxQuotes.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Date <= date && (x.Kind == FxQuoteKind.Buy || x.Kind == FxQuoteKind.Sell)).ToListAsync();
        var warnings = new List<string>();
        if (bank is null) warnings.Add("Chưa chọn ngân hàng mặc định để lấy tỷ giá; chỉ điền được khi ngày đó bảng có đúng một ngân hàng.");
        var rates = new List<FxRevaluationRateSuggestion>();
        foreach (var cur in quotes.Select(q => q.Currency).Distinct().Order(StringComparer.Ordinal))
        {
            var debit = Pick(quotes, cur, FxQuoteKind.Buy, date, bank, out var p1);
            var credit = Pick(quotes, cur, FxQuoteKind.Sell, date, bank, out var p2);
            foreach (var p in new[] { p1, p2 }) if (p is not null) warnings.Add(p);
            foreach (var x in new[] { debit, credit }) if (x is not null && x.Date != date) warnings.Add($"{cur}: dùng tỷ giá ngày {x.Date:dd/MM/yyyy} của {x.Source} vì ngày {date:dd/MM/yyyy} chưa có.");
            rates.Add(new FxRevaluationRateSuggestion(cur, debit, credit));
        }
        var own = new List<FxOwnRateSuggestion>();
        var accounts = await db.CompanyBankAccounts.AsNoTracking().Where(b => b.CompanyId == ctx.CompanyId && b.IsActive)
            .Join(db.Accounts.AsNoTracking().Where(a => a.CashKind == Hak.Domain.Catalog.CashKind.Bank), b => b.AccountId, a => a.Id, (b, a) => new { a.Id, a.Code, b.BankName }).ToListAsync();
        foreach (var a in accounts.GroupBy(a => a.Id))
        {
            var names = a.Select(x => x.BankName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
            if (names.Count != 1) continue;   // một tài khoản sổ cái gắn nhiều ngân hàng: không biết lấy của ngân hàng nào, để người làm nhập
            foreach (var cur in quotes.Where(q => SameBank(q.Source, names[0])).Select(q => q.Currency).Distinct().Order(StringComparer.Ordinal))
            {
                var r = Pick(quotes.Where(q => SameBank(q.Source, names[0])), cur, FxQuoteKind.Buy, date, null, out _);
                own.Add(new FxOwnRateSuggestion(a.Key, a.First().Code, names[0], cur, r));
            }
        }
        return new FxRevaluationSuggestion(date, bank, rates, own, warnings.Distinct().ToList());
    }

    /// <summary>
    /// Tỷ giá loại <paramref name="kind"/> của <paramref name="currency"/> có ngày công bố gần nhất không sau <paramref name="date"/>. Có ngân hàng thì chỉ lấy của ngân hàng đó;
    /// không có thì chỉ lấy khi ngày đó bảng có đúng một nguồn. Không lấy loại khác thay.
    /// </summary>
    public static FxPickedRate? Pick(IEnumerable<FxQuote> quotes, string currency, FxQuoteKind kind, DateOnly date, string? bank, out string? problem)
    {
        problem = null;
        var c = quotes.Where(q => q.Currency == currency && q.Kind == kind && q.Date <= date && (bank is null || Key(q.Source) == Key(bank))).ToList();
        var label = kind == FxQuoteKind.Buy ? "mua" : kind == FxQuoteKind.Sell ? "bán" : kind.ToString();
        if (c.Count == 0)
        {
            problem = $"Bảng tỷ giá chưa có tỷ giá {label} {currency}{(bank is null ? "" : $" của {bank}")} đến ngày {date:dd/MM/yyyy}.";
            return null;
        }
        var at = c.Max(q => q.Date);
        var day = c.Where(q => q.Date == at).ToList();
        if (day.Select(q => Key(q.Source)).Distinct().Count() > 1)
        {
            problem = $"Ngày {at:dd/MM/yyyy} có nhiều ngân hàng công bố tỷ giá {label} {currency}; chọn ngân hàng mặc định để lấy tự động.";
            return null;
        }
        return new FxPickedRate(day[0].ExchangeRate, at, day[0].Source);
    }

    /// <summary>Tên ngân hàng mở tài khoản và nguồn tỷ giá là một: trùng khi bỏ dấu, hoa thường, khoảng trắng, hoặc tên này chứa tên kia (tên ngắn từ 3 ký tự).</summary>
    public static bool SameBank(string a, string b)
    {
        var x = Key(a); var y = Key(b);
        if (x == y) return x.Length > 0;
        var (s, l) = x.Length <= y.Length ? (x, y) : (y, x);
        return s.Length >= 3 && l.Contains(s, StringComparison.Ordinal);
    }

    private static string Key(string s) => VnText.Plain(s ?? "").Replace(" ", "");

    private static FxQuoteView View(FxQuote x) => new(x.Id, x.Currency, x.Date, x.Source, x.Kind, x.ExchangeRate, x.Note, x.RowVersion);
}
