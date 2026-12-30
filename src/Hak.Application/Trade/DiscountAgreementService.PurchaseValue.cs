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

    /// <summary>
    /// Thay đổi giá trị của một dòng phiếu nhập (âm là giảm) và phần thuộc hàng còn tồn. <c>Issued</c>: phần của hàng đã xuất theo nơi nhận hàng (anh duyệt 30/12/2026);
    /// bảng kê lập trước ngày đó không có, cả phần đã xuất vào tài khoản chiết khấu như cũ.
    /// </summary>
    private sealed record ReceiptRevaluation(Guid ReceiptId, int LineNo, decimal Change, decimal InStock, IReadOnlyList<IssuedTo>? Issued = null);

    /// <summary>Phần của hàng đã xuất vào một tài khoản (dở dang của lệnh, chi phí sửa chữa, hoặc tài khoản chiết khấu khi hàng đã bán).</summary>
    private sealed record IssuedTo(Guid AccountId, decimal Amount);

    /// <summary>
    /// Phần đã xuất của một dòng phiếu nhập theo nơi nhận hàng. Hàng đã bán (giá vốn), đã trả nhà cung cấp, lệnh đã chốt giá thành: vào tài khoản chiết khấu như trước;
    /// lệnh sản xuất còn chạy vào dở dang của lệnh, sửa chữa vào chi phí của phiếu.
    /// </summary>
    private static async Task<(Func<Hak.Domain.Inventory.StockMovement, Guid?> AccountOf, IReadOnlyList<StockService.IssuedShare> Parts)> IssuedToAsync(HakDbContext database, StockService stock,
        Guid companyId, StockService.PriceDifferenceSplit split, DateOnly date, Guid discountAccount)
    {
        var cogs = await database.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "COGS").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var dp = await (from c in database.Companies join x in database.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();
        var (accountOf, parts) = await stock.IssuedSharesAsync(companyId, split, date, cogs ?? discountAccount, dp);
        Guid Map(Guid account) => account == cogs ? discountAccount : account;
        return (m => accountOf(m) is { } a ? Map(a) : discountAccount, parts.Select(p => p with { AccountId = Map(p.AccountId), PartnerId = p.AccountId == cogs ? null : p.PartnerId }).ToList());
    }

    /// <param name="total">Tổng thay đổi giá trị; phần không chia được cho dòng nào (làm tròn) theo tài khoản giảm giá vốn.</param>
    /// <param name="accrued">Số đã trích trước vào tài khoản giảm giá vốn, trừ ra để không ghi giảm hai lần.</param>
    private async Task<(List<VoucherLineInput> Lines, List<ReceiptRevaluation> Values)> PurchaseValueLinesAsync(Guid companyId, IReadOnlyList<(CommercialInvoice Invoice, int LineNo, decimal Change)> sources,
        decimal total, decimal accrued, DateOnly date, Guid discountAccount, string description)
    {
        var values = new List<ReceiptRevaluation>();
        var changes = new Dictionary<(Guid Account, Guid? Partner), decimal> { [(discountAccount, null)] = accrued + total - sources.Sum(s => s.Change) };
        void Add(Guid account, decimal amount, Guid? partner = null) => changes[(account, partner)] = changes.GetValueOrDefault((account, partner)) + amount;
        foreach (var (invoice, lineNo, change) in sources.Where(s => s.Change != 0))
        {
            var line = invoice.Lines.Single(l => l.LineNo == lineNo);
            if (line.StockDocumentId is not { } receipt) { Add(line.AccountId!.Value, change); continue; }
            var split = await invoices.Stock.PriceDifferenceSplitAsync(companyId, receipt, line.StockLineNo!.Value, change, date);
            var inventory = await (from l in db.StockDocumentLines join i in db.Items on l.ItemId equals i.Id where l.DocumentId == receipt && l.LineNo == line.StockLineNo select i.InventoryAccountId).SingleAsync()
                            ?? throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư chưa có tài khoản tồn kho.");
            Add(inventory, split.InStockPart);
            var (_, parts) = await IssuedToAsync(db, invoices.Stock, companyId, split, date, discountAccount);
            foreach (var p in parts) Add(p.AccountId, p.Amount, p.PartnerId);
            values.Add(new(receipt, line.StockLineNo.Value, change, split.InStockPart, parts.Select(p => new IssuedTo(p.AccountId, p.Amount)).ToList()));
        }
        return (changes.Where(c => c.Value != 0).Select(c => new VoucherLineInput(c.Key.Account, c.Value > 0 ? Side.Debit : Side.Credit, Math.Abs(c.Value), c.Key.Partner, Description: description)).ToList(), values);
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

    private static bool Same(IEnumerable<IssuedTo> a, IEnumerable<IssuedTo> b)
    {
        static Dictionary<Guid, decimal> Sum(IEnumerable<IssuedTo> x) => x.GroupBy(p => p.AccountId).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        var (l, r) = (Sum(a), Sum(b));
        return l.Count == r.Count && l.All(kv => r.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    /// <summary>Hàng xuất thêm hoặc trả lại sau khi lập nháp làm tỷ lệ tồn / đã xuất đổi: chứng từ không còn đúng, phải lập lại.</summary>
    private static async Task CheckRevaluationsAsync(HakDbContext database, StockService stock, Voucher voucher, DiscountAgreementRun run, SettlementSnapshot snapshot, List<ValidationError> errors)
    {
        foreach (var v in snapshot.Revaluations ?? [])
        {
            var split = await stock.PriceDifferenceSplitAsync(voucher.CompanyId, v.ReceiptId, v.LineNo, v.Change, voucher.PostingDate);
            if (split.InStockPart != v.InStock)
            {
                errors.Add(new(ErrorCodes.ConcurrencyConflict, "Lượng hàng còn tồn đã đổi sau khi lập quyết toán nên phần giảm tồn kho và giảm giá vốn không còn đúng: hủy lần quyết toán này rồi lập lại."));
                return;
            }
            if (v.Issued is null) continue;
            var (_, parts) = await IssuedToAsync(database, stock, voucher.CompanyId, split, voucher.PostingDate, run.RecognitionAccountId ?? Guid.Empty);
            if (!Same(parts.Select(p => new IssuedTo(p.AccountId, p.Amount)), v.Issued))
            {
                errors.Add(new(ErrorCodes.ConcurrencyConflict, "Nơi nhận của hàng đã xuất đã đổi sau khi lập quyết toán (lệnh sản xuất đã hoàn thành, hoặc hàng đã xuất thêm): hủy lần quyết toán này rồi lập lại."));
                return;
            }
        }
    }

    private static async Task<(DiscountAgreementRun Run, SettlementSnapshot Snapshot)?> RevaluedRunAsync(HakDbContext database, Voucher voucher)
        => Guid.TryParse(voucher.SourceId, out var id) && await database.DiscountAgreementRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == voucher.CompanyId) is { } run
           && ReadSnapshot(run) is { Revaluations: not null } snapshot ? (run, snapshot) : null;

    /// <summary>Chứng từ quyết toán vừa ghi sổ: điều chỉnh giá trị các lô hàng còn tồn trong cùng giao dịch.</summary>
    internal static async Task OnSettlementPostedAsync(HakDbContext database, StockService stock, SessionContext ctx, Voucher voucher)
    {
        if (await RevaluedRunAsync(database, voucher) is not { } found) return;
        // Phần của hàng đã xuất: theo nơi nhận hàng đã chốt trong bảng kê (dở dang của lệnh, chi phí sửa chữa, tài khoản chiết khấu khi đã bán), như dòng bút toán của chứng từ quyết toán.
        // Bảng kê lập trước 30/12/2026 không có nơi nhận: cả phần đã xuất ở tài khoản chiết khấu mua được hưởng như cũ.
        var discount = await database.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "PURCHASE_TRADE_DISCOUNT").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        foreach (var v in found.Snapshot.Revaluations!)
        {
            if (v.Issued is null)
            {
                await stock.AdjustReceiptValueAsync(ctx, v.ReceiptId, v.LineNo, v.Change, voucher.PostingDate, found.Run.Id, $"Chiết khấu thương mại theo chứng từ {voucher.Number}", _ => discount);
                continue;
            }
            var split = await stock.PriceDifferenceSplitAsync(ctx.CompanyId, v.ReceiptId, v.LineNo, v.Change, voucher.PostingDate);
            var (accountOf, _) = await IssuedToAsync(database, stock, ctx.CompanyId, split, voucher.PostingDate, found.Run.RecognitionAccountId ?? discount ?? Guid.Empty);
            await stock.AdjustReceiptValueAsync(ctx, v.ReceiptId, v.LineNo, v.Change, voucher.PostingDate, found.Run.Id, $"Chiết khấu thương mại theo chứng từ {voucher.Number}", accountOf,
                v.Issued.GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount)));
        }
    }

    /// <summary>Đảo chứng từ quyết toán: gỡ phần còn trong kho; phần đã theo hàng xuất sau đó chuyển từ tồn kho sang giá vốn (cùng quy tắc với đảo hóa đơn mua).</summary>
    internal static async Task OnSettlementReversedAsync(HakDbContext database, AccountingEngine engine, StockService stock, SessionContext ctx, Voucher voucher, DateOnly date)
    {
        if (await RevaluedRunAsync(database, voucher) is not { } found) return;
        await stock.RequireNoLockedWipAsync(ctx.CompanyId, found.Run.Id, $"Chứng từ chiết khấu {voucher.Number}");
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
