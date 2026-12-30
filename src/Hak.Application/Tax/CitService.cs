using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Reports;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record CitAdjustmentInput(int Year, string Indicator, decimal Amount, string Description, string LegalBasis, string? Evidence = null, Guid? VoucherId = null);
public sealed record CitLossInput(int LossYear, decimal Amount, string Reference);
public sealed record CitLossUseInput(Guid LossId, int Year, decimal Amount);
public sealed record CitIncentiveInput(int Year, string Kind, string UnitName, string Condition, decimal Revenue, decimal Cost, decimal StandardRate, decimal IncentiveRate, string? UnitTaxCode = null, string? TaxAuthority = null, bool OtherProvince = false, string? ProjectName = null,
    string? ProjectCode = null, string? Field = null, string? ExpansionCriteria = null, int? RateYears = null, int? RateFrom = null, int? ReliefYears = null, int? ReliefFrom = null, decimal ExemptIncome = 0, decimal LossOffset = 0, decimal ReliefPercent = 0, decimal PriorOverpaid = 0, decimal PaidInYear = 0);
public sealed record CitUnitInput(int Year, CitUnitKind Kind, string Name, decimal Cost, string? TaxCode = null, string? Ward = null, string? Province = null, string? TaxAuthority = null, decimal PriorOverpaid = 0, decimal PaidInYear = 0);
public sealed record CitExtras(IReadOnlyList<CitIncentive> Incentives, IReadOnlyList<CitAllocationUnit> Units);
public sealed record CitLossView(Guid Id, int LossYear, decimal Amount, decimal Used, decimal Remaining, int LastUseYear, string Reference, IReadOnlyList<CitLossUse> Uses, decimal? Suggested);
public sealed record CitProvisional(decimal? FinalTax, decimal PaidInTime, decimal PaidTotal, decimal PaidByFinalization, DateOnly CountedThrough, decimal? Required, decimal? Shortfall, string Note);
public sealed record CitWorksheet(int Year, decimal? AccountingProfit, string ProfitNote, IReadOnlyList<CitAdjustment> Adjustments, IReadOnlyDictionary<string, decimal> ByIndicator,
    IReadOnlyList<CitLossView> Losses, decimal? IncomeBeforeLoss, CitProvisional Provisional);

/// <summary>
/// Bảng tính thuế TNDN của một năm: lợi nhuận kế toán, các khoản điều chỉnh có căn cứ, theo dõi lỗ từng năm và số đã tạm nộp. Thuế suất, ưu đãi do người lập nhập trên hồ sơ,
/// phần mềm không tự đặt. Không có tờ khai quý: thuế TNDN quý chỉ tạm nộp.
/// </summary>
public sealed partial class CitService(HakDbContext db, AuditService audit, IClock clock, ReportService reports, TaxObligationService obligations)
{
    public async Task<CitWorksheet> WorksheetAsync(SessionContext ctx, int year)
    {
        ctx.Require(Permissions.ReportView);
        TaxText.Year(year);
        var (profit, note) = await ProfitAsync(ctx, year);
        var adjustments = await db.CitAdjustments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Year == year && a.VoidedAt == null).OrderBy(a => a.CreatedAt).ToListAsync();
        var by = Totals(adjustments);
        decimal Sum(params string[] codes) => codes.Sum(c => by.GetValueOrDefault(c));
        // Chưa có lợi nhuận kế toán thì chưa có thu nhập và chưa đề xuất chuyển lỗ, không tính như lợi nhuận bằng 0.
        decimal? income = profit is not { } p ? null : Math.Max(0m, p + Sum("B2", "B3", "B4", "B5", "B6", "B7") - Sum("B9", "B10", "B11", "B12") - Sum("C2"));
        var losses = await db.CitLosses.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.VoidedAt == null).OrderBy(l => l.LossYear).ToListAsync();
        var uses = (await db.CitLossUses.AsNoTracking().Where(u => u.CompanyId == ctx.CompanyId && u.VoidedAt == null).ToListAsync()).ToLookup(u => u.LossId);
        var already = losses.Sum(l => uses[l.Id].Where(u => u.Year == year).Sum(u => u.Amount));
        var suggested = CitRules.SuggestUse(losses.Select(l => (l.Id, l.LossYear, l.Amount - uses[l.Id].Sum(u => u.Amount))), year, Math.Max(0m, (income ?? 0m) - already)).ToDictionary(x => x.LossId, x => x.Amount);
        return new CitWorksheet(year, profit, note, adjustments, by,
            losses.Select(l => { var used = uses[l.Id].Sum(u => u.Amount); return new CitLossView(l.Id, l.LossYear, l.Amount, used, l.Amount - used, CitRules.LastUseYear(l.LossYear), l.Reference, uses[l.Id].OrderBy(u => u.Year).ToList(), income is null ? null : suggested.GetValueOrDefault(l.Id)); }).ToList(),
            income, await ProvisionalAsync(ctx, year));
    }

    /// <summary>Nguồn số liệu cho tờ khai quyết toán.</summary>
    public async Task<Dictionary<string, TaxSourceValue>> SourcesAsync(SessionContext ctx, int year)
    {
        var w = await WorksheetAsync(ctx, year);
        var d = new Dictionary<string, TaxSourceValue> { ["CIT.PROFIT"] = new(w.AccountingProfit, w.ProfitNote) };
        foreach (var code in CitRules.AdjustmentIndicators)
        {
            var n = w.Adjustments.Count(a => a.Indicator == code);
            d["CIT.ADJ." + code] = new(w.ByIndicator.GetValueOrDefault(code), n == 0 ? "Bảng điều chỉnh không có khoản nào." : $"{n} khoản trong bảng điều chỉnh.");
        }
        var pending = w.Losses.Sum(l => l.Suggested ?? 0);
        d["CIT.LOSS"] = new(w.Losses.Sum(l => l.Uses.Where(u => u.Year == year).Sum(u => u.Amount)), "Sổ theo dõi lỗ: phần đã chọn chuyển vào năm này."
            + (pending > 0 ? $" Còn {pending.Vn()} đồng lỗ còn hạn chưa chuyển dù năm này vẫn còn thu nhập (Điều 7 Nghị định 320/2025: chuyển toàn bộ và liên tục)." : ""));
        d["CIT.PAID"] = new(w.Provisional.PaidByFinalization, $"Các khoản đã nộp cho năm này trong sổ nghĩa vụ thuế, tính đến {CitRules.FinalizationDue(year).Vn()} (ghi chú 3 của mẫu 03/TNDN); phần thuộc bất động sản phải tách tay.");
        return d;
    }

    public async Task<Guid> AddAdjustmentAsync(SessionContext ctx, CitAdjustmentInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Year(input.Year);
        var code = TaxCodes.Normalize(input.Indicator);
        if (!CitRules.AdjustmentIndicators.Contains(code)) throw new DomainException(ErrorCodes.ValidationFailed, $"Chọn chỉ tiêu nhận số: {string.Join(", ", CitRules.AdjustmentIndicators)}.");
        TaxText.Money(input.Amount, "Số điều chỉnh");
        var a = new CitAdjustment { Id = Ids.New(), CompanyId = ctx.CompanyId, Year = input.Year, Indicator = code, Amount = input.Amount, Description = TaxText.Required(input.Description, "nội dung điều chỉnh", 500),
            LegalBasis = TaxText.Required(input.LegalBasis, "căn cứ pháp lý", 500), Evidence = TaxText.Optional(input.Evidence, 500), VoucherId = input.VoucherId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            if (a.VoucherId is { } v && !await db.Vouchers.AnyAsync(x => x.Id == v && x.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Chứng từ không tồn tại ở công ty này.");
            db.CitAdjustments.Add(a);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.adjustment", "cit_adjustment", a.Id.ToString(), new { a.Year, a.Indicator, a.Amount });
            await db.SaveChangesAsync();
            return a.Id;
        });
    }

    public async Task<Guid> AddLossAsync(SessionContext ctx, CitLossInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Year(input.LossYear);
        TaxText.Money(input.Amount, "Số lỗ");
        var l = new CitLoss { Id = Ids.New(), CompanyId = ctx.CompanyId, LossYear = input.LossYear, Amount = input.Amount, Reference = TaxText.Required(input.Reference, "chứng cứ của số lỗ (tờ khai quyết toán, biên bản)", 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            if (await db.CitLosses.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.LossYear == l.LossYear && x.VoidedAt == null))
                throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có số lỗ của năm {l.LossYear}. Muốn đổi thì hủy số cũ có ghi lý do rồi nhập lại.");
            db.CitLosses.Add(l);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.loss", "cit_loss", l.Id.ToString(), new { l.LossYear, l.Amount });
            await db.SaveChangesAsync();
            return l.Id;
        });
    }

    public async Task<Guid> UseLossAsync(SessionContext ctx, CitLossUseInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Money(input.Amount, "Số lỗ chuyển");
        return await db.InTransactionAsync(async () =>
        {
            var loss = await db.CitLosses.AsNoTracking().FirstOrDefaultAsync(l => l.Id == input.LossId && l.CompanyId == ctx.CompanyId && l.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Không có số lỗ này.");
            if (!CitRules.CanUse(loss.LossYear, input.Year)) throw new DomainException(ErrorCodes.ValidationFailed, $"Lỗ năm {loss.LossYear} chỉ chuyển được vào các năm {loss.LossYear + 1} đến {CitRules.LastUseYear(loss.LossYear)}.");
            var used = (await db.CitLossUses.AsNoTracking().Where(u => u.LossId == loss.Id && u.VoidedAt == null).Select(u => u.Amount).ToListAsync()).Sum();
            if (used + input.Amount > loss.Amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Lỗ năm {loss.LossYear} chỉ còn {(loss.Amount - used).Vn()} đồng chưa chuyển.");
            var u = new CitLossUse { Id = Ids.New(), CompanyId = ctx.CompanyId, LossId = loss.Id, Year = input.Year, Amount = input.Amount, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.CitLossUses.Add(u);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.loss_use", "cit_loss", loss.Id.ToString(), new { input.Year, input.Amount });
            await db.SaveChangesAsync();
            return u.Id;
        });
    }

    /// <summary>Dữ liệu của phụ lục ưu đãi (03-3A) và phân bổ (03-8).</summary>
    public async Task<CitExtras> ExtrasAsync(SessionContext ctx, int year)
    {
        ctx.Require(Permissions.ReportView);
        return new(await db.CitIncentives.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Year == year && x.VoidedAt == null).OrderBy(x => x.CreatedAt).ToListAsync(),
            await db.CitAllocationUnits.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Year == year && x.VoidedAt == null).OrderBy(x => x.Kind).ThenBy(x => x.CreatedAt).ToListAsync());
    }

    public async Task<Guid> AddIncentiveAsync(SessionContext ctx, CitIncentiveInput r)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Year(r.Year);
        foreach (var (v, what) in new[] { (r.Revenue, "Doanh thu"), (r.Cost, "Chi phí"), (r.ExemptIncome, "Thu nhập miễn thuế"), (r.LossOffset, "Lỗ chuyển, bù trừ"), (r.PriorOverpaid, "Số nộp thừa kỳ trước"), (r.PaidInYear, "Số đã tạm nộp") }) TaxText.Money(v, what, allowZero: true);
        if (r.StandardRate is <= 0 or > 100 || r.IncentiveRate is < 0 or > 100 || r.IncentiveRate > r.StandardRate) throw new DomainException(ErrorCodes.ValidationFailed, "Thuế suất phổ thông phải lớn hơn 0, thuế suất ưu đãi từ 0 đến bằng thuế suất phổ thông.");
        if (r.ReliefPercent is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Tỷ lệ miễn, giảm thuế từ 0 đến 100 (100 là miễn).");
        foreach (var y in new[] { r.RateFrom, r.ReliefFrom }.OfType<int>()) if (y is < 1990 or > 2100) throw new DomainException(ErrorCodes.ValidationFailed, "Năm bắt đầu ưu đãi không hợp lệ.");
        foreach (var n in new[] { r.RateYears, r.ReliefYears }.OfType<int>()) if (n is < 1 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Số năm ưu đãi không hợp lệ.");
        var x = new CitIncentive { Id = Ids.New(), CompanyId = ctx.CompanyId, Year = r.Year, Kind = TaxText.Required(r.Kind, "loại ưu đãi", 200), UnitName = TaxText.Required(r.UnitName, "tên đơn vị có ưu đãi", 300), Condition = TaxText.Required(r.Condition, "điều kiện hưởng ưu đãi và căn cứ pháp lý", 500),
            UnitTaxCode = TaxText.Optional(r.UnitTaxCode, 20), TaxAuthority = TaxText.Optional(r.TaxAuthority, 200), OtherProvince = r.OtherProvince, ProjectName = TaxText.Optional(r.ProjectName, 300), ProjectCode = TaxText.Optional(r.ProjectCode, 100), Field = TaxText.Optional(r.Field, 300),
            ExpansionCriteria = TaxText.Optional(r.ExpansionCriteria, 300), RateYears = r.RateYears, RateFrom = r.RateFrom, ReliefYears = r.ReliefYears, ReliefFrom = r.ReliefFrom, Revenue = r.Revenue, Cost = r.Cost, ExemptIncome = r.ExemptIncome, LossOffset = r.LossOffset, StandardRate = r.StandardRate,
            IncentiveRate = r.IncentiveRate, ReliefPercent = r.ReliefPercent, PriorOverpaid = r.PriorOverpaid, PaidInYear = r.PaidInYear, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            db.CitIncentives.Add(x);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.incentive", "cit_incentive", x.Id.ToString(), new { x.Year, x.UnitName, x.TotalSaving });
            await db.SaveChangesAsync();
            return x.Id;
        });
    }

    public async Task<Guid> AddUnitAsync(SessionContext ctx, CitUnitInput r)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Year(r.Year);
        if (!Enum.IsDefined(r.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn loại đơn vị phân bổ.");
        foreach (var (v, what) in new[] { (r.Cost, "Chi phí"), (r.PriorOverpaid, "Số nộp thừa kỳ trước"), (r.PaidInYear, "Số đã tạm nộp") }) TaxText.Money(v, what, allowZero: true);
        var x = new CitAllocationUnit { Id = Ids.New(), CompanyId = ctx.CompanyId, Year = r.Year, Kind = r.Kind, Name = TaxText.Required(r.Name, "tên đơn vị", 300), TaxCode = TaxText.Optional(r.TaxCode, 20), Ward = TaxText.Optional(r.Ward, 200), Province = TaxText.Optional(r.Province, 200),
            TaxAuthority = TaxText.Optional(r.TaxAuthority, 200), Cost = r.Cost, PriorOverpaid = r.PriorOverpaid, PaidInYear = r.PaidInYear, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            if (r.Kind == CitUnitKind.HeadOffice && await db.CitAllocationUnits.AnyAsync(u => u.CompanyId == ctx.CompanyId && u.Year == r.Year && u.Kind == CitUnitKind.HeadOffice && u.VoidedAt == null))
                throw new DomainException(ErrorCodes.DuplicateSource, $"Năm {r.Year} đã có dòng của tỉnh nơi đóng trụ sở chính.");
            db.CitAllocationUnits.Add(x);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.allocation", "cit_allocation_unit", x.Id.ToString(), new { x.Year, x.Name, x.Cost });
            await db.SaveChangesAsync();
            return x.Id;
        });
    }

    /// <summary>Hủy một dòng điều chỉnh, số lỗ, lần chuyển lỗ, dòng ưu đãi hoặc đơn vị phân bổ; dòng cũ giữ lại cùng lý do.</summary>
    public async Task VoidAsync(SessionContext ctx, string kind, Guid id, string reason)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            switch (kind)
            {
                case "adjustment":
                    var a = await db.CitAdjustments.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing();
                    (a.VoidedAt, a.VoidedBy, a.VoidReason) = (now, ctx.UserId, reason);
                    break;
                case "loss":
                    var l = await db.CitLosses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing();
                    if (await db.CitLossUses.AnyAsync(u => u.LossId == id && u.VoidedAt == null)) throw new DomainException(ErrorCodes.InvalidStateTransition, "Số lỗ này đã chuyển vào năm khác; hủy các lần chuyển trước.");
                    (l.VoidedAt, l.VoidedBy, l.VoidReason) = (now, ctx.UserId, reason);
                    break;
                case "use":
                    var u = await db.CitLossUses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing();
                    (u.VoidedAt, u.VoidedBy, u.VoidReason) = (now, ctx.UserId, reason);
                    break;
                case "incentive":
                    var n = await db.CitIncentives.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing();
                    (n.VoidedAt, n.VoidedBy, n.VoidReason) = (now, ctx.UserId, reason);
                    break;
                case "unit":
                    var t = await db.CitAllocationUnits.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing();
                    (t.VoidedAt, t.VoidedBy, t.VoidReason) = (now, ctx.UserId, reason);
                    break;
                default: throw new DomainException(ErrorCodes.ValidationFailed, "Loại dòng không hợp lệ.");
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.void", "cit_" + kind, id.ToString(), new { reason });
            await db.SaveChangesAsync();
        });
        static DomainException Missing() => new(ErrorCodes.NotFound, "Dòng này không tồn tại hoặc đã hủy.");
    }

    private static Dictionary<string, decimal> Totals(IEnumerable<CitAdjustment> rows) => rows.GroupBy(a => a.Indicator).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));

    /// <summary>Lợi nhuận trước thuế = Mã số 50 của báo cáo kết quả kinh doanh theo chế độ của năm (B02-DN hoặc B02-DNN). Chưa nhập mẫu, chưa có số liệu hoặc mẫu lỗi thì để trống, không tự lấy 0.</summary>
    private Task<(decimal?, string)> ProfitAsync(SessionContext ctx, int year) => IncomeLineAsync(ctx, year, Domain.Reports.Indicator.ProfitBeforeTax);

    /// <summary>Một chỉ tiêu của báo cáo kết quả kinh doanh của năm theo chế độ của năm; chưa tính được thì trả null kèm lý do, không tự lấy 0.</summary>
    private async Task<(decimal?, string)> IncomeLineAsync(SessionContext ctx, int year, Domain.Reports.Indicator indicator, string what = "lợi nhuận trước thuế")
    {
        var (run, set, note) = await IncomeStatementAsync(ctx, year, what);
        if (run is null) return (null, note);
        if (Domain.Reports.StatementSet.Code(set!.IncomeForm, indicator) is not { } code) return (null, $"Mẫu {set.IncomeForm} không có chỉ tiêu này; nhập {what} và ghi nguồn.");
        var line = run.Lines.FirstOrDefault(l => l.Code == code);
        return line is { Value: { } v, Error: null } ? (v, $"Mã số {code}, {note}.") : (null, $"Chưa tính được mã số {code} của {note}{(line?.Error is { } e ? $": {e}" : "")}.");
    }

    /// <summary>Báo cáo kết quả kinh doanh của năm theo chế độ của năm đó; không chạy được thì trả lý do, có thì lời chú là mẫu và phiên bản đã dùng.</summary>
    internal async Task<(ReportRun? Run, Domain.Reports.StatementSet? Set, string Note)> IncomeStatementAsync(SessionContext ctx, int year, string what = "lợi nhuận trước thuế")
    {
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var (set, form, template, regime) = await reports.StatementAsync(ctx, Domain.Reports.StatementKind.Income, to);
        if (set is null) return (null, null, $"Phần mềm chưa có bộ mẫu báo cáo của chế độ {regime}; nhập {what} và ghi nguồn.");
        // Năm tài chính lệch năm dương lịch có thể vắt qua hai chế độ: hai mẫu có mã số khác nghĩa nên không tự cộng.
        if ((await reports.StatementAsync(ctx, Domain.Reports.StatementKind.Income, from)).Set?.Suffix != set.Suffix) return (null, null, $"Năm {year} vắt qua hai chế độ kế toán; nhập {what} của từng phần và ghi nguồn.");
        if (template is not { } t) return (null, null, $"Chưa nhập mẫu {form} ở Báo cáo theo mẫu; nhập {what} và ghi nguồn.");
        if (!await db.JournalLines.AnyAsync(l => l.CompanyId == ctx.CompanyId && l.PostingDate >= from && l.PostingDate <= to)) return (null, null, $"Năm {year} chưa có bút toán nào trên sổ.");
        return (await reports.RunAsync(ctx, t.Id, from, to), set, $"mẫu {t.Code} phiên bản {t.Version}{(t.Status == Domain.Reports.ReportDefinitionStatus.Verified ? "" : " (mẫu chưa xác minh)")}");
    }

    private async Task<CitProvisional> ProvisionalAsync(SessionContext ctx, int year)
    {
        var through = new DateOnly(year + 1, 1, 31);   // hạn tạm nộp quý IV: ngày cuối của tháng đầu quý sau
        var paid = await obligations.PaymentsAsync(ctx, "TNDN", new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var inTime = paid.Where(p => p.Date <= through).Sum(p => p.Amount);
        var latest = await db.TaxDossiers.AsNoTracking().Include(d => d.Lines).Where(d => d.CompanyId == ctx.CompanyId && d.FormCode == "03/TNDN" && d.PeriodFrom == new DateOnly(year, 1, 1)
                && d.Status != TaxDossierStatus.Cancelled && d.Status != TaxDossierStatus.Rejected).OrderByDescending(d => d.SupplementNo).FirstOrDefaultAsync();
        var final = latest?.Lines.FirstOrDefault(l => l.Code == "E")?.Amount;
        return new CitProvisional(final, inTime, paid.Sum(p => p.Amount), paid.Where(p => p.Date <= CitRules.FinalizationDue(year)).Sum(p => p.Amount), through, final is { } f ? Math.Round(f * CitRules.ProvisionalRatio, 0, MidpointRounding.AwayFromZero) : null,
            final is { } g ? CitRules.ProvisionalShortfall(g, inTime) : null,
            final is null ? "Chưa có hồ sơ quyết toán của năm nên chưa so được với mức 80%." : "So với chỉ tiêu [E] của hồ sơ quyết toán mới nhất trong phần mềm.");
    }
}
