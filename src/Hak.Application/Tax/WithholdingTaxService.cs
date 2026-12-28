using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Equity;
using Hak.Application.Fx;
using Hak.Application.Management;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record WithholdingTermInput(Guid PartnerId, string ContractNo, string Description, WithholdingMethod Method, decimal VatPercent, decimal CitPercent, Guid ExpenseAccountId, string LegalBasis, DateOnly? ContractDate = null, bool VatDeductible = true, Guid? CostCenterId = null);
public sealed record WithholdingTermView(Guid Id, Guid PartnerId, string Partner, string ContractNo, DateOnly? ContractDate, string Description, string Method, decimal VatPercent, decimal CitPercent, bool VatDeductible, Guid ExpenseAccountId, string ExpenseAccount, string? CostCenter, string LegalBasis, bool Voided, string? VoidReason);

/// <summary>Tính theo hóa đơn mua (<c>InvoiceId</c>, để trống <c>Amount</c> là lấy phần chưa tính) hoặc theo số tiền khi thanh toán trước, có thể bằng nguyên tệ kèm tỷ giá.</summary>
public sealed record WithholdingInput(Guid TermId, DateOnly TaxDate, Guid? InvoiceId = null, decimal? Amount = null, string? Currency = null, decimal? ForeignAmount = null, decimal? ExchangeRate = null, string? Description = null);
public sealed record WithholdingPreviewLine(string AccountCode, string AccountName, string Side, decimal Amount, string? Description);
public sealed record WithholdingPreview(string Method, decimal ContractAmount, decimal VatPercent, decimal CitPercent, decimal VatRevenue, decimal CitRevenue, decimal VatTax, decimal CitTax, decimal TotalTax, decimal PayToContractor, decimal? InvoiceAmount, decimal? AlreadyTaxed,
    IReadOnlyList<WithholdingPreviewLine> Lines, string Fingerprint);

/// <summary>Một dòng của bảng kê 01/NTNN; chứng từ bị đảo hiện thêm một dòng số âm ở kỳ của ngày đảo.</summary>
public sealed record WithholdingRow(Guid EntryId, DateOnly PostingDate, string Partner, string? PartnerTaxCode, string ContractNo, DateOnly? ContractDate, string Description, string Method, string? InvoiceNumber, string Currency, decimal? ForeignAmount, decimal ContractAmount,
    decimal VatRevenue, decimal VatPercent, decimal VatTax, decimal CitRevenue, decimal CitPercent, decimal CitTax, string VoucherNumber, Guid VoucherId, bool Reversal);
public sealed record WithholdingListing(DateOnly From, DateOnly To, IReadOnlyList<WithholdingRow> Rows, decimal VatTax, decimal CitTax, decimal Total, decimal? LedgerTax, string LedgerNote, IReadOnlyList<WithholdingPending> Pending);
public sealed record WithholdingPending(Guid VoucherId, string VoucherNumber, string Status, string Partner, decimal Tax);

/// <summary>Một dòng khấu trừ thuế TNCN từ đầu tư vốn (06/TNCN).</summary>
public sealed record InvestmentPitRow(DateOnly PostingDate, string Partner, string? TaxCode, string Resolution, decimal Income, decimal Tax, string VoucherNumber, Guid VoucherId, bool Reversal);
public sealed record InvestmentPitListing(DateOnly From, DateOnly To, IReadOnlyList<InvestmentPitRow> Rows, int People, decimal Income, decimal Tax, decimal? LedgerTax, string LedgerNote);

/// <summary>
/// Thuế nhà thầu nước ngoài và thuế TNCN từ đầu tư vốn. Tỷ lệ thuế nằm ở điều khoản của từng hợp đồng do kế toán nhập. Mỗi lần tính ra một chứng từ nháp nguồn <see cref="Source"/>; lần tính có hiệu lực khi chứng từ đã ghi sổ,
/// hủy nháp hoặc đảo chứng từ là bỏ lần tính.
/// </summary>
public sealed class WithholdingTaxService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock, TaxObligationService obligations)
{
    public const string Source = "HAK.FCT";
    public const string VatRole = "FCT_VAT_PAYABLE";
    public const string CitRole = "FCT_CIT_PAYABLE";
    private const string DividendRole = "DIVIDEND_PIT_PAYABLE";

    private static void RequireSetup(SessionContext ctx) => ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);

    // ------------------------------------------------------------------ điều khoản hợp đồng

    public async Task<IReadOnlyList<WithholdingTermView>> TermsAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.VoucherCreate, Permissions.ConfigManage);
        var rows = await (from t in db.WithholdingTaxTerms.AsNoTracking() join p in db.BusinessPartners on t.PartnerId equals p.Id join a in db.Accounts on t.ExpenseAccountId equals a.Id join c in db.CostCenters on t.CostCenterId equals (Guid?)c.Id into cs from c in cs.DefaultIfEmpty()
                          where t.CompanyId == ctx.CompanyId select new { T = t, Partner = p.Code + " " + p.Name, Account = a.Code + " " + a.Name, Center = c == null ? null : c.Code + " " + c.Name }).ToListAsync();
        return rows.OrderBy(r => r.T.VoidedAt is not null).ThenByDescending(r => r.T.CreatedAt).Select(r => new WithholdingTermView(r.T.Id, r.T.PartnerId, r.Partner, r.T.ContractNo, r.T.ContractDate, r.T.Description, r.T.Method.ToString(), r.T.VatPercent, r.T.CitPercent, r.T.VatDeductible,
            r.T.ExpenseAccountId, r.Account, r.Center, r.T.LegalBasis, r.T.VoidedAt is not null, r.T.VoidReason)).ToList();
    }

    public async Task<WithholdingTaxTerm> AddTermAsync(SessionContext ctx, WithholdingTermInput input)
    {
        RequireSetup(ctx);
        if (!Enum.IsDefined(input.Method)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn cách tính: doanh nghiệp nộp thay (NET) hoặc khấu trừ từ tiền trả nhà thầu (GROSS).");
        foreach (var (percent, what) in new[] { (input.VatPercent, "GTGT"), (input.CitPercent, "TNDN") })
            if (percent is < 0 or >= 100 || !MoneyMath.HasAtMostDecimals(percent, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ lệ thuế {what} trên doanh thu từ 0 đến dưới 100.");
        if (input.VatPercent == 0 && input.CitPercent == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập ít nhất một tỷ lệ thuế lớn hơn 0.");
        var term = new WithholdingTaxTerm
        {
            Id = Ids.New(), CompanyId = ctx.CompanyId, PartnerId = input.PartnerId, ContractNo = TaxText.Required(input.ContractNo, "số hợp đồng", 100), ContractDate = input.ContractDate, Description = TaxText.Required(input.Description, "nội dung công việc", 500), Method = input.Method,
            VatPercent = input.VatPercent, CitPercent = input.CitPercent, VatDeductible = input.VatDeductible, ExpenseAccountId = input.ExpenseAccountId, CostCenterId = input.CostCenterId, LegalBasis = TaxText.Required(input.LegalBasis, "căn cứ của tỷ lệ thuế", 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
        };
        return await db.InTransactionAsync(async () =>
        {
            if (!await db.BusinessPartners.AnyAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Chọn nhà thầu.");
            await TaxAccrual.ExpenseAsync(db, ctx.CompanyId, input.ExpenseAccountId);
            await CostCenterService.RequireAsync(db, ctx.CompanyId, input.CostCenterId, "Điều khoản thuế nhà thầu");
            db.WithholdingTaxTerms.Add(term);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.fct.term", "withholding_tax_term", term.Id.ToString(), new { term.ContractNo, term.PartnerId, term.Method, term.VatPercent, term.CitPercent, term.VatDeductible, term.LegalBasis });
            await db.SaveChangesAsync();
            return term;
        });
    }

    /// <summary>Ngừng dùng điều khoản (khai sai, hợp đồng đổi). Các lần đã tính giữ tỷ lệ đã chụp.</summary>
    public async Task VoidTermAsync(SessionContext ctx, Guid id, string reason)
    {
        RequireSetup(ctx);
        reason = TaxText.Required(reason, "lý do", 500);
        await db.InTransactionAsync(async () =>
        {
            var t = await db.WithholdingTaxTerms.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Điều khoản này không tồn tại hoặc đã ngừng dùng.");
            (t.VoidedAt, t.VoidedBy, t.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.fct.term_void", "withholding_tax_term", t.Id.ToString(), new { t.ContractNo, reason });
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ tính thuế và lập chứng từ

    private sealed record Plan(WithholdingTaxTerm Term, WithholdingAmounts Tax, decimal Amount, string Currency, decimal? Foreign, decimal? Rate, decimal? InvoiceAmount, decimal? AlreadyTaxed, string Text, List<VoucherLineInput> Lines, string Fingerprint);

    public async Task<WithholdingPreview> PreviewAsync(SessionContext ctx, WithholdingInput input)
    {
        ctx.RequireAny(Permissions.VoucherCreate, Permissions.TaxPrepare, Permissions.ReportView);
        var p = await PlanAsync(ctx, input);
        var ids = p.Lines.Select(l => l.AccountId).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        return new(p.Term.Method.ToString(), p.Amount, p.Term.VatPercent, p.Term.CitPercent, p.Tax.VatRevenue, p.Tax.CitRevenue, p.Tax.VatTax, p.Tax.CitTax, p.Tax.VatTax + p.Tax.CitTax, p.Term.Method == WithholdingMethod.Net ? p.Amount : p.Amount - p.Tax.VatTax - p.Tax.CitTax,
            p.InvoiceAmount, p.AlreadyTaxed, p.Lines.Select(l => new WithholdingPreviewLine(accounts[l.AccountId].Code, accounts[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount, l.Description)).ToList(), p.Fingerprint);
    }

    public async Task<Voucher> CreateAsync(SessionContext ctx, WithholdingInput input, string expectedFingerprint)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var p = await PlanAsync(ctx, input);
            if (p.Fingerprint != expectedFingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số thuế nhà thầu đã khác bảng xem trước; xem trước lại rồi mới lập chứng từ.");
            var id = Ids.New();
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.TaxDate, input.TaxDate, p.Text, p.Lines, SourceSystem: Source, SourceId: id.ToString(), SourceVersion: "1"));
            db.WithholdingTaxEntries.Add(new WithholdingTaxEntry
            {
                Id = id, CompanyId = ctx.CompanyId, TermId = p.Term.Id, PartnerId = p.Term.PartnerId, InvoiceId = input.InvoiceId, TaxDate = input.TaxDate, Method = p.Term.Method, VatPercent = p.Term.VatPercent, CitPercent = p.Term.CitPercent, Currency = p.Currency, ForeignAmount = p.Foreign, ExchangeRate = p.Rate,
                ContractAmount = p.Amount, VatRevenue = p.Tax.VatRevenue, CitRevenue = p.Tax.CitRevenue, VatTax = p.Tax.VatTax, CitTax = p.Tax.CitTax, VoucherId = v.Id, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.fct.compute", "withholding_tax_entry", id.ToString(), new { p.Term.ContractNo, p.Term.Method, p.Amount, p.Tax.VatTax, p.Tax.CitTax, voucher = v.Number });
            await db.SaveChangesAsync();
            return v;
        });
    }

    private async Task<Plan> PlanAsync(SessionContext ctx, WithholdingInput input)
    {
        var term = await db.WithholdingTaxTerms.AsNoTracking().FirstOrDefaultAsync(t => t.Id == input.TermId && t.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Điều khoản thuế nhà thầu không tồn tại.");
        if (term.VoidedAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Điều khoản của hợp đồng {term.ContractNo} đã ngừng dùng.");
        var decimals = await ManagementLedger.DecimalsAsync(db, ctx.CompanyId);
        var functional = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        CommercialInvoice? invoice = null;
        decimal? invoiceAmount = null, taxed = null, foreign = null, rate = null;
        var currency = functional;
        decimal amount;
        if (input.InvoiceId is { } invoiceId)
        {
            invoice = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            if (invoice.Kind != InvoiceKind.Purchase || invoice.Purpose != InvoicePurpose.Normal || invoice.PartnerId != term.PartnerId) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn hóa đơn mua của đúng nhà thầu trên hợp đồng.");
            if (invoice.Status != InvoiceStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {invoice.Number} chưa ghi sổ hoặc đã đảo.");
            if (input.TaxDate < invoice.PostingDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày tính thuế không được trước ngày hạch toán hóa đơn {invoice.PostingDate.Vn()}.");
            invoiceAmount = invoice.Lines.Sum(l => l.FunctionalAmount + l.VatAmount);
            taxed = (await (from e in db.WithholdingTaxEntries join v in db.Vouchers on e.VoucherId equals v.Id where e.InvoiceId == invoiceId && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed select e.ContractAmount).ToListAsync()).Sum();
            var left = invoiceAmount.Value - taxed.Value;
            if (left <= 0) throw new DomainException(ErrorCodes.DuplicateSource, $"Hóa đơn {invoice.Number} đã tính thuế nhà thầu hết số tiền.");
            amount = input.Amount ?? left;
            if (amount > left) throw new DomainException(ErrorCodes.ValidationFailed, $"Hóa đơn {invoice.Number} chỉ còn {left.Vn()} chưa tính thuế nhà thầu.");
            if (invoice.Currency is { } c && c != functional && invoice.ExchangeRate is { } r)
            {
                (currency, rate) = (c, r);
                foreign = amount == invoiceAmount ? invoice.Lines.Sum(l => l.Amount) : MoneyMath.Round(amount / r, 2);
            }
        }
        else if (input.Currency is { Length: > 0 } c && !string.Equals(c, functional, StringComparison.OrdinalIgnoreCase))
        {
            if (input.ForeignAmount is not > 0 || input.ExchangeRate is not > 0) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập số nguyên tệ và tỷ giá tính thuế.");
            if (!MoneyMath.HasAtMostDecimals(input.ForeignAmount.Value, MoneyMath.StorageScale) || !MoneyMath.HasAtMostDecimals(input.ExchangeRate.Value, MoneyMath.RateScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Số nguyên tệ hoặc tỷ giá có quá nhiều chữ số lẻ.");
            currency = c.ToUpperInvariant();
            if (!await db.Currencies.AnyAsync(x => x.Code == currency)) throw new DomainException(ErrorCodes.NotFound, $"Loại tiền {currency} chưa khai báo.");
            (foreign, rate) = (input.ForeignAmount, input.ExchangeRate);
            amount = MoneyMath.Convert(foreign.Value, rate.Value, decimals);
        }
        else amount = input.Amount ?? 0;
        if (amount <= 0 || !MoneyMath.HasAtMostDecimals(amount, decimals)) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập số tiền theo hợp đồng lớn hơn 0.");

        var tax = WithholdingCalculator.Compute(term.Method, amount, term.VatPercent, term.CitPercent, decimals);
        if (tax.VatTax + tax.CitTax <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số thuế nhà thầu tính ra bằng 0.");
        var text = TaxText.Optional(input.Description, 300) ?? $"Thuế nhà thầu hợp đồng {term.ContractNo}{(invoice is null ? "" : $", hóa đơn {invoice.InvoiceSeries}/{invoice.InvoiceNo}")}";
        var lines = new List<VoucherLineInput>();
        void Add(Guid account, Side side, decimal value, string what, Guid? center = null) { if (value != 0) lines.Add(new(account, side, value, Description: $"{what}, {text}", CostCenterId: center)); }
        var deductible = term.VatDeductible ? tax.VatTax : 0;
        if (term.Method == WithholdingMethod.Net)
        {
            Add(term.ExpenseAccountId, Side.Debit, tax.CitTax + tax.VatTax - deductible, "Thuế nhà thầu nộp thay", term.CostCenterId);
            if (deductible > 0) Add(await TaxAccrual.RoleAsync(db, ctx.CompanyId, VatOffsetService.InputRole, "thuế GTGT đầu vào được khấu trừ"), Side.Debit, deductible, "Thuế GTGT nhà thầu được khấu trừ");
        }
        else
        {
            await AddWithheldAsync(ctx, term, invoice, tax.VatTax + tax.CitTax, currency == functional ? null : currency, rate, decimals, text, lines);
            if (deductible > 0)
            {
                // Hóa đơn đã đưa cả giá gồm thuế vào chi phí; phần GTGT được khấu trừ chuyển sang thuế đầu vào.
                Add(await TaxAccrual.RoleAsync(db, ctx.CompanyId, VatOffsetService.InputRole, "thuế GTGT đầu vào được khấu trừ"), Side.Debit, deductible, "Thuế GTGT nhà thầu được khấu trừ");
                Add(term.ExpenseAccountId, Side.Credit, deductible, "Chuyển thuế GTGT nhà thầu ra khỏi chi phí", term.CostCenterId);
            }
        }
        if (tax.VatTax > 0) Add(await TaxAccrual.RoleAsync(db, ctx.CompanyId, VatRole, "thuế GTGT nhà thầu phải nộp"), Side.Credit, tax.VatTax, "Thuế GTGT nhà thầu phải nộp");
        if (tax.CitTax > 0) Add(await TaxAccrual.RoleAsync(db, ctx.CompanyId, CitRole, "thuế TNDN nhà thầu phải nộp"), Side.Credit, tax.CitTax, "Thuế TNDN nhà thầu phải nộp");
        var seen = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { term.Id, input.TaxDate, input.InvoiceId, amount, currency, foreign, rate, lines })))[..32];
        return new(term, tax, amount, currency, foreign, rate, invoiceAmount, taxed, text, lines, seen);
    }

    /// <summary>Phương pháp GROSS: ghi Nợ phải trả nhà thầu phần thuế giữ lại. Có hóa đơn thì trừ thẳng vào khoản nợ của hóa đơn đó (hóa đơn ngoại tệ trừ cả nguyên tệ, chênh giá trị ghi sổ vào chênh lệch tỷ giá đã thực hiện).</summary>
    private async Task AddWithheldAsync(SessionContext ctx, WithholdingTaxTerm term, CommercialInvoice? invoice, decimal withheld, string? currency, decimal? rate, int decimals, string text, List<VoucherLineInput> lines)
    {
        var payable = await TaxAccrual.RoleAsync(db, ctx.CompanyId, "AP_TRADE", "phải trả người bán");
        var what = $"Khấu trừ thuế nhà thầu, {text}";
        decimal? foreignPart = currency is null ? null : MoneyMath.Round(withheld / rate!.Value, 2);
        if (invoice is null)
        {
            // Chưa có hóa đơn: phần giữ lại là khoản trả trước, đối trừ khi hóa đơn về.
            lines.Add(new(payable, Side.Debit, withheld, term.PartnerId, currency, foreignPart, currency is null ? null : FxSettlementMath.ExactRate(foreignPart!.Value, withheld, decimals), what));
            return;
        }
        var settlement = new SettlementService(db, audit, clock);
        var debts = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == invoice.VoucherId && l.PartnerId == invoice.PartnerId && l.Side == Side.Credit && l.AccountId == payable orderby l.LineNo select l).ToListAsync();
        foreach (var debt in debts.Where(d => currency is null ? d.ForeignCurrency is null : d.ForeignCurrency == currency))
        {
            var (openForeign, open) = await settlement.OpenBothAsync(debt);
            if (currency is null)
            {
                if (open < withheld) continue;
                lines.Add(new(payable, Side.Debit, withheld, term.PartnerId, Description: what, SettleJournalLineId: debt.Id));
                return;
            }
            if (foreignPart > openForeign) continue;
            var book = FxSettlementMath.BookValue(openForeign, open, foreignPart!.Value, decimals);
            lines.Add(new(payable, Side.Debit, book, term.PartnerId, currency, foreignPart, FxSettlementMath.ExactRate(foreignPart.Value, book, decimals), what, SettleJournalLineId: debt.Id));
            if (book != withheld)
                lines.Add(new(await TaxAccrual.RoleAsync(db, ctx.CompanyId, book > withheld ? FxPaymentService.GainRole : FxPaymentService.LossRole, "chênh lệch tỷ giá đã thực hiện"), book > withheld ? Side.Credit : Side.Debit, Math.Abs(book - withheld), Description: $"Chênh lệch tỷ giá, {text}"));
            return;
        }
        throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Hóa đơn {invoice.Number} không còn đủ nợ để giữ lại {withheld.Vn()} tiền thuế (đã trả nhà thầu). Tính theo số tiền thanh toán, hoặc dùng cách doanh nghiệp nộp thay.");
    }

    /// <summary>Engine gọi trước mọi bước chuyển trạng thái: hóa đơn nguồn đã đảo thì chứng từ thuế không còn cơ sở.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        var broken = await (from e in db.WithholdingTaxEntries join i in db.CommercialInvoices on e.InvoiceId equals (Guid?)i.Id where e.VoucherId == v.Id && i.Status != InvoiceStatus.Posted select i.Number).FirstOrDefaultAsync();
        if (broken is not null) errors.Add(new(ErrorCodes.InvalidStateTransition, $"Hóa đơn {broken} đã đảo nên số thuế nhà thầu này không còn cơ sở; hủy chứng từ này."));
    }

    /// <summary>Hóa đơn đã tính thuế nhà thầu thì phải bỏ lần tính trước khi đảo hóa đơn.</summary>
    internal static async Task CheckInvoiceAsync(HakDbContext db, Voucher original)
    {
        var numbers = await (from e in db.WithholdingTaxEntries join i in db.CommercialInvoices on e.InvoiceId equals (Guid?)i.Id join v in db.Vouchers on e.VoucherId equals v.Id
                             where i.VoucherId == original.Id && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed select v.Number).ToListAsync();
        if (numbers.Count > 0) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn này đã tính thuế nhà thầu ở chứng từ {string.Join(", ", numbers)}; hủy nháp hoặc đảo chứng từ đó trước.");
    }

    // ------------------------------------------------------------------ bảng kê 01/NTNN

    public async Task<WithholdingListing> ListingAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var rows = await (from e in db.WithholdingTaxEntries.AsNoTracking() join t in db.WithholdingTaxTerms on e.TermId equals t.Id join p in db.BusinessPartners on e.PartnerId equals p.Id join v in db.Vouchers on e.VoucherId equals v.Id
                          join i in db.CommercialInvoices on e.InvoiceId equals (Guid?)i.Id into ins from i in ins.DefaultIfEmpty() where e.CompanyId == ctx.CompanyId && v.PostingDate <= to
                          select new { E = e, T = t, Partner = p.Code + " " + p.Name, p.TaxCode, V = v, Invoice = i == null ? null : i.Number }).ToListAsync();
        var ids = rows.Select(r => (Guid?)r.V.Id).ToList();
        var reversals = await db.Vouchers.AsNoTracking().Where(v => ids.Contains(v.ReversesVoucherId) && v.Status == VoucherStatus.Posted).ToDictionaryAsync(v => v.ReversesVoucherId!.Value);
        var result = new List<WithholdingRow>();
        foreach (var r in rows.Where(r => r.V.Status is VoucherStatus.Posted or VoucherStatus.Reversed))
        {
            WithholdingRow Row(Voucher v, int sign) => new(r.E.Id, v.PostingDate, r.Partner, r.TaxCode, r.T.ContractNo, r.T.ContractDate, r.T.Description, r.E.Method.ToString(), r.Invoice, r.E.Currency, sign * r.E.ForeignAmount, sign * r.E.ContractAmount,
                sign * r.E.VatRevenue, r.E.VatPercent, sign * r.E.VatTax, sign * r.E.CitRevenue, r.E.CitPercent, sign * r.E.CitTax, v.Number, v.Id, sign < 0);
            if (r.V.PostingDate >= from) result.Add(Row(r.V, 1));
            if (reversals.TryGetValue(r.V.Id, out var back) && back.PostingDate >= from && back.PostingDate <= to) result.Add(Row(back, -1));
        }
        result = [.. result.OrderBy(r => r.PostingDate).ThenBy(r => r.VoucherNumber, StringComparer.Ordinal)];
        var (vat, cit) = (result.Sum(r => r.VatTax), result.Sum(r => r.CitTax));
        var ledger = await TaxAccrual.AmountAsync(db, ctx.CompanyId, from, to, VatRole, CitRole);
        var pending = rows.Where(r => r.V.Status is not (VoucherStatus.Posted or VoucherStatus.Reversed or VoucherStatus.Cancelled) && r.V.PostingDate >= from).Select(r => new WithholdingPending(r.V.Id, r.V.Number, r.V.Status.ToString(), r.Partner, r.E.VatTax + r.E.CitTax)).ToList();
        return new(from, to, result, vat, cit, vat + cit, ledger, TaxAccrual.Problem(ledger, vat + cit), pending);
    }

    public async Task<Guid> DeclareAsync(SessionContext ctx, DateOnly from, DateOnly to, string authority, DateOnly? dueDate, DateOnly date, string reference)
        => await obligations.DeclareAsync(ctx, new("Nhà thầu", authority, from, to, "01/NTNN", DueDate: dueDate), (await ListingAsync(ctx, from, to)).Total, date, reference);

    // ------------------------------------------------------------------ bảng kê 06/TNCN

    /// <summary>
    /// Thuế TNCN đã khấu trừ của cổ đông cá nhân, lấy từ chứng từ cổ tức đã ghi sổ có dòng thuế phải nộp. Chứng từ ghi nhận cổ tức thì liệt kê mọi cá nhân của phương án; chứng từ chi trả thì đúng người được chi.
    /// Chứng từ bị đảo hiện dòng số âm ở kỳ của ngày đảo.
    /// </summary>
    public async Task<InvestmentPitListing> InvestmentPitAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var accounts = await TaxAccrual.AccountsAsync(db, ctx.CompanyId, DividendRole);
        // Chứng từ gốc của phân hệ vốn và bút toán đảo của nó, có dòng tài khoản thuế.
        var vouchers = await (from v in db.Vouchers.AsNoTracking() join o in db.Vouchers.AsNoTracking() on v.ReversesVoucherId equals (Guid?)o.Id into os from o in os.DefaultIfEmpty()
                              where v.CompanyId == ctx.CompanyId && v.PostingDate >= @from && v.PostingDate <= to && (v.Status == VoucherStatus.Posted || v.Status == VoucherStatus.Reversed)
                                    && (v.SourceSystem == EquityService.Source || o != null && o.SourceSystem == EquityService.Source) && v.Lines.Any(l => accounts.Contains(l.AccountId))
                              select new { v.Id, v.Number, v.PostingDate, SourceId = o == null ? v.SourceId : o.SourceId, Reversal = o != null, Tax = v.Lines.Where(l => accounts.Contains(l.AccountId)).Select(l => new { l.Side, l.Amount }).ToList() }).ToListAsync();
        var parsed = vouchers.Select(v => (Voucher: v, Parts: (SourceKeys.Base(v.SourceId) ?? "").Split(':'))).Where(x => x.Parts.Length >= 3 && x.Parts[0] == "dividend" && Guid.TryParse(x.Parts[1], out _)).ToList();
        var wanted = parsed.Select(x => Guid.Parse(x.Parts[1])).Distinct().ToList();
        var resolutions = await db.DividendResolutions.AsNoTracking().Include(d => d.Lines).Where(d => d.CompanyId == ctx.CompanyId && wanted.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
        var holders = await (from s in db.Shareholders join p in db.BusinessPartners on s.PartnerId equals p.Id where s.CompanyId == ctx.CompanyId select new { s.Id, Partner = p.Code + " " + p.Name, p.TaxCode }).AsNoTracking().ToDictionaryAsync(x => x.Id);
        var rows = new List<InvestmentPitRow>();
        foreach (var (v, parts) in parsed)
        {
            if (!resolutions.TryGetValue(Guid.Parse(parts[1]), out var d)) continue;
            var sign = v.Reversal ? -1 : 1;
            var paid = v.Tax.Sum(l => -(int)l.Side * l.Amount) * sign;   // thuế trên chứng từ, dương khi là khấu trừ
            var only = parts[2] == "pay" && parts.Length > 3 && Guid.TryParse(parts[3], out var shareholder) ? shareholder : (Guid?)null;
            foreach (var l in d.Lines.Where(l => l.PitWithheld > 0 && (only is null || l.ShareholderId == only)))
            {
                // Chi một phần thì thuế trên chứng từ nhỏ hơn thuế cả khoản: thu nhập tính theo cùng tỷ lệ.
                var tax = only is null ? l.PitWithheld : paid;
                var income = tax == l.PitWithheld ? l.Gross : MoneyMath.Round(l.Gross * tax / l.PitWithheld, 0);
                rows.Add(new(v.PostingDate, holders[l.ShareholderId].Partner, holders[l.ShareholderId].TaxCode, d.Number, sign * income, sign * tax, v.Number, v.Id, v.Reversal));
            }
        }
        rows = [.. rows.OrderBy(r => r.PostingDate).ThenBy(r => r.VoucherNumber, StringComparer.Ordinal).ThenBy(r => r.Partner, StringComparer.Ordinal)];
        var total = rows.Sum(r => r.Tax);
        var ledger = await TaxAccrual.AmountAsync(db, ctx.CompanyId, from, to, DividendRole);
        return new(from, to, rows, rows.GroupBy(r => r.Partner).Count(g => g.Sum(r => r.Tax) != 0), rows.Sum(r => r.Income), total, ledger, TaxAccrual.Problem(ledger, total));
    }

    public async Task<Guid> DeclareInvestmentPitAsync(SessionContext ctx, DateOnly from, DateOnly to, string authority, DateOnly? dueDate, DateOnly date, string reference)
        => await obligations.DeclareAsync(ctx, new("TNCN", authority, from, to, "06/TNCN", DueDate: dueDate), (await InvestmentPitAsync(ctx, from, to)).Tax, date, reference);
}
