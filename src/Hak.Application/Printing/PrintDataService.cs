using System.Text.Json;
using Hak.Application.Inventory;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Printing;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Printing;

/// <summary>Tiền thật vào (Inward) hoặc ra khỏi quỹ, tài khoản tiền; không phải tổng Nợ của bút toán. Amount theo đồng tiền hạch toán.</summary>
public sealed record PrintMoney(bool Inward, decimal Amount, string? Currency, string? CurrencyName, decimal? ForeignAmount, decimal? Rate);

/// <summary>Value null: chưa tính giá, hoặc người in không có quyền xem giá trị (xem <see cref="PrintData.ValuesHidden"/>).</summary>
public sealed record PrintStockLine(int LineNo, Guid ItemId, decimal Quantity, string? Description, string? OrderNumber, decimal? UnitPrice, decimal? Value);

/// <summary>Regime: chế độ của năm chứa ngày chứng từ, chỉ năm theo TT99 mới in ký hiệu mẫu. DebitAccounts, CreditAccounts: tài khoản ghi Nợ, ghi Có của phiếu kho đã ghi sổ. FunctionalCurrencyDecimals: số lẻ làm tròn của đồng tiền hạch toán (danh mục loại tiền), cho số phiếu in tự tính. Logo là ảnh của mẫu công ty có hiệu lực; Personal = khổ, cỡ chữ, màu, số liên có phần theo tùy chọn riêng của người in. Dữ liệu một bản in. FactsFrozen = false: thông tin danh mục lấy theo hiện nay vì chứng từ còn nháp, hoặc có trước khi phần mềm lưu bản chụp (Legacy).</summary>
public sealed record PrintData(string Type, Guid Id, PrintFacts Facts, bool FactsFrozen, bool Legacy, DateTime? CapturedAt, string FunctionalCurrency, string FunctionalCurrencyName,
    PrintMoney? Money, int? AttachedCount, IReadOnlyList<PrintStockLine>? StockLines, bool ValuesHidden, PrintLayout Layout, string LayoutName, string? Logo, bool Personal,
    string? Regime, IReadOnlyList<string> DebitAccounts, IReadOnlyList<string> CreditAccounts, int FunctionalCurrencyDecimals);

public sealed class PrintDataService(HakDbContext db, PrintTemplateService templates, StockService stock)
{
    public async Task<PrintData> GetAsync(SessionContext ctx, string type, Guid id) => type switch
    {
        PrintDocumentTypes.Voucher => await VoucherAsync(ctx, id),
        PrintDocumentTypes.Stock => await StockAsync(ctx, id),
        PrintDocumentTypes.Payment => await PaymentAsync(ctx, id),
        _ => throw new DomainException(ErrorCodes.NotFound, "Loại chứng từ in không có."),
    };

    private async Task<PrintData> VoucherAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.VoucherView);
        var v = await db.Vouchers.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Chứng từ không tồn tại.");
        var posted = v.Status is VoucherStatus.Posted or VoucherStatus.Reversed;
        var (facts, frozen) = await FactsAsync(ctx, PrintDocumentTypes.Voucher, v.Id, v.PostingDate, KeysOf(v));
        var money = await MoneyAsync(v, facts);
        var kind = v.VoucherType is VoucherTypes.CashReceipt or VoucherTypes.CashPayment or VoucherTypes.BankReceipt or VoucherTypes.BankPayment ? PrintCatalog.Cash : PrintCatalog.Voucher;
        return await BuildAsync(ctx, PrintDocumentTypes.Voucher, v.Id, facts, frozen, posted, kind, v.VoucherDate, money, v.AttachedCount, null, false);
    }

    private async Task<PrintData> StockAsync(SessionContext ctx, Guid id)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
        var d = await db.StockDocuments.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
        var posted = d.Status is StockDocumentStatus.Posted or StockDocumentStatus.Reversed;
        var showValues = ctx.Permissions.Contains(Permissions.VoucherView);
        List<PrintStockLine> lines;
        if (d.Lines.Count > 0)
        {
            var orderIds = d.Lines.Where(l => l.OrderId is not null).Select(l => l.OrderId!.Value).Distinct().ToList();
            var orders = await db.TradeOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number);
            var costed = posted && showValues ? (await stock.DocumentValuesAsync(ctx, d.Id)).ToDictionary(x => x.LineNo, x => x.Value) : [];
            lines = d.Lines.OrderBy(l => l.LineNo).Select(l => Line(l.LineNo, l.ItemId, l.Quantity, l.Description, l.OrderId is { } o ? orders.GetValueOrDefault(o) : null,
                showValues ? costed.GetValueOrDefault(l.LineNo) ?? l.Amount : null)).ToList();
        }
        else
        {
            // Phiếu đảo không có dòng riêng: nội dung là các biến động kho ngược chiều, in số lượng âm để thấy rõ là phiếu đảo.
            var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.DocumentId == d.Id && m.WarehouseId == d.WarehouseId).OrderBy(m => m.LineNo).ToListAsync();
            var costed = showValues ? (await stock.DocumentValuesAsync(ctx, d.Id)).ToDictionary(x => x.LineNo, x => x.Value) : [];
            lines = moves.GroupBy(m => (m.LineNo, m.ItemId)).Select(g => Line(g.Key.LineNo, g.Key.ItemId, -Math.Abs(g.Sum(m => m.Quantity)), null, null, -costed.GetValueOrDefault(g.Key.LineNo))).ToList();
        }
        var (facts, frozen) = await FactsAsync(ctx, PrintDocumentTypes.Stock, d.Id, d.PostingDate,
            new PrintKeys([d.PartnerId], d.Lines.Select(l => l.CounterAccountId), lines.Select(l => (Guid?)l.ItemId), [d.WarehouseId, d.ToWarehouseId]));
        if (!showValues) facts = facts with { Accounts = [] };
        return await BuildAsync(ctx, PrintDocumentTypes.Stock, d.Id, facts, frozen, posted, PrintCatalog.Stock, d.DocumentDate, null, null, lines, !showValues,
            posted && showValues && (d.VoucherId ?? d.ReversalVoucherId) is { } voucher ? await AccountsOfAsync(ctx, voucher, d.PostingDate) : null);

        static PrintStockLine Line(int no, Guid item, decimal qty, string? text, string? order, decimal? value)
            => new(no, item, qty, text, order, value is { } v && qty != 0 ? Math.Round(v / qty, 2, MidpointRounding.AwayFromZero) : null, value);
    }

    private async Task<PrintData> PaymentAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.VoucherView);
        var p = await db.PaymentOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Lệnh chi không tồn tại.");
        var approved = p.ApprovedBy is not null;
        var (facts, frozen) = await FactsAsync(ctx, PrintDocumentTypes.Payment, p.Id, p.RequestedDate, new PrintKeys([p.PartnerId], [p.BankAccountId], PayerAccount: p.BankAccountId));
        return await BuildAsync(ctx, PrintDocumentTypes.Payment, p.Id, facts, frozen, approved, PrintCatalog.Payment, p.RequestedDate,
            p.Currency is { } code ? new PrintMoney(false, 0, code, await db.Currencies.Where(c => c.Code == code).Select(c => c.Name).FirstOrDefaultAsync() ?? code, p.Amount, null)
                : new PrintMoney(false, p.Amount, null, null, null, null), null, null, false);
    }

    /// <summary>Đầu trang và cách trình bày của các bảng số liệu, danh sách: pháp nhân hiện nay, mẫu đang áp dụng.</summary>
    public async Task<PrintData> TableAsync(SessionContext ctx)
    {
        var today = templates.Today;
        return await BuildAsync(ctx, PrintCatalog.Table, Guid.Empty, await PrintCapture.ReadAsync(db, ctx.CompanyId, today, new PrintKeys([], [])), null, false, PrintCatalog.Table, today, null, null, null, false);
    }

    /// <summary>Đầu trang, cách trình bày và chế độ của các biểu mẫu không có bản chụp riêng (tạm ứng, kiểm kê, kiểm nghiệm, bảng lương…); số liệu do màn gọi lấy từ phân hệ của nó.</summary>
    public async Task<PrintData> FormAsync(SessionContext ctx, string kind, DateOnly date)
    {
        PrintCatalog.Customizable(kind);
        return await BuildAsync(ctx, kind, Guid.Empty, await PrintCapture.ReadAsync(db, ctx.CompanyId, date, new PrintKeys([], [])), null, false, kind, date, null, null, null, false);
    }

    private async Task<(IReadOnlyList<string> Debit, IReadOnlyList<string> Credit)> AccountsOfAsync(SessionContext ctx, Guid voucherId, DateOnly date)
    {
        var used = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && db.JournalEntries.Any(e => e.Id == l.JournalEntryId && e.VoucherId == voucherId)).Select(l => new { l.AccountId, l.Side }).Distinct().ToListAsync();
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, date);
        IReadOnlyList<string> Of(Side side) => used.Where(u => u.Side == side).Select(u => labels[u.AccountId].Code).Order(StringComparer.Ordinal).ToList();
        return (Of(Side.Debit), Of(Side.Credit));
    }

    internal static PrintKeys KeysOf(Voucher v) => new(v.Lines.Select(l => l.PartnerId).Append(v.PartnerId), v.Lines.Select(l => (Guid?)l.AccountId).Append(v.MainAccountId));

    private async Task<PrintMoney?> MoneyAsync(Voucher v, PrintFacts facts)
    {
        // Các bút toán này đi qua tài khoản tiền nhưng không có tiền thật vào, ra.
        if (v.VoucherType is VoucherTypes.OpeningBalance or VoucherTypes.Closing or VoucherTypes.Revaluation or VoucherTypes.RegimeConversion) return null;
        var cash = v.Lines.Where(l => v.MainAccountId is { } main ? l.AccountId == main : facts.Accounts.GetValueOrDefault(l.AccountId)?.Cash == true).ToList();
        var net = cash.Sum(l => (int)l.Side * l.Amount);
        if (net == 0) return null;
        // Chỉ ghi nguyên tệ khi mọi dòng tiền cùng một loại tiền; không cộng hai loại tiền với nhau.
        var currency = cash.Select(l => l.ForeignCurrency).Distinct().Count() == 1 && cash.All(l => l.ForeignAmount is not null) ? cash[0].ForeignCurrency : null;
        if (currency is null) return new PrintMoney(net > 0, Math.Abs(net), null, null, null, null);
        var name = await db.Currencies.AsNoTracking().Where(c => c.Code == currency).Select(c => c.Name).FirstOrDefaultAsync();
        var rates = cash.Select(l => l.ExchangeRate).Distinct().ToList();
        return new PrintMoney(net > 0, Math.Abs(net), currency, name ?? currency, Math.Abs(cash.Sum(l => (int)l.Side * l.ForeignAmount!.Value)), rates.Count == 1 ? rates[0] : null);
    }

    private async Task<(PrintFacts Facts, DocumentPrintFacts? Frozen)> FactsAsync(SessionContext ctx, string type, Guid id, DateOnly date, PrintKeys keys)
    {
        var frozen = await db.DocumentPrintFacts.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.DocumentType == type && f.DocumentId == id);
        return (frozen is null ? await PrintCapture.ReadAsync(db, ctx.CompanyId, date, keys) : JsonSerializer.Deserialize<PrintFacts>(frozen.FactsJson, PrintCapture.Json)!, frozen);
    }

    private async Task<PrintData> BuildAsync(SessionContext ctx, string type, Guid id, PrintFacts facts, DocumentPrintFacts? frozen, bool final, string kind, DateOnly date,
        PrintMoney? money, int? attached, IReadOnlyList<PrintStockLine>? lines, bool hidden, (IReadOnlyList<string> Debit, IReadOnlyList<string> Credit)? accounts = null)
    {
        var currency = await (from c in db.Companies.AsNoTracking() join cur in db.Currencies on c.FunctionalCurrency equals cur.Code where c.Id == ctx.CompanyId select new { cur.Code, cur.Name, cur.DecimalPlaces }).FirstAsync();
        var (layout, name) = await templates.ActiveAsync(ctx.CompanyId, kind, date);
        var mine = await templates.PersonalAsync(ctx, kind);
        return new PrintData(type, id, facts, frozen is not null, frozen is null && final, frozen?.CapturedAt, currency.Code, currency.Name, money, attached, lines, hidden,
            mine.Over(layout), name, await templates.LogoDataAsync(ctx.CompanyId, layout.LogoId), !mine.IsEmpty,
            (await RegimeResolver.AtAsync(db, ctx.CompanyId, date)).Statements?.Family, accounts?.Debit ?? [], accounts?.Credit ?? [], currency.DecimalPlaces);
    }
}
