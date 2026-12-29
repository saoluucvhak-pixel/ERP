using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>
/// Chiết khấu thương mại mua hàng ghi bằng chứng từ: phần của hàng còn tồn giảm giá trị tồn kho, phần của hàng đã xuất giảm giá vốn, cùng cách chia với hóa đơn điều chỉnh.
/// Số chia chốt trong bảng kê của lần quyết toán, kiểm lại ở mọi bước duyệt và ghi sổ kho cùng lúc với sổ cái.
/// </summary>
public sealed partial class DiscountAgreementService
{
    public const string RepriceSource = "HAK.TRADEDISC.REPRICE";

    /// <summary>Thay đổi giá trị của một dòng phiếu nhập (âm là giảm) và phần thuộc hàng còn tồn.</summary>
    private sealed record ReceiptRevaluation(Guid ReceiptId, int LineNo, decimal Change, decimal InStock);

    /// <param name="total">Tổng thay đổi giá trị; phần không chia được cho dòng nào (làm tròn) theo tài khoản giảm giá vốn.</param>
    /// <param name="accrued">Số đã trích trước vào tài khoản giảm giá vốn, trừ ra để không ghi giảm hai lần.</param>
    private async Task<(List<VoucherLineInput> Lines, List<ReceiptRevaluation> Values)> PurchaseValueLinesAsync(Guid companyId, IReadOnlyList<(CommercialInvoice Invoice, int LineNo, decimal Change)> sources,
        decimal total, decimal accrued, DateOnly date, Guid discountAccount, string description)
    {
        var values = new List<ReceiptRevaluation>();
        var changes = new Dictionary<Guid, decimal> { [discountAccount] = accrued + total - sources.Sum(s => s.Change) };
        void Add(Guid account, decimal amount) => changes[account] = changes.GetValueOrDefault(account) + amount;
        foreach (var (invoice, lineNo, change) in sources.Where(s => s.Change != 0))
        {
            var line = invoice.Lines.Single(l => l.LineNo == lineNo);
            if (line.StockDocumentId is not { } receipt) { Add(line.AccountId!.Value, change); continue; }
            var split = await invoices.Stock.PriceDifferenceSplitAsync(companyId, receipt, line.StockLineNo!.Value, change, date);
            var inventory = await (from l in db.StockDocumentLines join i in db.Items on l.ItemId equals i.Id where l.DocumentId == receipt && l.LineNo == line.StockLineNo select i.InventoryAccountId).SingleAsync()
                            ?? throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư chưa có tài khoản tồn kho.");
            Add(inventory, split.InStockPart);
            Add(discountAccount, split.IssuedPart);
            values.Add(new(receipt, line.StockLineNo.Value, change, split.InStockPart));
        }
        return (changes.Where(c => c.Value != 0).Select(c => new VoucherLineInput(c.Key, c.Value > 0 ? Side.Debit : Side.Credit, Math.Abs(c.Value), Description: description)).ToList(), values);
    }

    /// <summary>Phần chiết khấu ước tính của hàng đã xuất đến hết một ngày; dòng không qua kho tính cả.</summary>
    private async Task<decimal> IssuedRebateAsync(Guid companyId, Plan plan, DateOnly asOf)
    {
        var dp = await FunctionalDpAsync(companyId);
        decimal issued = plan.Amount;
        foreach (var share in plan.Shares)
            foreach (var (lineNo, amount) in share.Lines)
            {
                var line = share.Invoice.Lines.Single(l => l.LineNo == lineNo);
                if (line.StockDocumentId is not { } receipt) continue;
                var value = MoneyMath.Convert(amount, share.Invoice.ExchangeRate ?? 1m, dp);
                var split = await invoices.Stock.PriceDifferenceSplitAsync(companyId, receipt, line.StockLineNo!.Value, value, asOf);
                var gone = split.ReceiptQuantity - split.QuantityInStock;
                var later = gone <= 0 ? 0 : Math.Min(gone, await invoices.Stock.IssuedAfterAsync(companyId, split.ReceiptMovementId, asOf));
                issued -= split.InStockPart + (later == 0 ? 0 : MoneyMath.Round(split.IssuedPart * later / gone, dp));
            }
        return issued;
    }

    /// <summary>Hàng xuất thêm hoặc trả lại sau khi lập nháp làm tỷ lệ tồn / đã xuất đổi: chứng từ không còn đúng, phải lập lại.</summary>
    private static async Task CheckRevaluationsAsync(StockService stock, Voucher voucher, SettlementSnapshot snapshot, List<ValidationError> errors)
    {
        foreach (var v in snapshot.Revaluations ?? [])
            if ((await stock.PriceDifferenceSplitAsync(voucher.CompanyId, v.ReceiptId, v.LineNo, v.Change, voucher.PostingDate)).InStockPart != v.InStock)
            {
                errors.Add(new(ErrorCodes.ConcurrencyConflict, "Lượng hàng còn tồn đã đổi sau khi lập quyết toán nên phần giảm tồn kho và giảm giá vốn không còn đúng: hủy lần quyết toán này rồi lập lại."));
                return;
            }
    }

    private static async Task<(DiscountAgreementRun Run, SettlementSnapshot Snapshot)?> RevaluedRunAsync(HakDbContext database, Voucher voucher)
        => Guid.TryParse(voucher.SourceId, out var id) && await database.DiscountAgreementRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == voucher.CompanyId) is { } run
           && ReadSnapshot(run) is { Revaluations: not null } snapshot ? (run, snapshot) : null;

    /// <summary>Chứng từ quyết toán vừa ghi sổ: điều chỉnh giá trị các lô hàng còn tồn trong cùng giao dịch.</summary>
    internal static async Task OnSettlementPostedAsync(HakDbContext database, StockService stock, SessionContext ctx, Voucher voucher)
    {
        if (await RevaluedRunAsync(database, voucher) is not { } found) return;
        // Phần của hàng đã xuất nằm ở tài khoản chiết khấu mua được hưởng (giảm giá vốn), như dòng bút toán của chứng từ quyết toán.
        var discount = await database.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "PURCHASE_TRADE_DISCOUNT").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        foreach (var v in found.Snapshot.Revaluations!)
            await stock.AdjustReceiptValueAsync(ctx, v.ReceiptId, v.LineNo, v.Change, voucher.PostingDate, found.Run.Id, $"Chiết khấu thương mại theo chứng từ {voucher.Number}", _ => discount);
    }

    /// <summary>Đảo chứng từ quyết toán: gỡ phần còn trong kho; phần đã theo hàng xuất sau đó chuyển từ tồn kho sang giá vốn (cùng quy tắc với đảo hóa đơn mua).</summary>
    internal static async Task OnSettlementReversedAsync(HakDbContext database, AccountingEngine engine, StockService stock, SessionContext ctx, Voucher voucher, DateOnly date)
    {
        if (await RevaluedRunAsync(database, voucher) is not { } found) return;
        var shifts = await stock.ReverseValueAdjustmentsAsync(ctx, found.Run.Id, date, $"Đảo chiết khấu thương mại {voucher.Number}");
        var items = shifts.Select(s => s.ItemId).ToList();
        var accounts = await database.Items.AsNoTracking().Where(i => items.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.InventoryAccountId!.Value);
        var text = $"Đảo {voucher.Number}: phần hàng đã xuất chuyển từ tồn kho sang giá vốn";
        var lines = new List<VoucherLineInput>();
        foreach (var g in shifts.GroupBy(s => accounts[s.ItemId]))
        {
            var amount = g.Sum(x => x.Amount);
            if (amount == 0) continue;
            lines.Add(new(g.Key, amount > 0 ? Side.Debit : Side.Credit, Math.Abs(amount), Description: text));
            lines.Add(new(found.Run.RecognitionAccountId!.Value, amount > 0 ? Side.Credit : Side.Debit, Math.Abs(amount), Description: text));
        }
        if (lines.Count > 0)
            await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.General, date, date, $"Tính lại giá vốn khi đảo chiết khấu {voucher.Number}", lines, SourceSystem: RepriceSource, SourceId: found.Run.Id.ToString()));
    }
}
