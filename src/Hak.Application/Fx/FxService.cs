using System.Text.Json;
using System.Text.Json.Serialization;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

public sealed record FxBalanceRow(Guid AccountId, string AccountCode, Guid? PartnerId, string? PartnerCode, string Currency,
    decimal ForeignBalance, decimal BookBalance, decimal? BookRate, bool Revalued, string? Note);

/// <summary>Một dòng của bảng đánh giá lại. Số có dấu: Nợ dương. JournalLineId null = số dư tiền / vay gộp theo tài khoản; có giá trị = một khoản công nợ còn mở.
/// IsAdvance: khoản ngược chiều bản chất tài khoản (ứng trước, khách trả trước) để người lập xem có phải khoản mục tiền tệ không.
/// ExcludedForeign: phần nguyên tệ không đánh giá lại (không dấu). OwnRateAllowed: tiền gửi ngân hàng, được nhập tỷ giá riêng của ngân hàng đó. ProvisionAllowed: nợ phải thu, được loại phần đã trích lập dự phòng.
/// KeptBook, KeptSince, KeptRevision, KeptReason: giá trị ghi sổ của phần không đánh giá lại, ngày bắt đầu giữ, lần đổi căn cứ và căn cứ; giữ nguyên qua các lần chạy. KeptIssue: chưa biết phần giữ còn bao nhiêu, người lập phải nhập lại theo hồ sơ. KeptOptions: khoản nợ đã thu một phần, các cách trừ kế toán chọn được; chưa chọn thì đang tính theo tỷ lệ.
/// Unresolved: không ghi được chênh lệch cho khoản này (giá trị quy đổi làm tròn về 0); phải ghi lý do thì mới hoàn tất được.</summary>
public sealed record FxRevaluationRow(Guid? JournalLineId, Guid AccountId, string AccountCode, Guid? PartnerId, string? PartnerCode, string? VoucherNumber, string? OriginVoucherNumber,
    DateOnly? DueDate, string Currency, Side Side, decimal ForeignBalance, decimal BookBalance, decimal? BookRate, decimal? Rate, decimal? Target, decimal? Adjustment,
    bool IsAdvance, bool Excluded, string? Note, decimal ExcludedForeign = 0, bool OwnRateAllowed = false, bool ProvisionAllowed = false, bool Unresolved = false,
    decimal KeptBook = 0, DateOnly? KeptSince = null, int KeptRevision = 0, string? KeptReason = null, bool KeptChanged = false, FxKeptIssue KeptIssue = FxKeptIssue.None, IReadOnlyList<FxKeptOption>? KeptOptions = null);

/// <summary>Khoản người lập không đánh giá lại, kèm lý do (bắt buộc khi ghi sổ): khoản ứng trước hoặc khách trả trước; phần nợ phải thu đã trích lập dự phòng khó đòi (phải ghi ForeignAmount, chỉ TT99);
/// hoặc khoản không ghi được chênh lệch do làm tròn, để ghi nhận là ngoại lệ. ForeignAmount để trống = cả khoản.</summary>
/// <summary>Kết quả kiểm lần đánh giá lại: Pending là tổng (lãi + lỗ) còn phải đánh giá theo đúng tỷ giá của lần đó; null kèm Problem khi không kiểm lại được (khoản đã chọn không còn mở…).</summary>
public sealed record FxStaleness(Guid RunId, DateTime RunAt, decimal? Pending, IReadOnlyList<string> NewCurrencies, string? Problem)
{
    public bool Stale => Pending is not 0 || NewCurrencies.Count > 0 || Problem is not null;
}

/// <summary>
/// Khoản không đánh giá lại. ForeignAmount có giá trị: chỉ phần nguyên tệ đó của nợ phải thu (đã trích lập dự phòng); phần này tự giữ qua các lần chạy sau nên không phải chọn lại.
/// Change: đổi số đang giữ theo quyết định mới (0 = không còn giữ). Allocation: cách trừ khi khoản nợ đã thu một phần. KeptBook: giá trị ghi sổ gốc của phần giữ, chỉ nhập khi hồ sơ cũ thiếu cơ sở.
/// </summary>
public sealed record FxExclusion(Guid LineId, string? Reason, decimal? ForeignAmount = null, bool Change = false, FxKeptAllocation? Allocation = null, decimal? KeptBook = null);

/// <summary>Khoản ứng trước cho người bán hoặc khách trả trước mà chắc chắn phải thu hồi, hoàn lại bằng tiền: chỉ khoản này mới là khoản mục tiền tệ và được đánh giá lại; bắt buộc ghi lý do.</summary>
public sealed record FxRefundable(Guid LineId, string? Reason);

/// <summary>Một dòng kết quả lưu trong <see cref="FxRevaluationRun.ResultJson"/>. KeptBook có giá trị (kể cả 0) khi khoản này có theo dõi phần giữ nguyên; null ở lần chạy cũ. Lần chạy cũ chỉ có mười trường đầu và chỉ lưu dòng có thay đổi.</summary>
public sealed record FxRunRow([property: JsonPropertyName("account")] string Account, Guid? PartnerId, [property: JsonPropertyName("item")] string? Item, [property: JsonPropertyName("origin")] string? Origin,
    string Currency, decimal ForeignBalance, [property: JsonPropertyName("book")] decimal Book, [property: JsonPropertyName("target")] decimal? Target, [property: JsonPropertyName("adjustment")] decimal? Adjustment, bool Excluded,
    Guid? LineId = null, Guid? AccountId = null, string? PartnerCode = null, decimal? BookRate = null, decimal? Rate = null, string? Note = null, bool IsAdvance = false, DateOnly? DueDate = null, string? Reason = null, decimal ExcludedForeign = 0,
    decimal? KeptBook = null, DateOnly? KeptSince = null, int KeptRevision = 0);

/// <summary>NeededRates: loại tiền phải nhập tỷ giá chung; MissingRates: loại còn thiếu. RevaluationAccount: tài khoản sẽ nhận chênh lệch (trống = chưa ánh xạ). Direct: năm áp dụng TT99, ghi số thuần thẳng vào doanh thu, chi phí tài chính.</summary>
public sealed record FxRevaluationPlan(DateOnly Date, IReadOnlyList<string> NeededRates, IReadOnlyList<string> MissingRates, IReadOnlyList<FxRevaluationRow> Rows,
    decimal Gains, decimal Losses, string Fingerprint, string? RevaluationAccount = null, bool Direct = false)
{
    /// <summary>Đã có lần đánh giá lại cùng ngày với bộ tỷ giá khác: không chạy bổ sung được, kèm thao tác phải làm. Null khi ghi được.</summary>
    public string? RateConflict { get; init; }
}

/// <summary>
/// Foreign-currency monetary items (master prompt: FX). Balances are tracked per (account, partner, currency) from the
/// currency-tagged journal lines. The period-end run revalues every bucket of a non-open-item account (cash, bank, loans…)
/// at the closing rate the user enters. Năm áp dụng TT99: chênh lệch thuần ghi thẳng vào doanh thu hoặc chi phí tài chính (TK 413 mục 1.5.2, 4.2),
/// vai trò FX_UNREALIZED_GAIN / FX_UNREALIZED_LOSS; TT133 (Điều 52) và các chế độ cũ: ghi vào vai trò FX_REVALUATION (413) rồi kết chuyển.
/// Receivables/payables are revalued per open item: the item is closed at its carrying amount and re-opened at the closing rate.
/// Khoản ứng trước, khách trả trước không phải khoản mục tiền tệ nên mặc định giữ nguyên (TT99 TK 413 mục 1.3; TT133 Điều 52 mục 1.5), trừ khoản chắc chắn phải hoàn bằng tiền (<see cref="FxRefundable"/>). Realised differences on payment are booked by <see cref="FxPaymentService"/>.
/// </summary>
public sealed class FxService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string FxSource = "HAK.FX";
    public const string RevaluationRole = "FX_REVALUATION";
    public const string UnrealizedGainRole = "FX_UNREALIZED_GAIN";
    public const string UnrealizedLossRole = "FX_UNREALIZED_LOSS";
    private const string AdvanceNote = "Khoản ứng trước, không phải khoản mục tiền tệ nên không đánh giá lại";

    /// <summary>Tài khoản nhận lãi, lỗ đánh giá lại; <c>Direct</c>: năm áp dụng TT99, ghi số thuần thẳng vào doanh thu hoặc chi phí tài chính.</summary>
    private sealed record Counter(bool Direct, (Guid Id, string Code)? Gain, (Guid Id, string Code)? Loss, string Missing)
    {
        public string? Codes => Gain is not { } g || Loss is not { } l ? null : g.Id == l.Id ? g.Code : $"{g.Code} (lãi), {l.Code} (lỗ)";
    }

    private async Task<Counter> CounterAsync(Guid companyId, DateOnly date)
    {
        var direct = Regime.RegimeChangeService.PackOf((await Regime.RegimeResolver.AtAsync(db, companyId, date)).Code) == "TT99";
        var roles = await (from m in db.AccountRoleMappings.AsNoTracking() join a in db.Accounts on m.AccountId equals a.Id where m.CompanyId == companyId select new { m.RoleCode, a.Id, a.Code }).ToDictionaryAsync(x => x.RoleCode, x => (x.Id, x.Code));
        // Chưa tách tài khoản riêng cho phần chưa thực hiện thì dùng chung tài khoản lãi, lỗ tỷ giá đã thực hiện; bảng giải trình nhắc gắn nhãn DGL.
        (Guid, string)? First(params string[] codes) => codes.Where(roles.ContainsKey).Select(c => ((Guid, string)?)roles[c]).FirstOrDefault();
        return direct ? new(true, First(UnrealizedGainRole, FxPaymentService.GainRole), First(UnrealizedLossRole, FxPaymentService.LossRole), $"{UnrealizedGainRole} / {UnrealizedLossRole} (doanh thu, chi phí tài chính nhận lãi, lỗ đánh giá lại)")
            : new(false, First(RevaluationRole), First(RevaluationRole), $"{RevaluationRole} (TK nhận chênh lệch đánh giá lại)");
    }

    public async Task<IReadOnlyList<FxBalanceRow>> BalancesAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var (buckets, accounts) = await BucketsAsync(ctx.CompanyId, asOf);
        var monetary = await MonetaryAsync(ctx.CompanyId, accounts.Values);
        var partnerIds = buckets.Where(b => b.PartnerId is not null).Select(b => b.PartnerId!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code);
        return buckets.Select(b =>
        {
            var acc = accounts[b.AccountId];
            return new FxBalanceRow(b.AccountId, acc.Code, b.PartnerId, b.PartnerId is { } p ? partners[p] : null, b.Currency, b.ForeignBalance, b.BookBalance,
                b.BookRate, monetary.Contains(acc.Id), !monetary.Contains(acc.Id) ? NotMonetaryNote : acc.OpenItemNature == OpenItemNature.None ? null : "Đánh giá lại theo từng hóa đơn còn mở");
        }).OrderBy(r => r.AccountCode, StringComparer.Ordinal).ThenBy(r => r.PartnerCode).ThenBy(r => r.Currency).ToList();
    }

    /// <summary>
    /// Bảng xem trước đánh giá lại: từng số dư tiền/vay và từng hóa đơn còn mở, giá trị ghi sổ, tỷ giá áp dụng, giá trị mới và chênh lệch có dấu. Tỷ giá còn thiếu thì cột giá trị mới để trống.
    /// Không ghi gì; <see cref="FxRevaluationPlan.Fingerprint"/> gửi kèm khi ghi sổ để phát hiện số liệu đã đổi.
    /// </summary>
    public async Task<FxRevaluationPlan> PreviewAsync(SessionContext ctx, DateOnly date, IReadOnlyList<FxRate> rates, IReadOnlyCollection<FxExclusion>? exclusions = null, IReadOnlyCollection<FxRefundable>? refundable = null)
    {
        ctx.Require(Permissions.ReportView);
        var plan = (await PlanAsync(ctx, date, rates, exclusions ?? [], refundable ?? [])).Plan;
        // Chưa nhập tỷ giá nào là đang xem số dư, chưa phải định chạy lại.
        return rates.Count > 0 && await LastActiveAsync(ctx.CompanyId) is { } last && last.RevaluationDate == date ? plan with { RateConflict = RateConflict(last, rates) } : plan;
    }

    /// <summary>Phần giữ nguyên của một khoản trong lần đang tính. Changed: căn cứ hoặc số giữ đổi ở lần này nên phải lưu dù không có chênh lệch.</summary>
    private sealed record KeptPart(decimal Foreign, decimal Book, DateOnly Since, int Revision, string? Reason, bool Changed, string? Note)
    {
        public FxKeptIssue Issue { get; init; }
        public IReadOnlyList<FxKeptOption>? Options { get; init; }
    }

    private static void CheckRates(IReadOnlyList<FxRate> rates)
    {
        if (rates.Select(r => (r.Currency.ToUpperInvariant(), r.AccountId)).Distinct().Count() != rates.Count)
            throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi loại tiền chỉ nhập một bộ tỷ giá chung, mỗi tài khoản ngân hàng chỉ một bộ tỷ giá riêng.");
        foreach (var r in rates)
        {
            if (r.DebitBalanceRate <= 0 || r.CreditBalanceRate <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, $"Tỷ giá {r.Currency} phải lớn hơn 0.");
            if (decimal.Round(r.DebitBalanceRate, MoneyMath.RateScale) != r.DebitBalanceRate || decimal.Round(r.CreditBalanceRate, MoneyMath.RateScale) != r.CreditBalanceRate)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ giá {r.Currency} có quá {MoneyMath.RateScale} chữ số thập phân.");
        }
    }

    private async Task<(FxRevaluationPlan Plan, List<VoucherLineInput> Lines)> PlanAsync(SessionContext ctx, DateOnly date, IReadOnlyList<FxRate> rates, IReadOnlyCollection<FxExclusion> exclusions, IReadOnlyCollection<FxRefundable> refundable, FxKeptParts? history = null, bool replay = false)
    {
        CheckRates(rates);
        if (exclusions.Select(x => x.LineId).Distinct().Count() != exclusions.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi khoản chỉ loại trừ một lần.");
        if (refundable.Select(x => x.LineId).Distinct().Count() != refundable.Count || refundable.Any(x => exclusions.Any(e => e.LineId == x.LineId)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi khoản ứng trước chỉ chọn một lần: đánh giá lại hoặc không.");
        var excluded = exclusions.ToDictionary(x => x.LineId);
        var cash = refundable.ToDictionary(x => x.LineId);
        // Hai ngoại lệ dưới đây chỉ có ở TT99 (TK 413 mục 1.5.1). TT133 Điều 52 dùng một ngân hàng thường xuyên giao dịch và không có ngoại lệ cho nợ đã trích lập dự phòng.
        var tt99 = Regime.RegimeChangeService.PackOf((await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, date)).Code) != "TT133";
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
        var dp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
        var (all, accounts) = await BucketsAsync(ctx.CompanyId, date);
        var monetary = await MonetaryAsync(ctx.CompanyId, accounts.Values);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.Id, p.Code }).ToDictionaryAsync(p => p.Id, p => p.Code);
        var byCurrency = rates.Where(r => r.AccountId is null).ToDictionary(r => r.Currency.ToUpperInvariant());
        var own = rates.Where(r => r.AccountId is not null).ToDictionary(r => (r.AccountId!.Value, r.Currency.ToUpperInvariant()));
        bool OwnRate(Guid account) => tt99 && accounts[account].CashKind == CashKind.Bank;
        foreach (var (account, currency) in own.Keys)
        {
            if (!all.Any(b => b.AccountId == account && b.Currency == currency)) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Tỷ giá riêng {currency}: tài khoản không còn số dư loại tiền này. Tải lại rồi nhập lại.");
            if (!OwnRate(account)) throw new DomainException(ErrorCodes.ValidationFailed, tt99
                ? $"Tài khoản {accounts[account].Code} không phải tiền gửi ngân hàng nên dùng tỷ giá chung." : "Theo Thông tư 133, mọi khoản dùng tỷ giá của một ngân hàng thường xuyên giao dịch; không nhập tỷ giá riêng từng tài khoản.");
        }
        history ??= await FxKeptParts.LoadAsync(db, ctx.CompanyId, date, dp);
        var foreignDecimals = await db.Currencies.AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.DecimalPlaces, StringComparer.OrdinalIgnoreCase);
        var gl = new List<VoucherLineInput>();
        var rows = new List<FxRevaluationRow>();

        foreach (var b in all.Where(b => accounts[b.AccountId].OpenItemNature == OpenItemNature.None && b.Currency != company.FunctionalCurrency)
                     .OrderBy(b => accounts[b.AccountId].Code, StringComparer.Ordinal).ThenBy(b => b.PartnerId).ThenBy(b => b.Currency, StringComparer.Ordinal))
        {
            var acc = accounts[b.AccountId];
            var side = (b.ForeignBalance != 0 ? b.ForeignBalance : b.BookBalance) > 0 ? Side.Debit : Side.Credit;
            FxRevaluationRow Row(decimal? rate, decimal? target, decimal? adjustment, string? note) => new(null, b.AccountId, acc.Code, b.PartnerId,
                b.PartnerId is { } pid ? partners[pid] : null, null, null, null, b.Currency, side, b.ForeignBalance, b.BookBalance, b.BookRate, rate, target, adjustment, false, false, note, OwnRateAllowed: OwnRate(b.AccountId));
            // Doanh thu, chi phí, kho, nguyên giá… có ghi nguyên tệ chỉ để tra cứu: không phải khoản mục tiền tệ nên không đánh giá lại (quyết định 15, 16).
            if (!monetary.Contains(b.AccountId)) { rows.Add(Row(null, null, null, NotMonetaryNote) with { Excluded = true }); continue; }
            var has = own.TryGetValue((b.AccountId, b.Currency), out var r) || byCurrency.TryGetValue(b.Currency, out r);
            if (b.ForeignBalance != 0 && !has) { rows.Add(Row(null, null, null, null)); continue; }
            var (target, adjustment) = FxCalculator.Revalue(b, r ?? new FxRate(b.Currency, 1, 1), dp);   // không có tỷ giá: chỉ còn trường hợp nguyên tệ = 0, giá trị mới = 0
            rows.Add(Row(b.ForeignBalance == 0 ? null : side == Side.Debit ? r!.DebitBalanceRate : r!.CreditBalanceRate, target, adjustment,
                b.ForeignBalance == 0 ? "Nguyên tệ đã hết, xử lý phần quy đổi còn lại" : r!.AccountId is null ? null : $"Tỷ giá riêng{(string.IsNullOrWhiteSpace(r.Source) ? "" : $": {r.Source.Trim()}")}"));
            if (adjustment == 0) continue;
            gl.Add(new VoucherLineInput(b.AccountId, adjustment > 0 ? Side.Debit : Side.Credit, Math.Abs(adjustment), b.PartnerId, ForeignCurrency: b.Currency, Description:
                b.ForeignBalance == 0 ? $"Xử lý số dư quy đổi còn lại {b.Currency}" : $"Đánh giá lại {b.Currency} {b.ForeignBalance.Vn(2)} theo tỷ giá cuối kỳ"));
        }

        // Receivables/payables: each open foreign item is closed at its carrying amount and re-opened at the closing rate
        // (same partner, due date and foreign amount), so later payments settle it at the revalued rate. Lấy theo TỪNG khoản mở của mọi tài khoản có dòng ngoại tệ:
        // hai khoản đối ứng ròng bằng 0 vẫn là hai khoản, không được bỏ qua vì số dư gộp bằng 0.
        var settlement = new Settlement.SettlementService(db, audit, clock);
        foreach (var acc in accounts.Values.Where(a => a.OpenItemNature != OpenItemNature.None).OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            foreach (var item in (await settlement.OpenItemsAsync(ctx, acc.Id, null, date)).Where(i => i.ForeignCurrency is not null && i.ForeignCurrency != company.FunctionalCurrency))
            {
                var openForeign = item.OpenForeign ?? 0;
                var cur = item.ForeignCurrency!.ToUpperInvariant();
                var sign = (int)item.Side;
                // Khoản ngược chiều bản chất tài khoản là tiền ứng trước / khách trả trước: không đánh giá lại, trừ khi người lập xác nhận chắc chắn phải hoàn bằng tiền.
                var advance = item.Side == Side.Credit == (acc.OpenItemNature == OpenItemNature.Receivable);
                excluded.TryGetValue(item.JournalLineId, out var ex);
                if (cash.ContainsKey(item.JournalLineId) && !advance)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"{item.OriginVoucherNumber ?? item.VoucherNumber} là công nợ, luôn đánh giá lại; chỉ khoản ứng trước, khách trả trước mới cần chọn.");
                if (ex is null && advance && openForeign != 0 && !cash.ContainsKey(item.JournalLineId)) ex = new FxExclusion(item.JournalLineId, AdvanceNote);
                var name = item.OriginVoucherNumber ?? item.VoucherNumber;
                var provision = tt99 && !advance && acc.OpenItemNature == OpenItemNature.Receivable;
                var part = provision && openForeign > 0 ? Kept(item, name, cur, openForeign, ex) : null;
                // Phần không đánh giá lại: cả khoản khi không ghi số nguyên tệ.
                var kept = part?.Foreign ?? (ex is null ? 0 : ex.ForeignAmount ?? openForeign);
                if (part is null && ex?.ForeignAmount is { } asked && (asked <= 0 || asked > openForeign || !MoneyMath.HasAtMostDecimals(asked, MoneyMath.StorageScale)))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"{name}: phần không đánh giá lại phải lớn hơn 0 và không quá {openForeign.Vn(2)} {cur} còn mở.");
                // Phần đã trích lập dự phòng giữ giá trị ghi sổ gốc, chỉ phần còn lại theo tỷ giá mới; khoản nợ vẫn là một khoản.
                var keptBook = part?.Book ?? (kept == 0 ? 0 : FxSettlementMath.BookValue(openForeign, item.Open, kept, dp));
                var skip = kept == openForeign && keptBook == item.Open && (ex is not null || part is not null);
                FxRevaluationRow Row(decimal? rate, decimal? target, string? note) => new(item.JournalLineId, acc.Id, acc.Code, item.PartnerId, partners[item.PartnerId], item.VoucherNumber,
                    item.OriginVoucherNumber, item.DueDate, cur, item.Side, sign * openForeign, sign * item.Open, openForeign == 0 ? null : MoneyMath.Round(item.Open / openForeign, 6), rate,
                    target is { } t ? sign * t : null, target is { } t2 ? sign * (t2 - item.Open) : null, advance, skip, note, kept, ProvisionAllowed: provision,
                    KeptBook: keptBook, KeptSince: part?.Since, KeptRevision: part?.Revision ?? 0, KeptReason: part?.Reason, KeptChanged: part?.Changed ?? false, KeptOptions: part?.Options);
                if (part is { Issue: not FxKeptIssue.None })
                {
                    // Chưa biết phần giữ nguyên còn bao nhiêu: nêu ra để kế toán chọn, không tự tính và không cho ghi.
                    rows.Add(Row(null, null, part.Note) with { Excluded = false, Unresolved = true, KeptIssue = part.Issue });
                    continue;
                }
                if (ex is not null && !advance && part is null && item.Open != 0 && !RoundsAway(item, cur))
                    throw new DomainException(ErrorCodes.ValidationFailed, provision
                        ? $"{name} là nợ phải thu: chỉ loại được phần đã trích lập dự phòng, ghi rõ số nguyên tệ của phần đó."
                        : $"{name} là công nợ phải đánh giá lại, không loại trừ được. Chỉ loại được khoản ứng trước, khách trả trước.");
                if (skip) { rows.Add(Row(null, item.Open, advance ? AdvanceNote : part is null ? "Loại khỏi đánh giá lại" : part.Note)); continue; }
                var closeSide = item.Side == Side.Debit ? Side.Credit : Side.Debit;
                if (openForeign == 0)
                {
                    rows.Add(Row(null, 0, "Nguyên tệ đã hết, xử lý phần quy đổi còn lại"));
                    gl.Add(new VoucherLineInput(acc.Id, closeSide, item.Open, item.PartnerId, ForeignCurrency: cur,
                        Description: $"Xử lý số quy đổi còn lại của {item.VoucherNumber}", SettleJournalLineId: item.JournalLineId));
                    continue;
                }
                byCurrency.TryGetValue(cur, out var r);
                if (r is null && kept != openForeign) { rows.Add(Row(null, null, null)); continue; }
                decimal? rate = kept == openForeign ? null : item.Side == Side.Debit ? r!.DebitBalanceRate : r!.CreditBalanceRate;   // giữ cả khoản thì không cần tỷ giá
                var target = keptBook + (rate is { } used ? MoneyMath.Convert(openForeign - kept, used, dp) : 0);
                if (target != item.Open && (item.Open == 0 || target == 0))
                {
                    // Không ghi được dòng tiền 0 để đóng hoặc mở lại khoản này: nêu ra để người lập xử lý riêng, không lặng lẽ bỏ qua.
                    rows.Add(Row(rate, target, $"Còn {openForeign.Vn(MoneyMath.StorageScale)} {cur} nhưng giá trị quy đổi {(item.Open == 0 ? "đang ghi" : "mới")} làm tròn về 0: không ghi được chênh lệch, ghi lý do hoặc xử lý bằng chứng từ riêng") with { Adjustment = null, Unresolved = true });
                    continue;
                }
                rows.Add(Row(rate, target, cash.TryGetValue(item.JournalLineId, out var back) ? $"Phải hoàn bằng tiền: {back.Reason?.Trim()}" : part?.Note));
                if (target == item.Open) continue;
                var closeRate = Domain.Fx.FxSettlementMath.ExactRate(openForeign, item.Open, dp)
                                ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị ghi sổ của {item.VoucherNumber} theo tỷ giá 6 chữ số.");
                gl.Add(new VoucherLineInput(acc.Id, closeSide, item.Open, item.PartnerId, cur, openForeign, closeRate,
                    $"Tất toán {name} theo giá trị ghi sổ để đánh giá lại", SettleJournalLineId: item.JournalLineId));
                var newRate = kept == 0 ? rate!.Value : FxSettlementMath.ExactRate(openForeign, target, dp) ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị mới của {item.VoucherNumber} theo tỷ giá 6 chữ số.");
                gl.Add(new VoucherLineInput(acc.Id, item.Side, target, item.PartnerId, cur, openForeign, newRate,
                    rate is { } at ? $"{name} đánh giá lại {(openForeign - kept).Vn(2)} {cur} theo tỷ giá {at.Vn(2)}" : $"{name} giữ nguyên {kept.Vn(2)} {cur} theo giá trị đã trích lập dự phòng", item.DueDate));
            }
        }

        if (!replay && rows.Count(r => r.JournalLineId is { } id && (excluded.ContainsKey(id) || cash.ContainsKey(id))) != excluded.Count + cash.Count) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Có khoản đã chọn không còn mở. Tải lại rồi chọn lại.");

        var missing = rows.Where(r => !r.Excluded && r.Target is null && r.KeptIssue == FxKeptIssue.None).Select(r => r.Currency).Distinct().Order(StringComparer.Ordinal).ToList();
        var needed = rows.Where(r => !r.Excluded && r.ForeignBalance != 0 && !(r.OwnRateAllowed && own.ContainsKey((r.AccountId, r.Currency)))).Select(r => r.Currency).Distinct().Order(StringComparer.Ordinal).ToList();
        var counter = await CounterAsync(ctx.CompanyId, date);
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            rows.Select(r => new { r.JournalLineId, r.AccountId, r.PartnerId, r.Currency, r.Side, r.ForeignBalance, r.BookBalance, r.Rate, r.Target, r.Excluded, r.ExcludedForeign, r.KeptBook, r.KeptRevision, r.KeptIssue, r.IsAdvance, r.Unresolved, Gain = counter.Gain?.Id, Loss = counter.Loss?.Id, counter.Direct }))))[..32];
        return (new FxRevaluationPlan(date, needed, missing, rows, rows.Where(r => r.Adjustment > 0).Sum(r => r.Adjustment!.Value),
            -rows.Where(r => r.Adjustment < 0).Sum(r => r.Adjustment!.Value), fingerprint, counter.Codes, counter.Direct), gl);

        // Phần đã trích lập dự phòng của một khoản phải thu: lần đầu lấy theo giá trị ghi sổ lúc chọn; các lần sau mang nguyên số đã lưu, không chọn lại cũng vẫn giữ.
        KeptPart? Kept(Settlement.OpenItem item, string name, string currency, decimal openForeign, FxExclusion? ex)
        {
            DomainException Bad(string why) => new(ErrorCodes.ValidationFailed, $"{name}: {why}");
            string Text(decimal f, decimal b, DateOnly since) => $"Giữ nguyên {f.Vn(2)} {currency} = {b.Vn()} từ ngày {since.Vn()}";
            if (ex?.ForeignAmount is { } n && (n < 0 || (n == 0 && !ex.Change) || n > openForeign || !MoneyMath.HasAtMostDecimals(n, MoneyMath.StorageScale)))
                throw Bad($"phần không đánh giá lại phải lớn hơn 0 và không quá {openForeign.Vn(2)} {currency} còn mở.");
            if (ex?.KeptBook is { } kb && (kb < 0 || !MoneyMath.HasAtMostDecimals(kb, dp))) throw Bad("giá trị ghi sổ gốc của phần giữ nguyên không hợp lệ.");
            if (history!.At(item.JournalLineId, openForeign) is not { } found)
            {
                if (ex is null || (ex.ForeignAmount is null && ex.Allocation is null)) return null;
                if (ex.Change || ex.Allocation is not null || ex.KeptBook is not null) throw Bad("khoản này chưa có phần giữ nguyên để đổi.");
                var first = FxSettlementMath.BookValue(openForeign, item.Open, ex.ForeignAmount!.Value, dp);
                return new(ex.ForeignAmount.Value, first, date, 1, ex.Reason?.Trim(), true, Text(ex.ForeignAmount.Value, first, date));
            }
            var (b, issue) = found;
            if (issue == FxKeptIssue.Payment && ex?.Allocation is { } how)
            {
                if (ex.Change || ex.ForeignAmount is not null || ex.KeptBook is not null) throw Bad("chọn cách trừ phần thanh toán thì không nhập số khác.");
                var o = FxKeptParts.Options(b, openForeign, dp, foreignDecimals.GetValueOrDefault(currency, 2)).FirstOrDefault(x => x.Allocation == how) ?? throw Bad("cách trừ phần thanh toán không hợp lệ.");
                return new(o.Foreign, o.Book, b.Since, b.Revision + 1, ex.Reason?.Trim(), true, Text(o.Foreign, o.Book, b.Since));
            }
            if (ex?.Allocation is not null) throw Bad("khoản này không có thanh toán một phần cần chọn cách trừ.");
            if (ex is { Change: true, ForeignAmount: { } to })
            {
                if (issue == FxKeptIssue.Verify ? to > 0 && ex.KeptBook is not > 0 : ex.KeptBook is not null)
                    throw Bad(issue == FxKeptIssue.Verify ? "hồ sơ cũ thiếu cơ sở, phải nhập cả giá trị ghi sổ gốc của phần giữ nguyên." : "giá trị ghi sổ của phần giữ nguyên lấy theo căn cứ đã lưu, không nhập lại.");
                var book = to == 0 ? 0 : issue == FxKeptIssue.Verify ? ex.KeptBook!.Value : FxKeptParts.BookFor(b, to, openForeign, item.Open, dp);
                return new(to, book, b.Foreign == 0 ? date : b.Since, b.Revision + 1, ex.Reason?.Trim(), true, to == 0 ? "Không còn giữ nguyên phần đã trích lập dự phòng" : Text(to, book, b.Foreign == 0 ? date : b.Since));
            }
            if (issue == FxKeptIssue.Payment)
            {
                // Chưa chọn cách trừ: mặc định theo tỷ lệ (kế toán trưởng quyết 01/01/2027). Vẫn kèm các cách khác để kế toán đổi, và nói rõ trên dòng.
                var options = FxKeptParts.Options(b, openForeign, dp, foreignDecimals.GetValueOrDefault(currency, 2));
                var o = options.Single(x => x.Allocation == FxKeptAllocation.Proportional);
                if (ex?.ForeignAmount is { } typed && typed != o.Foreign)
                    throw Bad($"khoản nợ đã thu một phần, đang giữ nguyên {o.Foreign.Vn(2)} {currency} theo tỷ lệ; muốn đổi thành {typed.Vn(2)} thì chọn đổi phần giữ nguyên và ghi quyết định.");
                return new(o.Foreign, o.Book, b.Since, b.Revision + 1, b.Reason, false, $"{Text(o.Foreign, o.Book, b.Since)}; khoản nợ đã thu một phần, mặc định trừ theo tỷ lệ") { Options = options };
            }
            if (issue == FxKeptIssue.Verify)
                return new(0, 0, b.Since, b.Revision, b.Reason, false, $"Cần xác minh phần giữ nguyên (căn cứ ban đầu ngày {b.Since.Vn()}: {b.Foreign.Vn(2)} {currency} = {b.Book.Vn()}): {b.Problem}") { Issue = issue };
            if (b.Foreign == 0)
            {
                if (ex?.ForeignAmount is not { } fresh) return new(0, 0, b.Since, b.Revision, b.Reason, false, null);
                var value = FxSettlementMath.BookValue(openForeign, item.Open, fresh, dp);
                return new(fresh, value, date, b.Revision + 1, ex.Reason?.Trim(), true, Text(fresh, value, date));
            }
            if (ex?.ForeignAmount is { } same && same != b.Foreign)
                throw Bad($"đang giữ nguyên {b.Foreign.Vn(2)} {currency} từ ngày {b.Since.Vn()}; muốn đổi thành {same.Vn(2)} thì chọn đổi phần giữ nguyên và ghi quyết định.");
            return new(b.Foreign, b.Book, b.Since, b.Revision, b.Reason, false, Text(b.Foreign, b.Book, b.Since));
        }

        // Giá trị mới làm tròn về 0: cùng loại ngoại lệ với giá trị ghi sổ bằng 0.
        bool RoundsAway(Settlement.OpenItem item, string currency)
            => item.OpenForeign is > 0 && byCurrency.TryGetValue(currency, out var r) && MoneyMath.Convert(item.OpenForeign.Value, item.Side == Side.Debit ? r.DebitBalanceRate : r.CreditBalanceRate, dp) == 0;
    }

    /// <param name="exclusions">Khoản ứng trước người lập xác định không phải khoản mục tiền tệ (ví dụ ứng trước để nhận hàng): giữ nguyên giá trị ghi sổ, ghi lại lý do trong kết quả lần chạy.</param>
    /// <param name="expectedFingerprint">Dấu số liệu của bản đã xem trước; khác thì từ chối để xem lại.</param>
    public async Task<FxRevaluationRun> RevalueAsync(SessionContext ctx, DateOnly date, IReadOnlyList<FxRate> rates, string rateSource,
        IReadOnlyCollection<FxExclusion>? exclusions = null, string? expectedFingerprint = null, IReadOnlyCollection<FxRefundable>? refundable = null)
    {
        ctx.Require(Permissions.VoucherPost);
        if (string.IsNullOrWhiteSpace(rateSource)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi nguồn tỷ giá (ngân hàng, thời điểm).");
        CheckRates(rates);
        if (rates.Any(r => r.AccountId is not null && string.IsNullOrWhiteSpace(r.Source))) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi nguồn cho từng tỷ giá riêng của tài khoản ngân hàng.");
        var reasons = (exclusions ?? []).DistinctBy(x => x.LineId).ToDictionary(x => x.LineId, x => x.Reason?.Trim() ?? "");
        if (reasons.Values.Any(r => r.Length == 0)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do cho từng khoản không đánh giá lại.");
        foreach (var x in refundable ?? [])
            if (string.IsNullOrWhiteSpace(x.Reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi căn cứ cho từng khoản ứng trước được đánh giá lại (chắc chắn phải hoàn bằng tiền).");
            else reasons.TryAdd(x.LineId, x.Reason.Trim());
        return await db.InTransactionAsync(async () =>
        {
            var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == ctx.CompanyId && p.StartDate <= date && p.EndDate >= date)
                         ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Không có kỳ kế toán chứa ngày {date.Vn()}.");
            if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ.");
            var last = await LastActiveAsync(ctx.CompanyId);
            if (last is not null && last.RevaluationDate > date)
                throw new DomainException(ErrorCodes.InvalidStateTransition,
                    $"Đã đánh giá lại tỷ giá ngày {last.RevaluationDate:dd/MM/yyyy}; hủy lần đó trước nếu cần đánh giá lại từ ngày sớm hơn.");
            // Cùng ngày: lần chạy bổ sung phần chênh của chứng từ ghi sau lần trước (quyết định 18). Số dư đã đánh giá chỉ còn chênh của phần mới, nên phải dùng đúng bộ tỷ giá của lần trước.
            if (last is not null && last.RevaluationDate == date && RateConflict(last, rates) is { } conflict) throw new DomainException(ErrorCodes.InvalidStateTransition, conflict);
            var counter = await CounterAsync(ctx.CompanyId, date);
            if (counter.Gain is not { } gain || counter.Loss is not { } loss) throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {counter.Missing}.");

            var (plan, gl) = await PlanAsync(ctx, date, rates, exclusions ?? [], refundable ?? []);
            if (plan.MissingRates.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Thiếu tỷ giá cuối kỳ cho: {string.Join(", ", plan.MissingRates)}.");
            if (expectedFingerprint is not null && expectedFingerprint != plan.Fingerprint)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số dư ngoại tệ hoặc tỷ giá đã khác bản xem trước; xem trước lại rồi mới ghi sổ.");
            if (last is not null && last.RevaluationDate == date && plan.Gains + plan.Losses == 0 && !plan.Rows.Any(r => r.KeptChanged || r.Unresolved))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đã đánh giá lại ngày {date:dd/MM/yyyy} và không có chênh mới để chạy bổ sung.");
            if (plan.Rows.FirstOrDefault(r => r.Unresolved) is { } open)
                throw new DomainException(ErrorCodes.ValidationFailed, $"{open.OriginVoucherNumber ?? open.VoucherNumber}: {open.Note}.");
            var run = new FxRevaluationRun
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, RevaluationDate = date, RatesJson = JsonSerializer.Serialize(rates), RateSource = rateSource.Trim(),
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            // Lưu đủ mọi dòng, kể cả dòng không đổi giá trị: bảng giải trình đọc lại từ đây, không tính lại từ sổ đã có phát sinh sau đó.
            var result = plan.Rows.Select(r => new FxRunRow(r.AccountCode, r.PartnerId, r.VoucherNumber, r.OriginVoucherNumber, r.Currency, r.ForeignBalance, r.BookBalance, r.Target, r.Adjustment, r.Excluded,
                r.JournalLineId, r.AccountId, r.PartnerCode, r.BookRate, r.Rate, r.Note, r.IsAdvance, r.DueDate, r.KeptRevision > 0 ? r.KeptReason : r.JournalLineId is { } lid ? reasons.GetValueOrDefault(lid) ?? (r.Excluded && r.IsAdvance ? AdvanceNote : null) : null, r.ExcludedForeign,
                r.KeptRevision > 0 ? r.KeptBook : null, r.KeptSince, r.KeptRevision)).ToList();
            // TT99 TK 413 mục 4.2: báo cáo kết quả trình bày số thuần giữa tổng lãi và tổng lỗ của lần đánh giá lại, nên chỉ một bên doanh thu hoặc chi phí tài chính nhận số thuần.
            var (up, down) = counter.Direct ? (Math.Max(plan.Gains - plan.Losses, 0), Math.Max(plan.Losses - plan.Gains, 0)) : (plan.Gains, plan.Losses);
            if (up > 0) gl.Add(new VoucherLineInput(gain.Id, Side.Credit, up, Description: "Lãi chênh lệch tỷ giá do đánh giá lại"));
            if (down > 0) gl.Add(new VoucherLineInput(loss.Id, Side.Debit, down, Description: "Lỗ chênh lệch tỷ giá do đánh giá lại"));
            db.FxRevaluationRuns.Add(run);
            run.ResultJson = JsonSerializer.Serialize(result);
            if (gl.Count > 0)
            {
                var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.Revaluation, date, date,
                    $"Đánh giá lại khoản mục tiền tệ có gốc ngoại tệ ngày {date:dd/MM/yyyy} ({rateSource.Trim()})", gl, SourceSystem: FxSource, SourceId: run.Id.ToString()));
                run.VoucherId = v.Id;
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "fx.revalue", "fx_revaluation_run", run.Id.ToString(), new { date, rates, rateSource, excluded = exclusions ?? [], refundable = refundable ?? [], rows = result.Count, changed = result.Where(r => r.Excluded || r.Adjustment != 0) });
            await db.SaveChangesAsync();
            return run;
        });
    }

    public async Task ReverseAsync(SessionContext ctx, Guid runId, string reason)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy đánh giá lại.");
        await db.InTransactionAsync(async () =>
        {
            var run = await db.FxRevaluationRuns.FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Lần đánh giá lại không tồn tại.");
            if (run.Status != FxRunStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần đánh giá lại đã bị hủy.");
            var last = await LastActiveAsync(ctx.CompanyId);
            if (last!.Id != run.Id) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ hủy được lần đánh giá lại gần nhất.");
            if (run.VoucherId is { } runVoucher)
            {
                var lineIds = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id
                                     where e.VoucherId == runVoucher select l.Id).ToListAsync();
                if (await db.SettlementAllocations.AnyAsync(a => a.VoidedAt == null && a.SourceVoucherId != runVoucher
                                                                 && (lineIds.Contains(a.DebitLineId) || lineIds.Contains(a.CreditLineId))))
                    throw new DomainException(ErrorCodes.InvalidStateTransition,
                        "Khoản công nợ sau đánh giá lại đã được thanh toán / phân bổ; đảo chứng từ thanh toán hoặc hủy phân bổ đó trước.");
            }
            if (run.VoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, run.RevaluationDate, $"Hủy đánh giá lại tỷ giá: {reason}", allowModuleOwned: true);
            run.Status = FxRunStatus.Reversed;
            run.ReversedAt = clock.UtcNow;
            run.ReversedBy = ctx.UserId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "fx.reverse", "fx_revaluation_run", run.Id.ToString(), new { reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<FxRevaluationRun>> RunsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId)
            .OrderByDescending(r => r.RevaluationDate).ThenByDescending(r => r.CreatedAt).ToListAsync();
    }

    private Task<FxRevaluationRun?> LastActiveAsync(Guid companyId)
        => db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Active)
            .OrderByDescending(r => r.RevaluationDate).ThenByDescending(r => r.CreatedAt).FirstOrDefaultAsync();

    /// <summary>
    /// Thao tác khi bộ tỷ giá của lần đã chạy không dùng tiếp được (thêm loại tiền, thêm tỷ giá riêng của ngân hàng, đổi tỷ giá): hủy lần đó kèm lý do rồi chạy lại một lần.
    /// Một câu dùng chung cho bảng kiểm đóng kỳ, xem trước và lúc ghi sổ.
    /// </summary>
    public static string RerunGuide(DateOnly date)
        => $"Hủy lần đánh giá lại ngày {date.Vn()} kèm lý do (người có quyền đảo chứng từ), rồi chạy lại một lần với đủ tỷ giá ở màn Ngoại tệ. Không chạy bổ sung được vì lần bổ sung phải dùng đúng bộ tỷ giá cũ.";

    private static string? RateConflict(FxRevaluationRun last, IReadOnlyList<FxRate> rates)
    {
        var used = JsonSerializer.Deserialize<List<FxRate>>(last.RatesJson) ?? [];
        if (SameRates(used, rates)) return null;
        var added = rates.Where(r => r.AccountId is null && !used.Any(u => u.AccountId is null && u.Currency.Equals(r.Currency, StringComparison.OrdinalIgnoreCase))).Select(r => r.Currency.ToUpperInvariant()).ToList();
        var old = string.Join("; ", used.Where(u => u.AccountId is null).Select(u => u.DebitBalanceRate == u.CreditBalanceRate ? $"{u.Currency} {u.DebitBalanceRate.Vn(6)}" : $"{u.Currency} {u.DebitBalanceRate.Vn(6)} / {u.CreditBalanceRate.Vn(6)}"));
        var why = added.Count > 0 ? $"thêm tỷ giá {string.Join(", ", added)}" : rates.Any(r => r.AccountId is not null) || used.Any(u => u.AccountId is not null) ? "tỷ giá chung hoặc tỷ giá riêng của ngân hàng khác lần đó" : "tỷ giá khác lần đó";
        return $"Đã đánh giá lại ngày {last.RevaluationDate.Vn()} với tỷ giá khác ({why}{(old.Length > 0 ? $"; lần đó dùng {old}" : "")}). {RerunGuide(last.RevaluationDate)}";
    }

    private static bool SameRates(IReadOnlyList<FxRate> a, IReadOnlyList<FxRate> b)
    {
        static IEnumerable<(string, Guid?, decimal, decimal)> Key(IEnumerable<FxRate> r) => r.Select(x => (x.Currency.ToUpperInvariant(), x.AccountId, x.DebitBalanceRate, x.CreditBalanceRate)).Order();
        return Key(a).SequenceEqual(Key(b));
    }

    /// <summary>
    /// Lần đánh giá lại tại <paramref name="date"/> đã cũ chưa: tính lại với đúng tỷ giá, khoản loại trừ, khoản ứng trước của lần chạy gần nhất ngày đó.
    /// Còn chênh (Pending ≠ 0) nghĩa là có chứng từ ngoại tệ ghi sau lần chạy; bút toán của chính lần chạy đã nằm trong giá trị ghi sổ nên không bị tính là phát sinh mới.
    /// Null: chưa có lần chạy nào ngày đó.
    /// </summary>
    public async Task<FxStaleness?> StalenessAsync(SessionContext ctx, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        var last = await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.Status == FxRunStatus.Active && r.RevaluationDate == date)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync();
        if (last is null) return null;
        var rates = JsonSerializer.Deserialize<List<FxRate>>(last.RatesJson) ?? [];
        var rows = string.IsNullOrEmpty(last.ResultJson) ? [] : JsonSerializer.Deserialize<List<FxRunRow>>(last.ResultJson) ?? [];
        try
        {
            var dp = await db.Companies.Where(c => c.Id == ctx.CompanyId).Join(db.Currencies, c => c.FunctionalCurrency, c => c.Code, (_, c) => c.DecimalPlaces).FirstAsync();
            var history = await FxKeptParts.LoadAsync(db, ctx.CompanyId, date, dp);
            // Phần nợ đã dự phòng tự mang sang; khoản ứng trước, khoản làm tròn về 0 thì dùng lại lựa chọn cũ trên dòng đang mở thay cho dòng lúc chạy.
            var exclusions = rows.Where(r => r.Excluded && r.LineId is { } id && !history.Tracks(history.Current(id)) && !(r.IsAdvance && r.Reason == AdvanceNote))
                .Select(r => new FxExclusion(history.Current(r.LineId!.Value), r.Reason)).ToList();
            var refundable = rows.Where(r => r.IsAdvance && !r.Excluded && r.LineId is not null).Select(r => new FxRefundable(history.Current(r.LineId!.Value), r.Reason)).ToList();
            var (plan, _) = await PlanAsync(ctx, date, rates, exclusions, refundable, history, replay: true);
            var kept = plan.Rows.Where(r => r.KeptIssue != FxKeptIssue.None).Select(r => $"{r.OriginVoucherNumber ?? r.VoucherNumber}: {r.Note}").ToList();
            return new(last.Id, last.CreatedAt, plan.Gains + plan.Losses, plan.MissingRates, kept.Count == 0 ? null : string.Join("; ", kept) + ".");
        }
        catch (DomainException e) { return new(last.Id, last.CreatedAt, null, [], e.Message); }
    }

    /// <summary>Nhãn khai trên tài khoản (Danh mục tài khoản, cột Nhãn) cho khoản mục tiền tệ không nhận ra được từ khai báo tiền, công nợ hay khế ước vay, ví dụ TK vay chưa lập khế ước.</summary>
    public const string MonetaryTag = "KMTT";
    internal const string NotMonetaryNote = "Chưa khai là khoản mục tiền tệ (tiền, phải thu, phải trả, vay): nguyên tệ trên dòng chỉ để tra cứu, không đánh giá lại. Nếu đúng là khoản mục tiền tệ, gắn nhãn KMTT cho tài khoản.";

    /// <summary>
    /// Khoản mục tiền tệ có gốc ngoại tệ được đánh giá lại: tài khoản tiền (tiền mặt, tiền gửi, tiền đang chuyển), tài khoản theo dõi công nợ phải thu, phải trả,
    /// tài khoản gốc vay, lãi vay phải trả của khế ước, và tài khoản gắn nhãn KMTT. Xác định theo khai báo trên tài khoản, không theo mã ngoại tệ trên dòng (quyết định 15).
    /// </summary>
    private async Task<HashSet<Guid>> MonetaryAsync(Guid companyId, IEnumerable<Account> accounts)
    {
        var loans = await db.LoanContracts.AsNoTracking().Where(l => l.CompanyId == companyId).Select(l => new { l.PrincipalAccountId, l.AccruedInterestAccountId }).ToListAsync();
        var loanAccounts = loans.Select(l => l.PrincipalAccountId).Concat(loans.Select(l => l.AccruedInterestAccountId)).ToHashSet();
        return accounts.Where(a => a.CashKind != CashKind.None || a.OpenItemNature != OpenItemNature.None || loanAccounts.Contains(a.Id)
                                   || (a.ReportTags ?? "").Split(',').Contains(MonetaryTag, StringComparer.Ordinal)).Select(a => a.Id).ToHashSet();
    }

    private async Task<(List<FxBucket> Buckets, Dictionary<Guid, Account> Accounts)> BucketsAsync(Guid companyId, DateOnly asOf)
    {
        var lines = await db.JournalLines.AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.ForeignCurrency != null && l.PostingDate <= asOf)
            .Select(l => new { l.AccountId, l.PartnerId, l.ForeignCurrency, l.Side, l.Amount, l.ForeignAmount }).ToListAsync();
        var buckets = FxCalculator.Buckets(lines.Select(l => (l.AccountId, l.PartnerId, l.ForeignCurrency!.ToUpperInvariant(), l.Side, l.Amount, l.ForeignAmount)));
        var ids = lines.Select(l => l.AccountId).Distinct().ToList();   // mọi tài khoản có dòng ngoại tệ, kể cả khi số dư gộp bằng 0
        var accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        return (buckets, accounts);
    }
}
