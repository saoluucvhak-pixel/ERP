using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Settlement;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Ledger;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>Phần nguyên tệ của một khoản ứng trước dùng cho hóa đơn.</summary>
public sealed record InvoiceAdvance(Guid LineId, decimal ForeignAmount);

public sealed record InvoiceAdvanceOption(Guid LineId, Guid VoucherId, string VoucherNumber, DateOnly PostingDate, string? Description, string Currency, decimal OpenForeign, decimal OpenAmount, decimal Suggested);

public sealed partial class InvoiceService
{
    private sealed record AppliedAdvance(JournalLine Line, decimal Foreign, decimal Book, decimal Rate);

    /// <summary>
    /// Receivable/payable lines of an invoice. Functional-currency invoice: one line for the total. Foreign-currency invoice:
    /// the goods part as a foreign open item (foreign amount = Σ line amounts, rate reproducing Σ functional amounts exactly)
    /// and VAT — computed in the functional currency — as a separate functional line. When <paramref name="settleVoucherId"/> is
    /// given (credit notes), each line settles the matching line of that voucher if it is still open enough and, for the
    /// foreign part, if its carrying amount equals the credit; otherwise the credit stays an unallocated open item.
    /// </summary>
    private async Task<List<VoucherLineInput>> PartnerLinesAsync(Guid companyId, CommercialInvoice inv, Guid account, Side side, string label,
        DateOnly? dueDate, Guid? settleVoucherId, decimal? partnerNetOverride = null, IReadOnlyList<AppliedAdvance>? advances = null)
    {
        if (partnerNetOverride is not null && inv.Currency is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Bù trừ chứng từ CKTM chưa hỗ trợ hóa đơn ngoại tệ.");
        var net = partnerNetOverride ?? inv.Lines.Sum(x => x.FunctionalAmount);
        var vat = inv.Lines.Sum(x => x.VatAmount);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId);
        var dp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
        var foreign = inv.Currency is { } cur && cur != company.FunctionalCurrency;
        var originals = settleVoucherId is null ? []
            : await (from jl in db.JournalLines join e in db.JournalEntries on jl.JournalEntryId equals e.Id
                     where e.VoucherId == settleVoucherId && jl.AccountId == account && jl.Side != side && jl.PartnerId == inv.PartnerId
                     orderby jl.LineNo select jl).AsNoTracking().ToListAsync();

        var result = new List<VoucherLineInput>();
        if (!foreign)
        {
            var target = originals.FirstOrDefault(o => o.ForeignCurrency is null);
            result.Add(new VoucherLineInput(account, side, net + vat, inv.PartnerId, Description: label, DueDate: dueDate,
                SettleJournalLineId: await SettleableAsync(target, net + vat, null, dp)));
            return result;
        }
        var foreignAmount = inv.Lines.Sum(x => x.Amount);
        if (advances is { Count: > 0 })
        {
            foreignAmount -= advances.Sum(a => a.Foreign);
            net = AfterAdvances(inv, foreignAmount, dp);
        }
        if (net > 0)
        {
            var rate = FxSettlementMath.ExactRate(foreignAmount, net, dp)
                       ?? throw new DomainException(ErrorCodes.ValidationFailed,
                           $"Không biểu diễn được {net} = {foreignAmount} {inv.Currency} × tỷ giá 6 chữ số thập phân; tách hóa đơn thành nhiều hóa đơn nhỏ hơn.");
            var target = originals.FirstOrDefault(o => o.ForeignCurrency == inv.Currency);
            result.Add(new VoucherLineInput(account, side, net, inv.PartnerId, inv.Currency, foreignAmount, rate, label, dueDate,
                await SettleableAsync(target, net, foreignAmount, dp)));
        }
        foreach (var a in advances ?? [])
            result.Add(new VoucherLineInput(account, side, a.Book, inv.PartnerId, inv.Currency, a.Foreign, a.Rate, $"{label} – phần đã ứng trước", null, a.Line.Id));
        if (vat > 0)
        {
            var target = originals.FirstOrDefault(o => o.ForeignCurrency is null);
            result.Add(new VoucherLineInput(account, side, vat, inv.PartnerId, Description: $"{label} – thuế GTGT", DueDate: dueDate,
                SettleJournalLineId: await SettleableAsync(target, vat, null, dp)));
        }
        return result;
    }

    /// <summary>Giá trị ghi sổ của phần nguyên tệ chưa ứng, theo tỷ giá hóa đơn.</summary>
    private static decimal AfterAdvances(CommercialInvoice inv, decimal foreign, int dp) => MoneyMath.Convert(foreign, inv.ExchangeRate ?? 1m, dp);

    /// <summary>Khoản ứng trước cùng loại tiền còn mở của đối tượng đến ngày ghi sổ hóa đơn, cũ nhất trước. Công nợ của hóa đơn khác (trả hàng, giảm giá chưa bù trừ) không phải ứng trước.</summary>
    private async Task<List<(JournalLine Line, string Voucher, Guid VoucherId, decimal Foreign, decimal Amount)>> OpenAdvancesAsync(CommercialInvoice inv)
    {
        var functional = await db.Companies.AsNoTracking().Where(c => c.Id == inv.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        if (inv.Purpose != InvoicePurpose.Normal || inv.Currency is not { } currency || currency == functional) return [];
        var role = inv.Kind == InvoiceKind.Sales ? "AR_TRADE" : "AP_TRADE";
        var side = inv.Kind == InvoiceKind.Sales ? Side.Credit : Side.Debit;
        var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == inv.CompanyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                           where l.CompanyId == inv.CompanyId && l.AccountId == account && l.PartnerId == inv.PartnerId && l.Side == side && l.ForeignCurrency == currency && l.ForeignAmount != null && l.PostingDate <= inv.PostingDate
                                 && e.VoucherType != VoucherTypes.SalesInvoice && e.VoucherType != VoucherTypes.PurchaseInvoice
                           orderby l.PostingDate, e.VoucherNumber, l.LineNo select new { Line = l, e.VoucherNumber, e.VoucherId }).ToListAsync();
        var settlement = new Settlement.SettlementService(db, audit, clock);
        var result = new List<(JournalLine, string, Guid, decimal, decimal)>();
        foreach (var x in lines)
        {
            var (foreign, amount) = await settlement.OpenBothAsync(x.Line);
            if (foreign > 0 && amount > 0) result.Add((x.Line, x.VoucherNumber, x.VoucherId, foreign, amount));
        }
        return result;
    }

    /// <summary>Các khoản ứng trước ngoại tệ người ghi sổ phải xét, kèm số đề nghị theo thứ tự cũ nhất trước.</summary>
    public async Task<IReadOnlyList<InvoiceAdvanceOption>> AdvancesAsync(SessionContext ctx, Guid invoiceId)
    {
        ctx.Require(Hak.Domain.Security.Permissions.VoucherView);
        var inv = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
        if (inv.Status != InvoiceStatus.Draft || inv.ReplacesInvoiceId is not null) return [];
        var open = await OpenAdvancesAsync(inv);
        var suggested = OldestFirst(inv, open).ToDictionary(a => a.LineId, a => a.ForeignAmount);
        return open.Select(o => new InvoiceAdvanceOption(o.Line.Id, o.VoucherId, o.Voucher, o.Line.PostingDate, o.Line.Description, inv.Currency!, o.Foreign, o.Amount, suggested.GetValueOrDefault(o.Line.Id))).ToList();
    }

    private static List<InvoiceAdvance> OldestFirst(CommercialInvoice inv, List<(JournalLine Line, string Voucher, Guid VoucherId, decimal Foreign, decimal Amount)> open)
    {
        var left = inv.Lines.Sum(l => l.Amount);
        var result = new List<InvoiceAdvance>();
        foreach (var o in open)
        {
            var take = Math.Min(left, o.Foreign);
            if (take <= 0) break;
            result.Add(new(o.Line.Id, take));
            left -= take;
        }
        return result;
    }

    /// <summary>
    /// Phần tiền hàng đã ứng trước ghi theo giá trị ghi sổ của khoản ứng, phần còn lại theo tỷ giá hóa đơn; chênh lệch so với số trên hóa đơn chia vào từng dòng (<see cref="CommercialInvoiceLine.AdvanceDifference"/>).
    /// Chưa chọn mà đối tượng còn khoản ứng trước thì từ chối kèm danh sách: phần mềm không tự đoán khoản ứng nào thuộc hóa đơn nào.
    /// </summary>
    private async Task<List<AppliedAdvance>> ApplyAdvancesAsync(CommercialInvoice inv, IReadOnlyList<InvoiceAdvance>? advances, bool oldestFirst)
    {
        foreach (var l in inv.Lines.Where(l => l.AdvanceDifference is not null)) l.AdvanceDifference = null;
        var open = await OpenAdvancesAsync(inv);
        if (advances is null)
        {
            if (open.Count == 0) return [];
            if (!oldestFirst)
                throw new DomainException(ErrorCodes.AdvanceChoice, $"{(inv.Kind == InvoiceKind.Sales ? "Khách hàng" : "Nhà cung cấp")} còn {open.Count} khoản ứng trước bằng {inv.Currency}. Chọn khoản thuộc hóa đơn này: phần đã ứng ghi theo tỷ giá ngày ứng.",
                    open.Select(o => new ValidationError(ErrorCodes.AdvanceChoice, $"{o.Voucher} ngày {o.Line.PostingDate.Vn()}: còn {o.Foreign.Vn(2)} {inv.Currency}, ghi sổ {o.Amount.Vn(0)}")).ToList());
            advances = OldestFirst(inv, open);
        }
        if (advances.Count == 0) return [];
        if (advances.Select(a => a.LineId).Distinct().Count() != advances.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Một khoản ứng trước chỉ chọn một lần.");
        var total = inv.Lines.Sum(l => l.Amount);
        if (advances.Sum(a => a.ForeignAmount) > total) throw new DomainException(ErrorCodes.ValidationFailed, $"Số ứng trước chọn vượt tiền hàng {total.Vn(2)} {inv.Currency} của hóa đơn.");
        var dp = await new Settlement.SettlementService(db, audit, clock).FunctionalDecimalsAsync(inv.CompanyId);
        var result = new List<AppliedAdvance>();
        foreach (var a in advances)
        {
            var o = open.FirstOrDefault(x => x.Line.Id == a.LineId);
            if (o.Line is null) throw new DomainException(ErrorCodes.SettlementMismatch, "Khoản ứng trước đã chọn không còn mở, khác loại tiền, khác đối tượng hoặc ghi sau ngày hóa đơn; tải lại danh sách.");
            if (a.ForeignAmount <= 0 || a.ForeignAmount > o.Foreign) throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"{o.Voucher}: số chọn phải lớn hơn 0 và không quá {o.Foreign.Vn(2)} {inv.Currency} còn mở.");
            var book = FxSettlementMath.BookValue(o.Foreign, o.Amount, a.ForeignAmount, dp);
            var rate = FxSettlementMath.ExactRate(a.ForeignAmount, book, dp)
                       ?? throw new DomainException(ErrorCodes.ValidationFailed, $"{o.Voucher}: không biểu diễn được {book.Vn(0)} = {a.ForeignAmount.Vn(2)} {inv.Currency} × tỷ giá 6 chữ số thập phân; chọn số nhỏ hơn.");
            result.Add(new(o.Line, a.ForeignAmount, book, rate));
        }
        var difference = result.Sum(a => a.Book) + AfterAdvances(inv, total - result.Sum(a => a.Foreign), dp) - inv.Lines.Sum(l => l.FunctionalAmount);
        if (difference == 0) return result;
        var lines = inv.Lines.OrderBy(l => l.LineNo).ToList();
        var parts = Production.ProductionCostService.Spread(difference, lines.Select(l => l.FunctionalAmount).ToList(), dp);
        foreach (var (l, i) in lines.Select((l, i) => (l, i))) l.AdvanceDifference = parts[i] == 0 ? null : parts[i];
        return result;
    }

    /// <summary>Khoản ứng trước mà hóa đơn bị thay thế đã dùng khi ghi sổ, giới hạn theo tiền hàng của hóa đơn mới.</summary>
    private async Task<List<InvoiceAdvance>> AppliedAdvancesAsync(CommercialInvoice replacement)
    {
        var voucher = await db.CommercialInvoices.AsNoTracking().Where(i => i.Id == replacement.ReplacesInvoiceId).Select(i => i.VoucherId).FirstAsync();
        var side = replacement.Kind == InvoiceKind.Sales ? Side.Debit : Side.Credit;
        var used = await db.SettlementAllocations.AsNoTracking().Where(a => a.CompanyId == replacement.CompanyId && a.VoidedAt == null && a.Origin == SettlementOrigins.Voucher && a.SourceVoucherId == voucher && a.ForeignAmount != null).OrderBy(a => a.Id).ToListAsync();
        var left = replacement.Lines.Sum(l => l.Amount);
        var result = new List<InvoiceAdvance>();
        foreach (var a in used)
        {
            var take = Math.Min(left, a.ForeignAmount!.Value);
            if (take <= 0) break;
            result.Add(new(side == Side.Debit ? a.CreditLineId : a.DebitLineId, take));
            left -= take;
        }
        return result;
    }

    private async Task<Guid?> SettleableAsync(JournalLine? target, decimal amount, decimal? foreignAmount, int dp)
    {
        if (target is null) return null;
        var allocs = await db.SettlementAllocations.AsNoTracking()
            .Where(a => (a.DebitLineId == target.Id || a.CreditLineId == target.Id) && a.VoidedAt == null)
            .Select(a => new { a.Amount, a.ForeignAmount }).ToListAsync();
        var openAmount = target.Amount - allocs.Sum(a => a.Amount);
        if (openAmount < amount) return null;
        if (foreignAmount is { } f)
        {
            var openForeign = (target.ForeignAmount ?? 0) - allocs.Sum(a => a.ForeignAmount ?? 0);
            if (openForeign < f || FxSettlementMath.BookValue(openForeign, openAmount, f, dp) != amount) return null;
        }
        return target.Id;
    }
}
