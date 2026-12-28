using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Management;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record ResourceSourceInput(string Code, string Name, string Kind, Guid ExpenseAccountId, string Unit = "m3", ResourceTaxBasis Basis = ResourceTaxBasis.Extracted, string? TaxCode = null, string? LicenseNo = null, Guid? CostCenterId = null, bool IsActive = true);
public sealed record ResourceRateInput(Guid SourceId, DateOnly EffectiveFrom, decimal UnitPrice, decimal TaxPercent, string LegalBasis);
public sealed record ResourceEntryInput(Guid SourceId, Guid PeriodId, decimal ExtractedQuantity, decimal CommercialQuantity = 0, decimal Relief = 0, string? Note = null, Guid? SeenEntryId = null);
public sealed record ResourceRateView(Guid Id, DateOnly EffectiveFrom, decimal UnitPrice, decimal TaxPercent, string LegalBasis, bool Voided, string? VoidReason);
public sealed record ResourceSourceView(Guid Id, string Code, string Name, string Kind, string? TaxCode, string Unit, string? LicenseNo, string Basis, Guid ExpenseAccountId, string ExpenseAccount, Guid? CostCenterId, string? CostCenter, bool IsActive, long RowVersion, IReadOnlyList<ResourceRateView> Rates);

/// <summary>Một dòng của bảng 01/TAIN. Số trống là chưa nhập sản lượng hoặc chưa khai giá, kèm <c>Problem</c>.</summary>
public sealed record ResourceTaxRow(Guid SourceId, Guid? EntryId, string Code, string Name, string Kind, string? TaxCode, string Unit, string? LicenseNo, decimal? Extracted, decimal? Commercial, decimal? Taxable, decimal? UnitPrice, decimal? TaxPercent,
    decimal? GrossTax, decimal? Relief, decimal? Tax, string? Note, string? Problem);
public sealed record ResourceTaxMonth(Guid PeriodId, DateOnly PeriodStart, DateOnly PeriodEnd, IReadOnlyList<ResourceTaxRow> Rows, decimal GrossTax, decimal Relief, decimal Tax, string? VoucherNumber, Guid? VoucherId, string? VoucherStatus, decimal? LedgerTax, string LedgerNote, string Fingerprint);
public sealed record ResourceTaxYear(int Year, IReadOnlyList<ResourceTaxRow> Rows, decimal GrossTax, decimal Relief, decimal Tax, decimal DeclaredMonthly, decimal Difference, decimal? LedgerTax, string LedgerNote);
public sealed record PassThroughFeeRow(Guid AccountId, string AccountCode, string AccountName, string Item, decimal Quantity, decimal Amount, int Invoices);
public sealed record PassThroughFeeListing(DateOnly From, DateOnly To, IReadOnlyList<PassThroughFeeRow> Rows, decimal Total, decimal? LedgerAmount, string LedgerNote);

/// <summary>
/// Thuế tài nguyên: danh mục nguồn khai thác, giá tính thuế và thuế suất do đơn vị khai theo quyết định của địa phương, sổ sản lượng từng kỳ, chứng từ nháp ghi nhận chi phí và số liệu cho 01/TAIN, 02/TAIN.
/// Phần mềm không có sẵn đơn giá hay thuế suất nào.
/// </summary>
public sealed class ResourceTaxService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock, TaxObligationService obligations)
{
    public const string Source = "HAK.TAIN";
    public const string PayableRole = "RESOURCE_TAX_PAYABLE";
    public const string TaxType = "Tài nguyên";
    private const string YearForm = "02/TAIN";

    private static void RequireSetup(SessionContext ctx) => ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage, Permissions.CatalogManage);
    private static void RequireEntry(SessionContext ctx) => ctx.RequireAny(Permissions.TaxPrepare, Permissions.VoucherCreate, Permissions.ConfigManage);

    // ------------------------------------------------------------------ danh mục nguồn, giá, thuế suất

    public async Task<IReadOnlyList<ResourceSourceView>> SourcesAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.VoucherCreate, Permissions.ConfigManage, Permissions.CatalogManage);
        var rates = (await db.ResourceTaxRates.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId).ToListAsync()).ToLookup(r => r.SourceId);
        var rows = await (from s in db.ResourceSources.AsNoTracking() join a in db.Accounts on s.ExpenseAccountId equals a.Id join c in db.CostCenters on s.CostCenterId equals (Guid?)c.Id into cs from c in cs.DefaultIfEmpty()
                          where s.CompanyId == ctx.CompanyId select new { S = s, Account = a.Code + " " + a.Name, Center = c == null ? null : c.Code + " " + c.Name }).ToListAsync();
        return rows.OrderBy(r => r.S.Code, StringComparer.Ordinal).Select(r => new ResourceSourceView(r.S.Id, r.S.Code, r.S.Name, r.S.Kind, r.S.TaxCode, r.S.Unit, r.S.LicenseNo, r.S.Basis.ToString(), r.S.ExpenseAccountId, r.Account, r.S.CostCenterId, r.Center, r.S.IsActive, r.S.RowVersion,
            rates[r.S.Id].OrderByDescending(x => x.EffectiveFrom).ThenBy(x => x.VoidedAt).Select(x => new ResourceRateView(x.Id, x.EffectiveFrom, x.UnitPrice, x.TaxPercent, x.LegalBasis, x.VoidedAt is not null, x.VoidReason)).ToList())).ToList();
    }

    public async Task<ResourceSource> SaveSourceAsync(SessionContext ctx, Guid? id, ResourceSourceInput input, long? expectedVersion = null)
    {
        RequireSetup(ctx);
        var (code, name, kind, unit) = (TaxText.Required(input.Code, "mã nguồn khai thác", 30), TaxText.Required(input.Name, "tên nguồn khai thác", 250), TaxText.Required(input.Kind, "loại tài nguyên", 100), TaxText.Required(input.Unit, "đơn vị tính", 20));
        if (!Enum.IsDefined(input.Basis)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn sản lượng tính thuế.");
        return await db.InTransactionAsync(async () =>
        {
            await TaxAccrual.ExpenseAsync(db, ctx.CompanyId, input.ExpenseAccountId);
            await CostCenterService.RequireAsync(db, ctx.CompanyId, input.CostCenterId, "Nguồn khai thác");
            if ((await db.ResourceSources.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Id != id).Select(x => x.Code).ToListAsync()).Any(x => string.Equals(x, code, StringComparison.OrdinalIgnoreCase))) throw new DomainException(ErrorCodes.DuplicateCode, $"Mã nguồn {code} đã có.");
            ResourceSource s;
            if (id is null) db.ResourceSources.Add(s = new ResourceSource { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            else
            {
                s = await db.ResourceSources.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Nguồn khai thác không tồn tại.");
                RowVersionCheck.Require(expectedVersion, s.RowVersion, $"Nguồn {s.Code}");
            }
            (s.Code, s.Name, s.Kind, s.Unit, s.Basis) = (code, name, kind, unit, input.Basis);
            (s.TaxCode, s.LicenseNo) = (TaxText.Optional(input.TaxCode, 50), TaxText.Optional(input.LicenseNo, 100));
            (s.ExpenseAccountId, s.CostCenterId, s.IsActive) = (input.ExpenseAccountId, input.CostCenterId, input.IsActive);
            s.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "tax.resource.source_create" : "tax.resource.source_update", "resource_source", s.Id.ToString(), new { s.Code, s.Name, s.Basis, s.ExpenseAccountId, s.CostCenterId, s.IsActive }, s.RowVersion);
            await db.SaveChangesAsync();
            return s;
        });
    }

    public async Task<ResourceTaxRate> AddRateAsync(SessionContext ctx, ResourceRateInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        if (input.UnitPrice <= 0 || !MoneyMath.HasAtMostDecimals(input.UnitPrice, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Giá tính thuế phải lớn hơn 0, tối đa 4 chữ số lẻ.");
        if (input.TaxPercent is < 0 or > 100 || !MoneyMath.HasAtMostDecimals(input.TaxPercent, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Thuế suất từ 0 đến 100, tối đa 4 chữ số lẻ.");
        var basis = TaxText.Required(input.LegalBasis, "căn cứ (số quyết định, ngày)", 500);
        return await db.InTransactionAsync(async () =>
        {
            if (!await db.ResourceSources.AnyAsync(s => s.Id == input.SourceId && s.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Nguồn khai thác không tồn tại.");
            if (await db.ResourceTaxRates.AnyAsync(r => r.SourceId == input.SourceId && r.EffectiveFrom == input.EffectiveFrom && r.VoidedAt == null)) throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có giá và thuế suất áp dụng từ {input.EffectiveFrom.Vn()}; hủy dòng cũ trước khi khai lại.");
            var r = new ResourceTaxRate { Id = Ids.New(), CompanyId = ctx.CompanyId, SourceId = input.SourceId, EffectiveFrom = input.EffectiveFrom, UnitPrice = input.UnitPrice, TaxPercent = input.TaxPercent, LegalBasis = basis, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.ResourceTaxRates.Add(r);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.resource.rate", "resource_source", input.SourceId.ToString(), new { r.EffectiveFrom, r.UnitPrice, r.TaxPercent, r.LegalBasis });
            await db.SaveChangesAsync();
            return r;
        });
    }

    /// <summary>Hủy dòng khai sai. Sản lượng đã nhập giữ giá và thuế suất đã chụp; muốn tính lại thì nhập lại sản lượng của kỳ đó.</summary>
    public async Task VoidRateAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var r = await db.ResourceTaxRates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Dòng giá này không tồn tại hoặc đã hủy.");
            (r.VoidedAt, r.VoidedBy, r.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.resource.rate_void", "resource_source", r.SourceId.ToString(), new { r.EffectiveFrom, reason });
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ sản lượng từng kỳ

    /// <summary>Ghi sản lượng của một nguồn trong kỳ. Nhập lại thì dòng cũ bị hủy và giữ lại làm dấu vết; <c>SeenEntryId</c> là dòng người nhập đang thấy, khác thì có người vừa nhập trước.</summary>
    public async Task<ResourceTaxEntry> SaveEntryAsync(SessionContext ctx, ResourceEntryInput input)
    {
        RequireEntry(ctx);
        foreach (var q in new[] { input.ExtractedQuantity, input.CommercialQuantity })
            if (q < 0 || !MoneyMath.HasAtMostDecimals(q, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Sản lượng không được âm, tối đa 4 chữ số lẻ.");
        var note = TaxText.Optional(input.Note, 500);
        return await db.InTransactionAsync(async () =>
        {
            var period = await PeriodAsync(ctx, input.PeriodId);
            await RequireNoVoucherAsync(ctx, period);
            var s = await db.ResourceSources.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.SourceId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Nguồn khai thác không tồn tại.");
            var old = await db.ResourceTaxEntries.FirstOrDefaultAsync(e => e.SourceId == s.Id && e.PeriodId == period.Id && e.VoidedAt == null);
            if (old?.Id != input.SeenEntryId) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Sản lượng của {s.Code} kỳ này vừa được người khác nhập; tải lại rồi xem số mới.");
            var rate = await RateAsync(s.Id, period.EndDate) ?? throw new DomainException(ErrorCodes.RuleMissing, $"Chưa khai giá tính thuế và thuế suất của nguồn {s.Code} áp dụng đến ngày {period.EndDate.Vn()}.");
            var taxable = s.Basis == ResourceTaxBasis.Extracted ? input.ExtractedQuantity : input.CommercialQuantity;
            var gross = MoneyMath.Round(taxable * rate.UnitPrice * rate.TaxPercent / 100, await ManagementLedger.DecimalsAsync(db, ctx.CompanyId));
            TaxText.Money(input.Relief, "Thuế được miễn, giảm", allowZero: true);
            if (input.Relief > gross) throw new DomainException(ErrorCodes.ValidationFailed, $"Thuế được miễn, giảm lớn hơn thuế phát sinh {gross.Vn()}.");
            if (old is not null)
            {
                (old.VoidedAt, old.VoidedBy, old.VoidReason) = (clock.UtcNow, ctx.UserId, "Nhập lại sản lượng");
                await db.SaveChangesAsync();   // mỗi nguồn, mỗi kỳ chỉ có một dòng còn hiệu lực
            }
            var e = new ResourceTaxEntry
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, SourceId = s.Id, PeriodId = period.Id, PeriodStart = period.StartDate, PeriodEnd = period.EndDate, ExtractedQuantity = input.ExtractedQuantity, CommercialQuantity = input.CommercialQuantity, TaxableQuantity = taxable,
                UnitPrice = rate.UnitPrice, TaxPercent = rate.TaxPercent, GrossTax = gross, Relief = input.Relief, Tax = gross - input.Relief, Note = note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.ResourceTaxEntries.Add(e);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.resource.entry", "resource_source", s.Id.ToString(), new { period = period.StartDate, e.ExtractedQuantity, e.CommercialQuantity, e.UnitPrice, e.TaxPercent, e.Tax, replaces = old?.Id });
            await db.SaveChangesAsync();
            return e;
        });
    }

    public async Task VoidEntryAsync(SessionContext ctx, Guid id, string reason)
    {
        RequireEntry(ctx);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var e = await db.ResourceTaxEntries.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Dòng sản lượng này không tồn tại hoặc đã hủy.");
            await RequireNoVoucherAsync(ctx, await PeriodAsync(ctx, e.PeriodId));
            (e.VoidedAt, e.VoidedBy, e.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.resource.entry_void", "resource_source", e.SourceId.ToString(), new { period = e.PeriodStart, reason });
            await db.SaveChangesAsync();
        });
    }

    private async Task<AccountingPeriod> PeriodAsync(SessionContext ctx, Guid id)
        => await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");

    private Task<ResourceTaxRate?> RateAsync(Guid sourceId, DateOnly asOf)
        => db.ResourceTaxRates.AsNoTracking().Where(r => r.SourceId == sourceId && r.EffectiveFrom <= asOf && r.VoidedAt == null).OrderByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync();

    private async Task RequireNoVoucherAsync(SessionContext ctx, AccountingPeriod period)
    {
        if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ; mở lại kỳ trước khi sửa sản lượng.");
        var (_, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, period.Id.ToString());
        if (live is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Kỳ {period.StartDate:MM/yyyy} đã lập chứng từ thuế tài nguyên {live.Number}; hủy nháp hoặc đảo chứng từ đó trước khi sửa sản lượng.");
    }

    // ------------------------------------------------------------------ 01/TAIN, 02/TAIN, chứng từ

    public async Task<ResourceTaxMonth> MonthAsync(SessionContext ctx, Guid periodId)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.VoucherCreate, Permissions.ConfigManage);
        var period = await PeriodAsync(ctx, periodId);
        var entries = await db.ResourceTaxEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.PeriodId == period.Id && e.VoidedAt == null).ToDictionaryAsync(e => e.SourceId);
        var sources = await db.ResourceSources.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId).ToListAsync();
        var rows = new List<ResourceTaxRow>();
        foreach (var s in sources.Where(s => s.IsActive || entries.ContainsKey(s.Id)).OrderBy(s => s.Code, StringComparer.Ordinal))
        {
            if (entries.TryGetValue(s.Id, out var e)) { rows.Add(Row(s, e, null)); continue; }
            var rate = await RateAsync(s.Id, period.EndDate);
            rows.Add(new(s.Id, null, s.Code, s.Name, s.Kind, s.TaxCode, s.Unit, s.LicenseNo, null, null, null, rate?.UnitPrice, rate?.TaxPercent, null, null, null, null, rate is null ? "Chưa khai giá tính thuế và thuế suất" : "Chưa nhập sản lượng"));
        }
        var (_, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, period.Id.ToString());
        var tax = entries.Values.Sum(e => e.Tax);
        var ledger = await TaxAccrual.AmountAsync(db, ctx.CompanyId, period.StartDate, period.EndDate, PayableRole);
        var accounts = sources.OrderBy(s => s.Id).Select(s => new { s.Id, s.ExpenseAccountId, s.CostCenterId });
        var seen = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { period.Id, entries = entries.Values.OrderBy(e => e.Id).Select(e => new { e.Id, e.Tax }), accounts })))[..32];
        return new(period.Id, period.StartDate, period.EndDate, rows, entries.Values.Sum(e => e.GrossTax), entries.Values.Sum(e => e.Relief), tax, live?.Number, live?.Id, live?.Status.ToString(), ledger, TaxAccrual.Problem(ledger, tax), seen);
    }

    private static ResourceTaxRow Row(ResourceSource s, ResourceTaxEntry e, string? problem)
        => new(s.Id, e.Id, s.Code, s.Name, s.Kind, s.TaxCode, s.Unit, s.LicenseNo, e.ExtractedQuantity, e.CommercialQuantity, e.TaxableQuantity, e.UnitPrice, e.TaxPercent, e.GrossTax, e.Relief, e.Tax, e.Note, problem);

    /// <summary>Bảng quyết toán năm: cộng các kỳ theo nguồn; nguồn đổi giá hoặc thuế suất trong năm thì mỗi mức một dòng.</summary>
    public async Task<ResourceTaxYear> YearAsync(SessionContext ctx, int year)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Year(year);
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var entries = await db.ResourceTaxEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.VoidedAt == null && e.PeriodEnd >= from && e.PeriodEnd <= to).ToListAsync();
        var sources = await db.ResourceSources.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId).ToDictionaryAsync(s => s.Id);
        var rows = entries.GroupBy(e => (e.SourceId, e.UnitPrice, e.TaxPercent)).OrderBy(g => sources[g.Key.SourceId].Code, StringComparer.Ordinal).ThenBy(g => g.Min(e => e.PeriodEnd)).Select(g => Row(sources[g.Key.SourceId], new ResourceTaxEntry
        {
            ExtractedQuantity = g.Sum(e => e.ExtractedQuantity), CommercialQuantity = g.Sum(e => e.CommercialQuantity), TaxableQuantity = g.Sum(e => e.TaxableQuantity), UnitPrice = g.Key.UnitPrice, TaxPercent = g.Key.TaxPercent,
            GrossTax = g.Sum(e => e.GrossTax), Relief = g.Sum(e => e.Relief), Tax = g.Sum(e => e.Tax), Note = $"{g.Count()} kỳ",
        }, null) with { EntryId = null }).ToList();
        var tax = entries.Sum(e => e.Tax);
        var declared = await DeclaredMonthlyAsync(ctx, from, to);
        var ledger = await TaxAccrual.AmountAsync(db, ctx.CompanyId, from, to, PayableRole);
        return new(year, rows, entries.Sum(e => e.GrossTax), entries.Sum(e => e.Relief), tax, declared, tax - declared, ledger, TaxAccrual.Problem(ledger, tax));
    }

    private async Task<decimal> DeclaredMonthlyAsync(SessionContext ctx, DateOnly from, DateOnly to)
        => await obligations.DeclaredAsync(ctx.CompanyId, TaxType, from, to, exceptCode: YearForm);

    /// <summary>Chứng từ nháp: Nợ tài khoản chi phí của từng nguồn / Có thuế tài nguyên phải nộp.</summary>
    public async Task<Voucher> CreateVoucherAsync(SessionContext ctx, Guid periodId, string expectedFingerprint)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var month = await MonthAsync(ctx, periodId);
            var (key, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, periodId.ToString());
            if (live is not null) throw new DomainException(ErrorCodes.DuplicateSource, $"Kỳ này đã có chứng từ thuế tài nguyên {live.Number}.");
            if (month.Fingerprint != expectedFingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Sản lượng hoặc tài khoản nhận chi phí đã khác bảng vừa xem; xem lại rồi mới lập chứng từ.");
            if (month.Rows.Where(r => r.Tax is null).Select(r => r.Code).ToList() is { Count: > 0 } missing) throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa nhập sản lượng của nguồn {string.Join(", ", missing)} (không khai thác thì nhập 0).");
            if (month.Tax == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Kỳ này không phát sinh thuế tài nguyên phải nộp.");
            var payable = await TaxAccrual.RoleAsync(db, ctx.CompanyId, PayableRole, "thuế tài nguyên phải nộp");
            var sources = await db.ResourceSources.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId).ToDictionaryAsync(s => s.Id);
            var text = $"Thuế tài nguyên kỳ {month.PeriodStart:MM/yyyy}";
            var lines = month.Rows.Where(r => r.Tax > 0).Select(r => new VoucherLineInput(sources[r.SourceId].ExpenseAccountId, Side.Debit, r.Tax!.Value, Description: $"{text}: {r.Name}", CostCenterId: sources[r.SourceId].CostCenterId)).ToList();
            lines.Add(new(payable, Side.Credit, month.Tax, Description: text));
            return await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, month.PeriodEnd, month.PeriodEnd, text, lines, SourceSystem: Source, SourceId: key, SourceVersion: "1"));
        });
    }

    /// <summary>Đưa số thuế của kỳ (01/TAIN) hoặc phần chênh của quyết toán năm (02/TAIN) vào sổ nghĩa vụ thuế.</summary>
    public async Task<Guid> DeclareAsync(SessionContext ctx, Guid? periodId, int? year, string authority, DateOnly? dueDate, DateOnly date, string reference)
    {
        if (periodId is { } p)
        {
            var m = await MonthAsync(ctx, p);
            if (m.Rows.Any(r => r.Tax is null)) throw new DomainException(ErrorCodes.ValidationFailed, "Còn nguồn chưa nhập sản lượng của kỳ này.");
            return await obligations.DeclareAsync(ctx, new(TaxType, authority, m.PeriodStart, m.PeriodEnd, "01/TAIN", DueDate: dueDate), m.Tax, date, reference);
        }
        var y = await YearAsync(ctx, year ?? throw new DomainException(ErrorCodes.ValidationFailed, "Chọn kỳ hoặc năm khai thuế."));
        return await obligations.DeclareAsync(ctx, new(TaxType, authority, new DateOnly(y.Year, 1, 1), new DateOnly(y.Year, 12, 31), YearForm, DueDate: dueDate), y.Difference, date, reference);
    }

    // ------------------------------------------------------------------ phí thu hộ

    /// <summary>Phí thu hộ trên hóa đơn bán đã ghi sổ (hóa đơn trả lại, giảm giá là số âm), phục vụ khai nộp phí bảo vệ môi trường.</summary>
    public async Task<PassThroughFeeListing> FeesAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        var lines = await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices on l.InvoiceId equals i.Id join a in db.Accounts on l.AccountId equals (Guid?)a.Id join t in db.Items on l.ItemId equals (Guid?)t.Id into ts from t in ts.DefaultIfEmpty()
                           where i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && i.PostingDate >= @from && i.PostingDate <= to && l.IsPassThroughFee
                           select new { a.Id, a.Code, a.Name, Item = t == null ? l.Description : t.Code + " " + t.Name, i.Purpose, InvoiceId = i.Id, l.BasisQuantity, l.FunctionalAmount }).ToListAsync();
        var rows = lines.GroupBy(l => (l.Id, l.Code, l.Name, Item: l.Item ?? "")).OrderBy(g => g.Key.Code, StringComparer.Ordinal).ThenBy(g => g.Key.Item, StringComparer.Ordinal).Select(g =>
        {
            decimal Sum(Func<decimal, decimal, decimal> pick) => g.Sum(l => pick(l.BasisQuantity, l.FunctionalAmount) * (l.Purpose is InvoicePurpose.Return or InvoicePurpose.Discount ? -1 : 1));
            return new PassThroughFeeRow(g.Key.Id, g.Key.Code, g.Key.Name, g.Key.Item, Sum((q, _) => q), Sum((_, a) => a), g.Select(l => l.InvoiceId).Distinct().Count());
        }).ToList();
        var total = rows.Sum(r => r.Amount);
        var ledger = await TaxAccrual.AmountAsync(db, ctx.CompanyId, from, to, Trade.InvoiceService.PassThroughRole);
        return new(from, to, rows, total, ledger, TaxAccrual.Problem(ledger, total));
    }

    public async Task<Guid> DeclareFeesAsync(SessionContext ctx, DateOnly from, DateOnly to, string authority, DateOnly? dueDate, DateOnly date, string reference)
        => await obligations.DeclareAsync(ctx, new("Phí BVMT", authority, from, to, DueDate: dueDate), (await FeesAsync(ctx, from, to)).Total, date, reference);
}
