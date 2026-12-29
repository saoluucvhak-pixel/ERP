using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Production;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Production;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Books;

public sealed record BookAccount(Guid AccountId, string Code, string Name);

public sealed record SalesBookRow(DateOnly PostingDate, DateOnly DocumentDate, string DocumentNumber, Guid VoucherId, string Description, string CounterAccounts, decimal? Quantity, decimal? UnitPrice, decimal? Amount, decimal? Deduction);
/// <summary>S35. Cost null khi chưa đủ căn cứ tính giá vốn (WhyNoCost nêu lý do). Doanh thu không gồm thuế GTGT. BdmtRows: số dòng tính theo BDMT, không theo đơn vị của vật tư. NoItemRevenue: doanh thu thuần trong kỳ của các dòng hóa đơn không gắn vật tư, dịch vụ nên không nằm ở sổ nào.</summary>
/// <param name="CostAdjustment">Phần của <paramref name="Cost"/> là điều chỉnh giá vốn ghi sau khi bán (chi phí mua phân bổ, chênh giá mua), theo ngày chứng từ điều chỉnh.</param>
public sealed record SalesBook(string ItemCode, string ItemName, string Unit, DateOnly From, DateOnly To, IReadOnlyList<SalesBookRow> Rows, decimal TotalQuantity, decimal TotalAmount, decimal TotalDeduction, decimal NetRevenue, decimal? Cost, decimal? GrossProfit, string? WhyNoCost, int BdmtRows, decimal NoItemRevenue, decimal CostAdjustment = 0);

public enum CostSplit { Auto = 0, Child = 1, Counter = 2 }
public sealed record CostBookSum(decimal Total, IReadOnlyList<decimal>? Amounts, decimal? Other);
public sealed record CostBookRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string CounterAccounts, decimal Total, IReadOnlyList<decimal?> Amounts, decimal? Other);
/// <summary>S36. Số dư dương là dư Nợ. Chia theo tài khoản đối ứng thì số dư và phần ghi Có không chia được theo cột (Amounts null).</summary>
public sealed record CostBook(BookAccount Account, DateOnly From, DateOnly To, CostSplit Split, IReadOnlyList<BookAccount> Columns, bool HasOther, CostBookSum Opening, IReadOnlyList<CostBookRow> Rows, CostBookSum TotalDebit, CostBookSum TotalCredit, CostBookSum Closing,
    IReadOnlyList<BookAccount> Choices, IReadOnlyList<string> Products);

/// <summary>Bốn số theo thứ tự cột của mẫu: vốn góp, thặng dư vốn, quyền chọn chuyển đổi trái phiếu, vốn khác.</summary>
public sealed record CapitalBookRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string CounterAccounts, IReadOnlyList<decimal> Decrease, IReadOnlyList<decimal> Increase, IReadOnlyList<decimal> Balance);
public sealed record CapitalBook(DateOnly From, DateOnly To, IReadOnlyList<BookAccount> Accounts, IReadOnlyList<decimal> Opening, IReadOnlyList<CapitalBookRow> Rows, IReadOnlyList<decimal> TotalDecrease, IReadOnlyList<decimal> TotalIncrease, IReadOnlyList<decimal> Closing);

public sealed record VatPayableRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, decimal Paid, decimal Payable);
/// <summary>S61. Số dư dương là còn phải nộp. Paid chỉ gồm phần trả bằng tiền; khoản giảm khác (miễn, bù trừ) là số âm ở cột phải nộp.</summary>
public sealed record VatPayableBook(DateOnly From, DateOnly To, IReadOnlyList<BookAccount> Accounts, decimal Opening, IReadOnlyList<VatPayableRow> Rows, decimal TotalPaid, decimal TotalPayable, decimal Closing);

/// <summary>Cách chia dở dang theo khoản mục khi in thẻ tính giá thành; sổ cái chỉ có tổng dở dang.</summary>
public enum WipSplit { None = 0, Material = 1, Ratio = 2 }
public sealed record CostCardLine(decimal Total, IReadOnlyList<decimal>? Amounts);
/// <summary>S37 của một lần tính giá thành còn hiệu lực.</summary>
public sealed record CostCard(Guid RunId, string ObjectCode, string ObjectName, string ItemCode, string ItemName, string Unit, DateOnly PeriodStart, DateOnly PeriodEnd, WipSplit Split, IReadOnlyList<string> Columns, CostCardLine Opening, CostCardLine Incurred, CostCardLine Output, CostCardLine Closing,
    decimal Quantity, decimal UnitCost, IReadOnlyList<string> Notes);

/// <summary>Sổ chi tiết theo Phụ lục III Thông tư 99/2025: S35, S36, S37, S51, S61. Chỉ đọc.</summary>
public sealed class DetailBookService(HakDbContext db)
{
    private static BookAccount Account(IReadOnlyDictionary<Guid, AccountLabel> labels, Guid id) => new(id, labels[id].Code, labels[id].Name);

    // ---------------------------------------------------------------- S35

    public async Task<SalesBook> SalesAsync(SessionContext ctx, Guid itemId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư, dịch vụ không tồn tại.");
        var raw = await (from l in db.CommercialInvoiceLines.AsNoTracking()
                         join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                         join r in db.Vouchers.AsNoTracking().Where(v => v.ReversesVoucherId != null && v.Status == VoucherStatus.Posted) on i.VoucherId equals r.ReversesVoucherId into rs
                         from r in rs.DefaultIfEmpty()
                         where i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.VoucherId != null && (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.Reversed) && l.ItemId == itemId
                               && i.PostingDate <= to && (i.PostingDate >= @from || (r != null && r.PostingDate >= @from && r.PostingDate <= to))
                         select new { Invoice = i, Line = l, ReversalId = (Guid?)r.Id, ReversedOn = (DateOnly?)r.PostingDate, ReversalNumber = (string?)r.Number }).ToListAsync();
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var voucherIds = raw.Select(x => x.Invoice.VoucherId!.Value).Distinct().ToList();
        var entries = (await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id where voucherIds.Contains(e.VoucherId) select new { e.VoucherId, l.Side, l.AccountId }).ToListAsync()).ToLookup(x => x.VoucherId);
        var costOf = await SalesReportService.CostLookupAsync(db, ctx.CompanyId, raw.Where(x => x.Line.StockDocumentId != null).Select(x => x.Line.StockDocumentId!.Value).Distinct().ToList());

        var rows = new List<SalesBookRow>();
        var (cost, uncosted, bdmt) = (0m, 0, 0);
        foreach (var x in raw)
        {
            var (i, l) = (x.Invoice, x.Line);
            var reduces = SalesReportService.Sign(i.Purpose) < 0;
            var side = reduces ? Side.Credit : Side.Debit;
            var counters = string.Join(", ", entries[i.VoucherId!.Value].Where(e => e.Side == side).Select(e => labels[e.AccountId].Code).Distinct().OrderBy(c => c, StringComparer.Ordinal));
            var (value, missing) = costOf(l.Id, l.StockDocumentId, l.StockLineNo, l.StockQuantity, i.Purpose);
            // Đơn giá ghi trên sổ là đơn giá thuần bằng tiền hạch toán, để số lượng nhân đơn giá ra thành tiền kể cả khi có chiết khấu trên hóa đơn hoặc hóa đơn ngoại tệ.
            decimal? quantity = i.Purpose == InvoicePurpose.Normal && l.BasisQuantity != 0 ? l.BasisQuantity : null;
            decimal? price = quantity is { } q ? (i.Currency is not null || l.AdvanceDifference is not null || l.DiscountAmount != 0 ? MoneyMath.Round(l.BookAmount / q, MoneyMath.StorageScale) : l.UnitPrice) : null;
            var text = $"{l.Description ?? i.Description}{(i.Purpose == InvoicePurpose.Return && l.BasisQuantity != 0 ? $" (trả lại {l.BasisQuantity.Vn()})" : "")}";
            void Add(DateOnly day, DateOnly documentDate, string number, Guid voucher, string description, int sign)
            {
                if (day < from || day > to) return;
                rows.Add(new SalesBookRow(day, documentDate, number, voucher, description, counters, sign * quantity, price, reduces ? null : sign * l.BookAmount, reduces ? sign * l.BookAmount : null));
                cost += sign * value;
                if (missing) uncosted++;
                if (l.Basis == PricingBasis.Bdmt && quantity is not null) bdmt++;
            }
            Add(i.PostingDate, i.InvoiceDate, i.InvoiceNo.Length > 0 ? i.InvoiceNo : i.Number, i.VoucherId!.Value, text, 1);
            if (x.ReversalId is { } rid && x.ReversedOn is { } on) Add(on, on, x.ReversalNumber!, rid, $"Đảo: {text}", -1);
        }
        rows = rows.OrderBy(r => r.PostingDate).ThenBy(r => r.DocumentNumber, StringComparer.Ordinal).ToList();
        var (amount, deduction) = (rows.Sum(r => r.Amount ?? 0), rows.Sum(r => r.Deduction ?? 0));
        var why = item.IsService ? "Dịch vụ không qua kho: giá vốn không theo dõi theo từng dịch vụ." : uncosted > 0 ? $"{uncosted} dòng chưa có giá vốn (chưa gắn phiếu xuất hoặc kho chưa tính giá cuối tháng)." : null;
        if (why is null && raw.Any(x => x.Invoice.Purpose == InvoicePurpose.Normal && x.Line.StockDocumentId is null)) why = "Có dòng bán không gắn phiếu xuất kho nên chưa biết giá vốn.";
        var net = amount - deduction;
        var loose = await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                           where i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && l.ItemId == null && i.PostingDate >= @from && i.PostingDate <= to
                           select new { i.Purpose, l.FunctionalAmount, l.AdvanceDifference }).ToListAsync();
        var adjustment = (await SalesReportService.CostAdjustmentsAsync(db, ctx.CompanyId, from, to, item.Id)).Sum(a => a.Amount);
        cost += adjustment;
        return new SalesBook(item.Code, item.Name, item.Unit, from, to, rows, rows.Sum(r => r.Quantity ?? 0), amount, deduction, net, why is null ? cost : null, why is null ? net - cost : null, why, bdmt, loose.Sum(x => SalesReportService.Sign(x.Purpose) * (x.FunctionalAmount + (x.AdvanceDifference ?? 0))),
            why is null ? adjustment : 0);
    }

    // ---------------------------------------------------------------- S36

    private const int CostSlots = 7;

    public async Task<CostBook> CostAsync(SessionContext ctx, Guid accountId, DateOnly from, DateOnly to, CostSplit split, IReadOnlyList<Guid> columns)
    {
        ctx.Require(Permissions.ReportView);
        await LedgerQueryService.BookYearAsync(db, ctx, from, to);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        if (!labels.ContainsKey(accountId)) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        var family = BookEntries.Family(labels, accountId);
        var balances = (await new LedgerQueryService(db).TrialBalanceAsync(ctx, from, to)).Rows.Where(r => family.Contains(r.AccountId)).ToList();
        if (split == CostSplit.Auto) split = family.Count > 1 && balances.Any(b => b.AccountId != accountId) ? CostSplit.Child : CostSplit.Counter;
        // Cột của một tài khoản chi tiết là tài khoản con trực tiếp chứa nó.
        Guid Child(Guid id) { while (id != accountId && labels[id].ParentId is { } p && p != accountId) id = p; return id; }

        var used = new Dictionary<Guid, decimal>();
        void Use(Guid id, decimal amount) => used[id] = used.GetValueOrDefault(id) + Math.Abs(amount);
        var debits = new List<(BookLine Line, string Counters, Dictionary<Guid, decimal> Parts)>();
        var credits = new List<(Guid Column, decimal Amount)>();
        foreach (var entry in await BookEntries.LoadAsync(db, ctx, from, to, family))
            foreach (var l in entry.Where(l => family.Contains(l.AccountId)))
            {
                if (l.Side == Side.Credit) { credits.Add((Child(l.AccountId), l.Amount)); if (split == CostSplit.Child) Use(Child(l.AccountId), 0); continue; }
                var parts = split == CostSplit.Child ? new Dictionary<Guid, decimal> { [Child(l.AccountId)] = l.Amount } : BookEntries.Counters(l, entry).ToDictionary(c => c.AccountId, c => c.Amount);
                foreach (var (id, amount) in parts) Use(id, amount);
                debits.Add((l, BookEntries.CounterText(l, entry, labels), parts));
            }
        if (split == CostSplit.Child) foreach (var b in balances) Use(Child(b.AccountId), 0);

        var hasOther = used.Count > CostSlots;
        var chosen = hasOther ? columns.Where(used.ContainsKey).Distinct().Take(CostSlots - 1).ToList() : [.. used.Keys];
        if (chosen.Count == 0) chosen = used.OrderByDescending(u => u.Value).ThenBy(u => labels[u.Key].Code, StringComparer.Ordinal).Take(CostSlots - 1).Select(u => u.Key).ToList();
        if (columns.Count == 0 || !hasOther) chosen = chosen.OrderBy(id => labels[id].Code, StringComparer.Ordinal).ToList();

        CostBookSum Sum(IEnumerable<(Guid Column, decimal Amount)> items)
        {
            var list = items.ToList();
            return new CostBookSum(list.Sum(x => x.Amount), chosen.Select(id => list.Where(x => x.Column == id).Sum(x => x.Amount)).ToList(), hasOther ? list.Where(x => !chosen.Contains(x.Column)).Sum(x => x.Amount) : null);
        }
        // Số dư và bên Có chỉ chia được theo tài khoản con; chia theo tài khoản đối ứng thì chỉ có tổng.
        CostBookSum ByAccount(IEnumerable<(Guid Column, decimal Amount)> items) => split == CostSplit.Child ? Sum(items) : new CostBookSum(items.Sum(x => x.Amount), null, null);
        var rows = debits.Select(d => new CostBookRow(d.Line.PostingDate, d.Line.DocumentDate, d.Line.Number, d.Line.VoucherId, d.Line.Description, d.Counters, d.Line.Amount,
            chosen.Select(id => d.Parts.TryGetValue(id, out var v) ? v : (decimal?)null).ToList(), hasOther && d.Parts.Where(p => !chosen.Contains(p.Key)).Sum(p => p.Value) is var rest and not 0 ? rest : null)).ToList();
        var products = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId && family.Contains(o.WipAccountId)).OrderBy(o => o.Code).Select(o => o.Code + " – " + o.Name).ToListAsync();
        return new CostBook(Account(labels, accountId), from, to, split, chosen.Select(id => Account(labels, id)).ToList(), hasOther,
            ByAccount(balances.Select(b => (Child(b.AccountId), b.OpeningDebit - b.OpeningCredit))), rows, Sum(debits.SelectMany(d => d.Parts.Select(p => (p.Key, p.Value)))) with { Total = debits.Sum(d => d.Line.Amount) }, ByAccount(credits),
            ByAccount(balances.Select(b => (Child(b.AccountId), b.ClosingDebit - b.ClosingCredit))), used.Keys.Select(id => Account(labels, id)).OrderBy(a => a.Code, StringComparer.Ordinal).ToList(), products);
    }

    // ---------------------------------------------------------------- S51

    public async Task<CapitalBook> CapitalAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        await LedgerQueryService.BookYearAsync(db, ctx, from, to);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var roots = labels.Where(l => l.Value.Code.StartsWith("411", StringComparison.Ordinal)).Select(l => l.Key).Concat(await BookEntries.RoleAsync(db, ctx.CompanyId, "CAPITAL_CONTRIBUTED")).ToArray();
        var family = BookEntries.Family(labels, roots);
        if (family.Count == 0) throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa có tài khoản 411 và chưa khai vai trò \"Vốn góp của chủ sở hữu\" (Thiết lập → Vai trò tài khoản).");
        // Danh mục tài khoản của cả hai chế độ: 4112 thặng dư vốn, 4113 quyền chọn chuyển đổi trái phiếu, 4118 vốn khác; còn lại là vốn góp.
        int Column(Guid id) => labels[id].Code is var c && c.StartsWith("4112", StringComparison.Ordinal) ? 1 : c.StartsWith("4113", StringComparison.Ordinal) ? 2 : c.StartsWith("4118", StringComparison.Ordinal) ? 3 : 0;
        decimal[] Of(IEnumerable<(Guid Id, decimal Amount)> items) { var r = new decimal[4]; foreach (var (id, a) in items) r[Column(id)] += a; return r; }

        var balances = (await new LedgerQueryService(db).TrialBalanceAsync(ctx, from, to)).Rows.Where(r => family.Contains(r.AccountId)).ToList();
        var opening = Of(balances.Select(b => (b.AccountId, b.OpeningCredit - b.OpeningDebit)));
        var running = opening.ToArray();
        var rows = new List<CapitalBookRow>();
        foreach (var entry in await BookEntries.LoadAsync(db, ctx, from, to, family))
            foreach (var l in entry.Where(l => family.Contains(l.AccountId)))
            {
                running[Column(l.AccountId)] -= l.Signed;
                rows.Add(new CapitalBookRow(l.PostingDate, l.DocumentDate, l.Number, l.VoucherId, l.Description, BookEntries.CounterText(l, entry, labels),
                    Of([(l.AccountId, l.Side == Side.Debit ? l.Amount : 0)]), Of([(l.AccountId, l.Side == Side.Credit ? l.Amount : 0)]), running.ToArray()));
            }
        decimal[] Total(Func<CapitalBookRow, IReadOnlyList<decimal>> pick) => Enumerable.Range(0, 4).Select(i => rows.Sum(r => pick(r)[i])).ToArray();
        return new CapitalBook(from, to, roots.Distinct().Where(r => labels[r].ParentId is not { } p || !family.Contains(p)).Select(r => Account(labels, r)).ToList(), opening, rows, Total(r => r.Decrease), Total(r => r.Increase),
            Of(balances.Select(b => (b.AccountId, b.ClosingCredit - b.ClosingDebit))));
    }

    // ---------------------------------------------------------------- S61

    public async Task<VatPayableBook> VatPayableAsync(SessionContext ctx, Guid? accountId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        await LedgerQueryService.BookYearAsync(db, ctx, from, to);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        if (accountId is { } picked && !labels.ContainsKey(picked)) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        Guid[] roots = accountId is { } a ? [a] : [.. await BookEntries.RoleAsync(db, ctx.CompanyId, "VAT_OUTPUT")];
        if (roots.Length == 0) throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa khai tài khoản thuế GTGT phải nộp (Thiết lập → Vai trò tài khoản). Chọn tài khoản rồi xem lại.");
        var family = BookEntries.Family(labels, roots);
        var money = (await db.Accounts.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.CashKind != CashKind.None).Select(x => x.Id).ToListAsync()).ToHashSet();
        var sales = BookEntries.Family(labels, [.. await BookEntries.RoleAsync(db, ctx.CompanyId, "SALES_REVENUE", "SALES_RETURNS", "SALES_DISCOUNT", "SALES_TRADE_DISCOUNT")]);
        var balances = (await new LedgerQueryService(db).TrialBalanceAsync(ctx, from, to)).Rows.Where(r => family.Contains(r.AccountId)).ToList();
        var rows = new List<VatPayableRow>();
        foreach (var entry in await BookEntries.LoadAsync(db, ctx, from, to, family))
        {
            // Nộp thuế là chi tiền ghi Nợ tài khoản thuế. Bán thu tiền ngay hoặc trả lại tiền hàng cũng có tiền và thuế trong một bút toán, nhưng có dòng doanh thu nên là số phải nộp.
            var trade = entry.Any(l => sales.Contains(l.AccountId));
            foreach (var l in entry.Where(l => family.Contains(l.AccountId)))
            {
                var pays = !trade && (l.Side == Side.Debit) != (l.ReversesVoucherId is not null);
                var paid = pays ? BookEntries.Counters(l, entry).Where(c => money.Contains(c.AccountId)).Sum(c => c.Amount) * (l.Side == Side.Debit ? 1 : -1) : 0;
                rows.Add(new VatPayableRow(l.PostingDate, l.DocumentDate, l.Number, l.VoucherId, l.Description, paid, paid - l.Signed));
            }
        }
        return new VatPayableBook(from, to, roots.Select(r => Account(labels, r)).ToList(), balances.Sum(b => b.OpeningCredit - b.OpeningDebit), rows, rows.Sum(r => r.Paid), rows.Sum(r => r.Payable), balances.Sum(b => b.ClosingCredit - b.ClosingDebit));
    }

    // ---------------------------------------------------------------- S37

    private const string Material = "Nguyên liệu, vật liệu", Wear = "Khấu hao tài sản cố định", Rest = "Chi phí khác", Idle = "Chi phí chung dưới công suất (không vào giá thành)";
    private const int CardSlots = 8;

    public async Task<CostCard> CostCardAsync(SessionContext ctx, Guid runId, WipSplit split)
    {
        ctx.Require(Permissions.ReportView);
        var run = await db.ProductionCostRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Lần tính giá thành không tồn tại.");
        if (run.Status != ProductionRunStatus.Active) throw new DomainException(ErrorCodes.ValidationFailed, "Lần tính giá thành này đã hủy. Chọn lần tính còn hiệu lực.");
        var obj = await db.CostObjects.AsNoTracking().FirstAsync(o => o.Id == run.CostObjectId);
        var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == obj.ItemId);
        var history = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CostObjectId == obj.Id && r.Status == ProductionRunStatus.Active && r.PeriodStart <= run.PeriodStart).OrderBy(r => r.PeriodStart).ToListAsync();
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, run.PeriodEnd);
        var notes = new List<string>();

        Dictionary<string, decimal>? carried = null;
        var carriedTotal = 0m;
        Dictionary<string, decimal> opening = [], incurred = [], output = [], closing = [];
        (decimal Total, bool Known) start = (0, false);
        foreach (var r in history)
        {
            var sources = r.ResultJson is null ? null : JsonSerializer.Deserialize<ProductionCostBasis>(r.ResultJson)?.Sources;
            if (sources is null)
            {
                (carried, carriedTotal) = (null, 0);
                if (r.Id == run.Id) throw new DomainException(ErrorCodes.ValidationFailed, "Lần tính này ghi trước khi phần mềm lưu nguồn chi phí nên không lập được thẻ theo khoản mục. Hủy và tính lại nếu cần thẻ.");
                continue;
            }
            incurred = await ByItemAsync(ctx.CompanyId, obj.WipAccountId, sources, labels);
            var total = sources.Where(s => s.Kind == CostSourceKind.Opening).Sum(s => s.Amount);
            var follows = carried is not null && carriedTotal == total;
            opening = total == 0 ? [] : follows ? carried! : split == WipSplit.Ratio ? Share(total, incurred) : new() { [Material] = total };
            start = (total, follows || total == 0);
            var available = opening.Concat(incurred).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
            closing = r.ClosingWip == 0 ? [] : split == WipSplit.Ratio ? Share(r.ClosingWip, available) : new() { [Material] = r.ClosingWip };
            output = available.Keys.Union(closing.Keys).ToDictionary(k => k, k => available.GetValueOrDefault(k) - closing.GetValueOrDefault(k));
            (carried, carriedTotal) = (closing, r.ClosingWip);
        }

        var splits = split != WipSplit.None || (start.Total == 0 && run.ClosingWip == 0);
        var names = incurred.Keys.Concat(splits ? opening.Keys.Concat(closing.Keys) : []).Append(Material).Distinct().OrderBy(k => k == Material ? 0 : k == Wear ? 2 : k == Rest ? 3 : k == Idle ? 4 : 1).ThenBy(k => k, StringComparer.Ordinal).ToList();
        var merged = names.Count > CardSlots ? names.Skip(CardSlots - 1).ToHashSet() : [];
        var columns = merged.Count > 0 ? [.. names.Take(CardSlots - 1), Rest] : names;
        CostCardLine Line(decimal total, Dictionary<string, decimal> parts, bool known)
            => new(total, known ? columns.Select((c, i) => merged.Count > 0 && i == columns.Count - 1 ? merged.Sum(m => parts.GetValueOrDefault(m)) : parts.GetValueOrDefault(c)).ToList() : null);

        if (!splits) notes.Add("Dở dang chưa chia theo khoản mục nên dòng 1, 3, 4 chỉ có tổng. Chọn cách chia dở dang để có đủ các cột.");
        else if (split == WipSplit.Material && (start.Total != 0 || run.ClosingWip != 0)) notes.Add("Dở dang tính hết vào nguyên liệu, vật liệu.");
        else if (split == WipSplit.Ratio && (start.Total != 0 || run.ClosingWip != 0)) notes.Add("Dở dang chia theo tỷ lệ chi phí từng khoản mục.");
        if (splits && !start.Known) notes.Add("Không có thẻ kỳ trước để lấy dở dang đầu kỳ theo khoản mục; dòng 1 chia theo cách đã chọn.");
        if (splits && output.Values.Any(v => v < 0)) notes.Add("Có khoản mục âm ở dòng giá thành: dở dang cuối kỳ lớn hơn chi phí của khoản mục đó. Chọn cách chia khác.");
        var spent = incurred.Values.Sum();
        if (start.Total + spent - run.ClosingWip != run.ActualCost) notes.Add("Tổng chi phí lưu trong lần tính không khớp giá thành đã ghi. Kiểm tra lần tính này trước khi in.");
        return new CostCard(run.Id, obj.Code, obj.Name, item.Code, item.Name, item.Unit, run.PeriodStart, run.PeriodEnd, split, columns, Line(start.Total, opening, splits), Line(spent, incurred, true),
            Line(run.ActualCost, output, splits), Line(run.ClosingWip, closing, splits), run.OutputQuantity, run.UnitCost, notes);
    }

    /// <summary>Chi phí phát sinh trong kỳ theo khoản mục. Chi phí chuyển từ 621, 622, 627 thì khoản mục là tài khoản nguồn.</summary>
    private async Task<Dictionary<string, decimal>> ByItemAsync(Guid companyId, Guid wip, IReadOnlyList<CostSourceRow> sources, IReadOnlyDictionary<Guid, AccountLabel> labels)
    {
        var vouchers = sources.Where(s => s.Kind == CostSourceKind.Transfer && s.VoucherId != null).Select(s => s.VoucherId!.Value).Distinct().ToList();
        var lines = (await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                            where l.CompanyId == companyId && vouchers.Contains(e.VoucherId) && l.AccountId != wip select new { e.VoucherId, Text = l.Description ?? e.Description, l.AccountId }).ToListAsync()).ToLookup(l => (l.VoucherId, l.Text), l => l.AccountId);
        string Item(CostSourceRow s)
        {
            if (s.Kind is CostSourceKind.Material or CostSourceKind.MaterialReturn) return Material;
            if (s.Kind == CostSourceKind.Depreciation) return Wear;
            if (s.Kind == CostSourceKind.IdleOverhead) return Idle;
            if (s.Kind != CostSourceKind.Transfer || lines[(s.VoucherId ?? Guid.Empty, s.Description)].Distinct().ToList() is not [var account]) return Rest;
            return labels[account].Code.StartsWith("621", StringComparison.Ordinal) ? Material : $"{labels[account].Code} {labels[account].Name}";
        }
        return sources.Where(s => s.Kind is not (CostSourceKind.Opening or CostSourceKind.Output)).GroupBy(Item).Select(g => (g.Key, Sum: g.Sum(s => s.Amount))).Where(x => x.Sum != 0).ToDictionary(x => x.Key, x => x.Sum);
    }

    /// <summary>Chia theo tỷ lệ các khoản mục dương; phần lẻ dồn vào khoản mục lớn nhất.</summary>
    private static Dictionary<string, decimal> Share(decimal total, Dictionary<string, decimal> weights)
    {
        var positive = weights.Where(w => w.Value > 0).OrderByDescending(w => w.Value).ThenBy(w => w.Key, StringComparer.Ordinal).ToList();
        var sum = positive.Sum(w => w.Value);
        if (sum == 0) return new() { [Material] = total };
        var dp = MoneyMath.HasAtMostDecimals(total, 0) ? 0 : 2;
        var result = positive.ToDictionary(w => w.Key, w => MoneyMath.Round(total * w.Value / sum, dp));
        result[positive[0].Key] += total - result.Values.Sum();
        return result;
    }
}
