using System.Text.Json;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

public enum FxExplainKind { Receipt = 1, Payment = 2, Offset = 3, Revaluation = 4 }

/// <summary>
/// Một dòng giải trình. Before: giá trị ghi sổ của phần nguyên tệ này; After: giá trị thu, chi thật hoặc giá trị sau đánh giá lại; Discount: chiết khấu thanh toán, tách khỏi chênh lệch tỷ giá.
/// Difference có dấu: dương là lãi, âm là lỗ. Foreign, Before, After của dòng đánh giá lại giữ dấu số dư (Nợ dương).
/// </summary>
public sealed record FxExplainRow(FxExplainKind Kind, Guid? JournalLineId, string AccountCode, Guid? PartnerId, string? PartnerCode, string? OriginNumber, DateOnly Date, DateOnly? DueDate,
    string Currency, decimal Foreign, decimal? BookRate, decimal Before, decimal? Rate, decimal After, decimal Discount, decimal Difference, bool Reversal, Guid? VoucherId, string? VoucherNumber, string? Note,
    decimal KeptForeign = 0, decimal KeptBook = 0, decimal? Cumulative = null);

/// <summary>Dấu hiệu cần kế toán xem lại trong dữ liệu đã ghi sổ; chỉ đọc, không kèm bút toán điều chỉnh. KeptPart: lần đánh giá lại tính sai phần đã dự phòng. NotCash: thu, chi ngoại tệ không vào tài khoản tiền. Amount của KeptPart là chênh ước tính, trống khi không đủ cơ sở.</summary>
public sealed record FxReviewRow(FxReviewKind Kind, DateOnly Date, Guid? VoucherId, string? VoucherNumber, string AccountCode, string? PartnerCode, string? OriginNumber, string Currency, decimal Foreign, decimal? Amount, string Note);
public enum FxReviewKind { KeptPart = 1, NotCash = 2 }

public sealed record FxExcludedRow(string AccountCode, string? PartnerCode, string? OriginNumber, DateOnly Date, string Currency, decimal Foreign, decimal Book, string Reason, string By);
public sealed record FxMissingRow(string AccountCode, string? PartnerCode, string? OriginNumber, string Currency, decimal Foreign, decimal Book);
/// <summary>Rounding = số tiền ghi sổ trừ nguyên tệ nhân tỷ giá chưa làm tròn.</summary>
public sealed record FxRoundingRow(string VoucherNumber, string Item, string Currency, decimal Foreign, decimal Rate, decimal Amount, decimal Rounding);
/// <summary>DiscountGiven, DiscountReceived (chiết khấu cho khách, được nhà cung cấp cho) và Rounding chỉ để xem riêng, không nằm trong lãi, lỗ tỷ giá.</summary>
public sealed record FxCurrencyTotal(string Currency, decimal RealizedGain, decimal RealizedLoss, decimal UnrealizedGain, decimal UnrealizedLoss, decimal DiscountGiven = 0, decimal DiscountReceived = 0, decimal Rounding = 0);
public sealed record FxOtherEntry(Guid VoucherId, string VoucherNumber, DateOnly Date, string Description, decimal Amount);
/// <summary>Đối chiếu một nhóm tài khoản với sổ cái (Có trừ Nợ). Difference phải bằng 0. Other: phát sinh khác trên cùng tài khoản, không thuộc bảng này. Closed: đã kết chuyển.</summary>
public sealed record FxLedgerCheck(string Name, IReadOnlyList<string> Accounts, decimal Explained, decimal Ledger, decimal Difference, decimal Other, IReadOnlyList<FxOtherEntry> OtherEntries, decimal Closed);
public sealed record FxRateSource(DateOnly Date, string Source, IReadOnlyList<FxRate> Rates, Guid? VoucherId, string? VoucherNumber);

public sealed record FxExplanation(DateOnly From, DateOnly To, string FunctionalCurrency, IReadOnlyList<FxExplainRow> Rows, IReadOnlyList<FxCurrencyTotal> Totals,
    decimal RealizedGain, decimal RealizedLoss, decimal UnrealizedGain, decimal UnrealizedLoss, IReadOnlyList<FxExcludedRow> Excluded, bool RevaluedAtEnd, IReadOnlyList<FxMissingRow> Missing,
    IReadOnlyList<FxRoundingRow> Roundings, IReadOnlyList<FxLedgerCheck> Checks, IReadOnlyList<FxRateSource> Sources)
{
    public IReadOnlyList<FxReviewRow> Review { get; init; } = [];
    public decimal Net => RealizedGain - RealizedLoss + UnrealizedGain - UnrealizedLoss;
}

/// <summary>
/// Bảng giải trình chênh lệch tỷ giá: đọc lại từ chứng từ đã ghi sổ và kết quả từng lần đánh giá lại, không tính lại tỷ giá hay ghi gì. Chênh lệch đã thực hiện, đánh giá lại, chiết khấu và làm tròn
/// để riêng; không cộng hai loại nguyên tệ với nhau.
/// </summary>
public sealed class FxExplanationService(HakDbContext db, FxService fx)
{
    public async Task<FxExplanation> GetAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (from > to) throw new DomainException(ErrorCodes.ValidationFailed, "Từ ngày phải trước hoặc bằng đến ngày.");
        var functional = await (from c in db.Companies.AsNoTracking() join cur in db.Currencies on c.FunctionalCurrency equals cur.Code where c.Id == ctx.CompanyId select new { cur.Code, cur.DecimalPlaces }).FirstAsync();
        var rows = new List<FxExplainRow>();
        var roundings = new List<FxRoundingRow>();

        await AddRealizedAsync(ctx.CompanyId, from, to, functional.DecimalPlaces, rows, roundings);
        var (excluded, sources) = await AddRevaluationsAsync(ctx.CompanyId, from, to, rows, roundings);

        var endRevalued = sources.Any(s => s.Date == to);
        var missing = endRevalued ? [] : (await fx.PreviewAsync(ctx, to, [])).Rows.Where(r => r.Target is null)
            .Select(r => new FxMissingRow(r.AccountCode, r.PartnerCode, r.OriginVoucherNumber ?? r.VoucherNumber, r.Currency, r.ForeignBalance, r.BookBalance)).ToList();

        var totals = rows.GroupBy(r => r.Currency).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var real = g.Where(r => r.Kind != FxExplainKind.Revaluation).ToList(); var rev = g.Where(r => r.Kind == FxExplainKind.Revaluation).ToList();
            return new FxCurrencyTotal(g.Key, Gain(real), Loss(real), Gain(rev), Loss(rev), real.Where(r => r.Kind == FxExplainKind.Receipt).Sum(r => r.Discount), real.Where(r => r.Kind == FxExplainKind.Payment).Sum(r => r.Discount),
                roundings.Where(r => r.Currency == g.Key).Sum(r => r.Rounding));
        }).ToList();
        return new FxExplanation(from, to, functional.Code, rows, totals, totals.Sum(t => t.RealizedGain), totals.Sum(t => t.RealizedLoss), totals.Sum(t => t.UnrealizedGain), totals.Sum(t => t.UnrealizedLoss),
            excluded, endRevalued, missing, roundings, await ChecksAsync(ctx.CompanyId, from, to, rows), sources) { Review = await ReviewAsync(ctx.CompanyId, from, to, functional.DecimalPlaces) };

        static decimal Gain(List<FxExplainRow> l) => l.Where(r => r.Difference > 0).Sum(r => r.Difference);
        static decimal Loss(List<FxExplainRow> l) => -l.Where(r => r.Difference < 0).Sum(r => r.Difference);
    }

    private async Task AddRealizedAsync(Guid companyId, DateOnly from, DateOnly to, int dp, List<FxExplainRow> rows, List<FxRoundingRow> roundings)
    {
        // Chứng từ gốc của phân hệ, và bút toán đảo của chúng (đảo có thể nằm ở kỳ khác nên xét riêng theo ngày của nó).
        var own = db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && (v.Status == VoucherStatus.Posted || v.Status == VoucherStatus.Reversed)
            && (v.SourceSystem == FxPaymentService.Source || v.SourceSystem == DebtOffsetService.Source || (v.SourceSystem == PaymentDiscountService.Source && v.SourceId!.StartsWith("FX:"))));
        var booked = await own.Where(v => v.PostingDate >= from && v.PostingDate <= to).Include(v => v.Lines).ToListAsync();
        var reversals = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.VoucherType == VoucherTypes.Reversal && v.Status == VoucherStatus.Posted && v.PostingDate >= from && v.PostingDate <= to
            && v.ReversesVoucherId != null && own.Any(o => o.Id == v.ReversesVoucherId)).Select(v => new { v.Id, v.Number, v.PostingDate, Source = v.ReversesVoucherId!.Value }).ToListAsync();
        var reversedIds = reversals.Select(r => r.Source).Except(booked.Select(v => v.Id)).ToList();
        var sources = booked.Concat(await db.Vouchers.AsNoTracking().Where(v => reversedIds.Contains(v.Id)).Include(v => v.Lines).ToListAsync()).ToDictionary(v => v.Id);

        var targetIds = sources.Values.SelectMany(v => v.Lines).Where(l => l.SettleJournalLineId is not null).Select(l => l.SettleJournalLineId!.Value).Distinct().ToList();
        var targets = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id where targetIds.Contains(l.Id)
                             select new { Line = l, e.VoucherNumber }).ToDictionaryAsync(x => x.Line.Id);
        var origins = await new SettlementService(db, null!, null!).OriginLinesAsync(companyId, targetIds);
        var accountIds = targets.Values.Select(t => t.Line.AccountId).Distinct().ToList();
        var partnerIds = targets.Values.Where(t => t.Line.PartnerId != null).Select(t => t.Line.PartnerId!.Value).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code);
        var discountAccounts = await RoleAccountsAsync(companyId, "PAYMENT_DISCOUNT_INCOME", "PAYMENT_DISCOUNT_EXPENSE");

        string Origin(Guid lineId) => origins.TryGetValue(lineId, out var o) ? o.VoucherNumber : targets[lineId].VoucherNumber;
        string? Partner(JournalLine l) => l.PartnerId is { } p ? partners.GetValueOrDefault(p) : null;

        var explained = new Dictionary<Guid, List<FxExplainRow>>();
        foreach (var v in sources.Values.OrderBy(v => v.PostingDate).ThenBy(v => v.Number, StringComparer.Ordinal))
        {
            var settle = v.Lines.Where(l => l.SettleJournalLineId is not null && l.ForeignCurrency is not null).OrderBy(l => l.LineNo).ToList();
            var list = explained[v.Id] = [];
            if (settle.Count == 0) continue;   // bù trừ công nợ bằng đồng tiền hạch toán: không có chênh lệch tỷ giá
            if (v.SourceSystem == DebtOffsetService.Source)
            {
                // Hai vế cùng số nguyên tệ, khác giá ghi sổ: lãi = nợ phải trả xóa đi trừ phải thu xóa đi.
                decimal ap = settle.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), ar = settle.Where(l => l.Side == Side.Credit).Sum(l => l.Amount), foreign = settle.Where(l => l.Side == Side.Credit).Sum(l => l.ForeignAmount ?? 0);
                var first = targets[settle.First(l => l.Side == Side.Credit).SettleJournalLineId!.Value].Line;
                list.Add(new FxExplainRow(FxExplainKind.Offset, first.Id, string.Join(", ", settle.Select(l => accounts[l.AccountId]).Distinct()), first.PartnerId, Partner(first),
                    string.Join(", ", settle.Select(l => Origin(l.SettleJournalLineId!.Value)).Distinct()), v.PostingDate, null, settle[0].ForeignCurrency!, foreign, Unit(ar, foreign), ar, Unit(ap, foreign), ap, 0, ap - ar,
                    false, v.Id, v.Number, "Giá trị ghi sổ là phải thu, giá trị áp dụng là phải trả được bù"));
                continue;
            }

            var receipt = settle[0].Side == Side.Credit;
            var cash = v.Lines.Where(l => l.SettleJournalLineId is null && l.ForeignCurrency is not null && l.ForeignAmount is not null).ToList();
            decimal cashTotal = cash.Sum(l => l.Amount), cashForeign = cash.Sum(l => l.ForeignAmount!.Value);
            var rate = cash.Select(l => l.ExchangeRate).Distinct().Count() == 1 ? cash[0].ExchangeRate : null;
            var discountTotal = v.Lines.Where(l => l.SettleJournalLineId is null && l.ForeignCurrency is null && discountAccounts.Contains(l.AccountId) && l.Side == cash[0].Side).Sum(l => l.Amount);
            decimal cashLeft = cashTotal, discountLeft = discountTotal;
            for (var i = 0; i < settle.Count; i++)
            {
                var l = settle[i]; var target = targets[l.SettleJournalLineId!.Value].Line; var foreign = l.ForeignAmount!.Value;
                decimal discountForeign = 0;
                if (discountTotal != 0)
                    try { discountForeign = await PaymentDiscountService.ForeignDiscountAsync(db, companyId, target, foreign, v.PostingDate); }
                    catch (DomainException) { discountForeign = cashForeign == 0 ? 0 : MoneyMath.Round((settle.Sum(x => x.ForeignAmount!.Value) - cashForeign) * foreign / settle.Sum(x => x.ForeignAmount!.Value), 2); }
                // Dòng cuối nhận phần còn lại nên tổng các dòng đúng bằng số đã ghi sổ của chứng từ.
                var last = i == settle.Count - 1;
                var got = last ? cashLeft : MoneyMath.Round(cashTotal * (foreign - discountForeign) / cashForeign, dp);
                var discount = last ? discountLeft : Math.Min(discountLeft, MoneyMath.Convert(discountForeign, l.ExchangeRate ?? 0, dp));
                cashLeft -= got; discountLeft -= discount;
                var difference = receipt ? got + discount - l.Amount : l.Amount - got - discount;
                list.Add(new FxExplainRow(receipt ? FxExplainKind.Receipt : FxExplainKind.Payment, target.Id, accounts[l.AccountId], target.PartnerId, Partner(target), Origin(target.Id), v.PostingDate, target.DueDate,
                    l.ForeignCurrency!, foreign, Unit(l.Amount, foreign), l.Amount, rate, got, discount, difference, false, v.Id, v.Number, null));
            }
            if (v.PostingDate >= from && v.PostingDate <= to)
                foreach (var c in cash.Where(c => c.ExchangeRate is not null))
                    AddRounding(roundings, v.Number, receipt ? "Tiền thu" : "Tiền chi", c.ForeignCurrency!, c.ForeignAmount!.Value, c.ExchangeRate!.Value, c.Amount);
        }
        foreach (var v in booked.OrderBy(v => v.PostingDate).ThenBy(v => v.Number, StringComparer.Ordinal)) rows.AddRange(explained[v.Id]);
        foreach (var r in reversals.OrderBy(r => r.PostingDate).ThenBy(r => r.Number, StringComparer.Ordinal))
            rows.AddRange(explained[r.Source].Select(x => x with
            {
                Date = r.PostingDate, Foreign = -x.Foreign, Before = -x.Before, After = -x.After, Discount = -x.Discount, Difference = -x.Difference, Reversal = true, VoucherId = r.Id, VoucherNumber = r.Number,
                Note = $"Đảo {x.VoucherNumber}",
            }));
    }

    private async Task<(List<FxExcludedRow>, List<FxRateSource>)> AddRevaluationsAsync(Guid companyId, DateOnly from, DateOnly to, List<FxExplainRow> rows, List<FxRoundingRow> roundings)
    {
        var runs = await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Active && r.RevaluationDate >= from && r.RevaluationDate <= to).OrderBy(r => r.RevaluationDate).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync();
        var voucherIds = runs.Where(r => r.VoucherId != null).Select(r => r.VoucherId!.Value).ToList(); var userIds = runs.Select(r => r.CreatedBy).Distinct().ToList();
        var numbers = await db.Vouchers.AsNoTracking().Where(v => voucherIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId).Select(p => new { p.Id, p.Code }).ToDictionaryAsync(p => p.Id, p => p.Code);
        var dp = await db.Companies.Where(c => c.Id == companyId).Join(db.Currencies, c => c.FunctionalCurrency, c => c.Code, (_, c) => c.DecimalPlaces).FirstAsync();
        var excluded = new List<FxExcludedRow>(); var sources = new List<FxRateSource>();
        // Lũy kế chênh lệch đánh giá lại của từng khoản gốc, kể cả các lần trước khoảng ngày đang xem; mỗi lần đánh giá mở dòng nợ mới nên phải truy về dòng gốc.
        var earlier = (await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Active && r.RevaluationDate < from).Select(r => r.ResultJson).ToListAsync())
            .SelectMany(j => JsonSerializer.Deserialize<List<FxRunRow>>(j) ?? []).ToList();
        var lineIds = earlier.Concat(runs.SelectMany(r => JsonSerializer.Deserialize<List<FxRunRow>>(r.ResultJson) ?? [])).Where(r => r.LineId is not null).Select(r => r.LineId!.Value).Distinct().ToList();
        var origins = await new SettlementService(db, null!, null!).OriginLinesAsync(companyId, lineIds);
        object Root(FxRunRow r) => r.LineId is { } l ? origins.TryGetValue(l, out var o) ? o.LineId : l : (r.Account, r.PartnerId, r.Currency);
        var cumulative = new Dictionary<object, decimal>();
        decimal Add(FxRunRow r) => cumulative[Root(r)] = cumulative.GetValueOrDefault(Root(r)) + (r.Excluded ? 0 : r.Adjustment ?? 0);
        foreach (var r in earlier) Add(r);
        var lastOfDay = runs.GroupBy(r => r.RevaluationDate).ToDictionary(g => g.Key, g => g.Last().Id);
        foreach (var run in runs)
        {
            var number = run.VoucherId is { } id ? numbers[id] : null;
            var rates = JsonSerializer.Deserialize<List<FxRate>>(run.RatesJson)!;
            sources.Add(new FxRateSource(run.RevaluationDate, run.RateSource, rates, run.VoucherId, number));
            foreach (var r in JsonSerializer.Deserialize<List<FxRunRow>>(run.ResultJson) ?? [])
            {
                var partner = r.PartnerCode ?? (r.PartnerId is { } p ? partners.GetValueOrDefault(p) : null);
                // Phần không đánh giá lại: cả khoản, hoặc phần nợ đã trích lập dự phòng (giá trị ghi sổ theo tỷ lệ nguyên tệ, dấu như khoản nợ).
                var keptForeign = r.Excluded ? r.ForeignBalance : Math.Sign(r.ForeignBalance) * r.ExcludedForeign;
                var keptBook = r.Excluded ? r.Book : r.KeptBook is { } saved ? Math.Sign(r.Book) * saved : keptForeign == 0 ? 0 : Math.Sign(r.Book) * FxSettlementMath.BookValue(Math.Abs(r.ForeignBalance), Math.Abs(r.Book), r.ExcludedForeign, dp);
                // Chạy bổ sung cùng ngày lưu lại đủ mọi khoản: chỉ lấy phần giữ nguyên ở lần cuối của ngày để không lặp.
                if ((keptForeign != 0 || r.Excluded) && !(r.LineId is not null && run.Id != lastOfDay[run.RevaluationDate]))
                    excluded.Add(new FxExcludedRow(r.Account, partner, r.Origin ?? r.Item, run.RevaluationDate, r.Currency, keptForeign, keptBook, string.IsNullOrWhiteSpace(r.Reason) ? "Lần chạy cũ không lưu lý do" : r.Reason, users.GetValueOrDefault(run.CreatedBy, "")));
                var total = Add(r);
                if (r.Excluded) continue;
                if (r.Target is not { } target || r.Adjustment is not { } adjustment) continue;
                var rate = r.Rate ?? (r.ForeignBalance == 0 ? null : rates.Where(x => x.AccountId is null && x.Currency.Equals(r.Currency, StringComparison.OrdinalIgnoreCase)).Select(x => (decimal?)(r.ForeignBalance > 0 ? x.DebitBalanceRate : x.CreditBalanceRate)).FirstOrDefault());
                rows.Add(new FxExplainRow(FxExplainKind.Revaluation, r.LineId, r.Account, r.PartnerId, partner, r.Origin ?? r.Item, run.RevaluationDate, r.DueDate, r.Currency, r.ForeignBalance,
                    r.BookRate ?? Unit(r.Book, r.ForeignBalance), r.Book, rate, target, 0, adjustment, false, run.VoucherId, number, r.Note, keptForeign, keptBook, total));
                if (rate is { } used && r.ForeignBalance != 0) AddRounding(roundings, number ?? "", r.Origin ?? r.Item ?? r.Account, r.Currency, r.ForeignBalance - keptForeign, used, target - keptBook);
            }
        }
        return (excluded, sources);
    }

    /// <summary>Chỉ liệt kê, không ghi gì: lần đánh giá lại cũ tính lại phần đã dự phòng, và chứng từ thu, chi ngoại tệ còn hiệu lực mà tiền ghi vào tài khoản không phải tiền.</summary>
    private async Task<List<FxReviewRow>> ReviewAsync(Guid companyId, DateOnly from, DateOnly to, int dp)
    {
        var suspects = (await FxKeptParts.LoadAsync(db, companyId, to, dp)).Suspects.Where(x => x.Run.RevaluationDate >= from).ToList();
        var ids = suspects.Where(x => x.Run.VoucherId is not null).Select(x => x.Run.VoucherId!.Value).ToList();
        var numbers = await db.Vouchers.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        var list = suspects.Select(x =>
        {
            // Giá trị đúng = phần giữ theo căn cứ gốc + phần còn lại theo tỷ giá của lần đó.
            var foreign = Math.Abs(x.Row.ForeignBalance);
            decimal? gap = x.Row.Target is { } target && x.Row.Rate is { } rate && x.Basis.Foreign <= foreign ? Math.Abs(target) - x.Basis.Book - MoneyMath.Convert(foreign - x.Basis.Foreign, rate, dp) : null;
            return new FxReviewRow(FxReviewKind.KeptPart, x.Run.RevaluationDate, x.Run.VoucherId, x.Run.VoucherId is { } v ? numbers.GetValueOrDefault(v) : null, x.Row.Account, x.Row.PartnerCode, x.Row.Origin ?? x.Row.Item, x.Row.Currency, x.Row.ForeignBalance, gap,
                $"Căn cứ gốc giữ {x.Basis.Foreign.Vn(2)} {x.Row.Currency} = {x.Basis.Book.Vn()}; {x.Basis.Problem}");
        }).ToList();
        var notCash = await (from v in db.Vouchers.AsNoTracking()
                             join l in db.VoucherLines.AsNoTracking() on v.Id equals l.VoucherId
                             join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                             where v.CompanyId == companyId && v.Status == VoucherStatus.Posted && v.PostingDate >= @from && v.PostingDate <= to && l.SettleJournalLineId == null && l.ForeignAmount != null && a.CashKind == Hak.Domain.Catalog.CashKind.None
                                   && (v.SourceSystem == FxPaymentService.Source || (v.SourceSystem == PaymentDiscountService.Source && v.SourceId!.StartsWith("FX:")))
                             select new { v.Id, v.Number, v.PostingDate, a.Code, l.ForeignCurrency, l.ForeignAmount, l.Amount }).ToListAsync();
        list.AddRange(notCash.Select(x => new FxReviewRow(FxReviewKind.NotCash, x.PostingDate, x.Id, x.Number, x.Code, null, null, x.ForeignCurrency!, x.ForeignAmount!.Value, x.Amount, $"Tiền thu, chi ghi vào TK {x.Code}, không phải tài khoản tiền")));
        return list.OrderBy(r => r.Date).ThenBy(r => r.VoucherNumber, StringComparer.Ordinal).ToList();
    }

    private async Task<List<FxLedgerCheck>> ChecksAsync(Guid companyId, DateOnly from, DateOnly to, List<FxExplainRow> rows)
    {
        var realized = await RoleAccountsAsync(companyId, FxPaymentService.GainRole, FxPaymentService.LossRole);
        // Dòng khoản mục của chứng từ đánh giá lại luôn mang loại tiền; dòng còn lại là tài khoản nhận lãi, lỗ: 413, hoặc 515, 635 khi năm áp dụng TT99.
        var revaluation = await RoleAccountsAsync(companyId, FxService.RevaluationRole);
        revaluation.UnionWith(await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                                     where l.CompanyId == companyId && l.PostingDate >= @from && l.PostingDate <= to && e.VoucherType == VoucherTypes.Revaluation && v.SourceSystem == FxService.FxSource && l.ForeignCurrency == null
                                     select l.AccountId).Distinct().ToListAsync());
        var discountIncome = await RoleAccountsAsync(companyId, "PAYMENT_DISCOUNT_INCOME");
        var discountExpense = await RoleAccountsAsync(companyId, "PAYMENT_DISCOUNT_EXPENSE");
        var wanted = realized.Concat(revaluation).ToHashSet();
        var codes = await db.Accounts.AsNoTracking().Where(a => wanted.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           where l.CompanyId == companyId && l.PostingDate >= @from && l.PostingDate <= to && wanted.Contains(l.AccountId)
                           select new { l.AccountId, l.Side, l.Amount, l.ForeignCurrency, l.PostingDate, e.VoucherId, e.VoucherNumber, e.VoucherType, l.Description }).ToListAsync();
        // Lần đánh giá lại đã hủy: bút toán và bút toán hủy cùng ngày, triệt tiêu nhau; vẫn là phát sinh tỷ giá nên không xếp vào "phát sinh khác".
        var cancelled = (await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Reversed && r.VoucherId != null).Select(r => r.VoucherId!.Value).ToListAsync()).ToHashSet();
        cancelled.UnionWith(await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.ReversesVoucherId != null && cancelled.Contains(v.ReversesVoucherId.Value)).Select(v => v.Id).ToListAsync());

        var realizedVouchers = rows.Where(r => r.Kind != FxExplainKind.Revaluation && r.VoucherId is not null).Select(r => r.VoucherId!.Value).ToHashSet();
        var revaluationVouchers = rows.Where(r => r.Kind == FxExplainKind.Revaluation && r.VoucherId is not null).Select(r => r.VoucherId!.Value).Concat(cancelled).ToHashSet();

        FxLedgerCheck Check(string name, HashSet<Guid> accounts, List<FxExplainRow> part, bool isRealized)
        {
            var vouchers = part.Where(r => r.VoucherId is not null).Select(r => r.VoucherId!.Value).ToHashSet();
            var mine = lines.Where(l => accounts.Contains(l.AccountId)).ToList();
            var closing = mine.Where(l => l.VoucherType == VoucherTypes.Closing).ToList();
            var active = mine.Except(closing).ToList();
            bool IsFx(Guid voucher) => vouchers.Contains(voucher) || (!isRealized && cancelled.Contains(voucher));
            var ledger = active.Where(l => IsFx(l.VoucherId)).Sum(l => -(int)l.Side * l.Amount);
            // Chiết khấu thanh toán có thể dùng chung tài khoản doanh thu, chi phí tài chính với lãi, lỗ tỷ giá trong cùng chứng từ: tách ra.
            if (isRealized && accounts.Overlaps(discountIncome)) ledger -= part.Where(r => r.Kind == FxExplainKind.Payment).Sum(r => r.Discount);
            if (isRealized && accounts.Overlaps(discountExpense)) ledger += part.Where(r => r.Kind == FxExplainKind.Receipt).Sum(r => r.Discount);
            var other = active.Where(l => !realizedVouchers.Contains(l.VoucherId) && !revaluationVouchers.Contains(l.VoucherId)).ToList();
            var explained = part.Sum(r => r.Difference);
            return new FxLedgerCheck(name, accounts.Select(a => codes[a]).Order(StringComparer.Ordinal).ToList(), explained, ledger, ledger - explained, other.Sum(l => -(int)l.Side * l.Amount),
                other.GroupBy(l => (l.VoucherId, l.VoucherNumber, l.PostingDate)).OrderBy(g => g.Key.PostingDate).ThenBy(g => g.Key.VoucherNumber, StringComparer.Ordinal)
                    .Select(g => new FxOtherEntry(g.Key.VoucherId, g.Key.VoucherNumber, g.Key.PostingDate, g.First().Description ?? "", g.Sum(l => -(int)l.Side * l.Amount))).ToList(),
                closing.Sum(l => -(int)l.Side * l.Amount));
        }
        return
        [
            Check("Chênh lệch tỷ giá đã thực hiện", realized, rows.Where(r => r.Kind != FxExplainKind.Revaluation).ToList(), true),
            Check("Chênh lệch tỷ giá do đánh giá lại", revaluation, rows.Where(r => r.Kind == FxExplainKind.Revaluation).ToList(), false),
        ];
    }

    private async Task<HashSet<Guid>> RoleAccountsAsync(Guid companyId, params string[] roles)
        => (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && roles.Contains(m.RoleCode)).Select(m => m.AccountId).ToListAsync()).ToHashSet();

    private static decimal? Unit(decimal amount, decimal foreign) => foreign == 0 ? null : Math.Round(amount / foreign, MoneyMath.RateScale, MidpointRounding.AwayFromZero);

    private static void AddRounding(List<FxRoundingRow> list, string voucher, string item, string currency, decimal foreign, decimal rate, decimal amount)
    {
        var rounding = amount - foreign * rate;
        if (rounding != 0) list.Add(new FxRoundingRow(voucher, item, currency, foreign, rate, amount, rounding));
    }
}
