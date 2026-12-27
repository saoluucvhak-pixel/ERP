using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Forms;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Forms;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <param name="Date">Ngày chứng từ; trống thì lấy ngày cuối kỳ của bảng.</param>
/// <param name="VatIncluded">Số tiền trên bảng đã gồm thuế GTGT: tách thuế ra khỏi đơn giá.</param>
/// <param name="AccountId">Thu tiền bán hộ: tài khoản tiền hoặc phải thu nhận số tiền bán được.</param>
/// <param name="CustomerId">Đối tượng của tài khoản đó khi tài khoản theo dõi theo đối tượng.</param>
public sealed record ConsignmentInput(ConsignmentStep Step, DateOnly? Date = null, decimal? VatRate = null, bool VatIncluded = false, string? InvoiceSeries = null, string? InvoiceNo = null,
    DateOnly? InvoiceDate = null, DateOnly? DueDate = null, bool AwaitIssue = false, Guid? AccountId = null, Guid? CustomerId = null, string? Fingerprint = null);
public sealed record ConsignmentDocument(string Type, Guid Id, string Number, string Status);
/// <summary>Một việc hạch toán của bảng; <c>Document</c> là chứng từ hoặc hóa đơn còn hiệu lực.</summary>
public sealed record ConsignmentStepRow(ConsignmentStep Step, decimal? Amount, ConsignmentDocument? Document);
public sealed record ConsignmentLine(string AccountCode, string AccountName, string Side, decimal Amount, string Description);
public sealed record ConsignmentCostRow(string Code, string Name, string Unit, decimal OnHand, decimal OnHandValue, decimal Sold, decimal Cost, decimal Left);
public sealed record ConsignmentPreview(ConsignmentStep Step, DateOnly Date, decimal Net, decimal Vat, IReadOnlyList<ConsignmentLine> Lines, IReadOnlyList<ConsignmentCostRow> Goods,
    IReadOnlyList<string> Problems, IReadOnlyList<string> Notes, string Fingerprint);
public sealed record ConsignmentGoodsRow(Guid PartnerId, string PartnerCode, string PartnerName, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal Sent, decimal Returned, decimal Sold, decimal Quantity, decimal? Value);
/// <param name="LedgerBalance">Số dư sổ cái của tài khoản hàng gửi đi bán; khác tổng giá trị các dòng khi có bút toán ghi thẳng vào tài khoản đó.</param>
public sealed record ConsignmentGoods(string AccountCode, IReadOnlyList<ConsignmentGoodsRow> Rows, decimal LedgerBalance, decimal? Difference);

/// <summary>
/// Hạch toán bảng thanh toán hàng đại lý, ký gửi (01-BH) cho cả bên có hàng và bên nhận bán (chị chốt 27/12/2026): phần mềm chỉ lập bản NHÁP, người có quyền duyệt mới ghi sổ.
/// Gửi hàng đi là phiếu xuất kho đối ứng tài khoản hàng gửi đi bán (vai trò CONSIGNMENT_GOODS), đối tượng là đại lý; nhận lại là phiếu nhập kho cùng đối ứng. Doanh thu và hoa hồng đi bằng hóa đơn để thuế GTGT và công nợ theo đúng luồng hóa đơn.
/// </summary>
public sealed class ConsignmentService(HakDbContext db, AccountingEngine engine, InvoiceService invoices, AuditService audit, IClock clock)
{
    public const string Source = "HAK.CONSIGN";
    public const string FormNo = "01-BH";
    public const string GoodsRole = "CONSIGNMENT_GOODS", CommissionRole = "CONSIGNMENT_COMMISSION", IncomeRole = "CONSIGNMENT_INCOME";
    private static readonly ConsignmentStep[] OwnerSteps = [ConsignmentStep.Sale, ConsignmentStep.CostOfSale, ConsignmentStep.Commission], AgentSteps = [ConsignmentStep.Collection, ConsignmentStep.CommissionIncome];
    private static bool IsInvoice(ConsignmentStep s) => s is ConsignmentStep.Sale or ConsignmentStep.Commission or ConsignmentStep.CommissionIncome;

    private sealed record Sold(Guid? ItemId, string Name, string? Unit, decimal Quantity, decimal Amount);
    private sealed record Sheet(FormRecord Record, bool Owner, Guid Partner, DateOnly End, IReadOnlyList<Sold> Lines, decimal Amount, decimal Commission);
    private sealed record Built(DateOnly Date, InvoiceInput? Invoice, List<VoucherLineInput> Lines, List<ConsignmentCost> Costs, List<ConsignmentCostRow> Goods, decimal Net, decimal Vat, List<string> Problems, List<string> Notes, string Fingerprint);
    /// <summary>Hàng đang gửi ở một đại lý. <c>Uncosted</c>: còn phiếu xuất chưa tính giá bình quân tháng.</summary>
    private sealed record Pool(decimal Sent, decimal Returned, decimal Sold, decimal Quantity, decimal Value, bool Uncosted);

    public async Task<IReadOnlyList<ConsignmentStepRow>> StepsAsync(SessionContext ctx, Guid recordId)
    {
        ctx.Require(Permissions.InvoiceDocument);
        var s = await SheetAsync(ctx, recordId, null);
        var live = await LiveAsync(db, ctx.CompanyId, recordId);
        return (s.Owner ? OwnerSteps : AgentSteps).Select(k => new ConsignmentStepRow(k, k switch { ConsignmentStep.CostOfSale => null, ConsignmentStep.Commission or ConsignmentStep.CommissionIncome => s.Commission > 0 ? s.Commission : null, _ => s.Amount }, live.GetValueOrDefault(k))).ToList();
    }

    public async Task<ConsignmentPreview> PreviewAsync(SessionContext ctx, Guid recordId, ConsignmentInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        var s = await SheetAsync(ctx, recordId, null);
        await RequireFreeAsync(ctx, s, input.Step);
        var b = await BuildAsync(ctx, s, input);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, b.Date);
        return new(input.Step, b.Date, b.Net, b.Vat, b.Lines.Select(l => new ConsignmentLine(labels[l.AccountId].Code, labels[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount, l.Description ?? "")).ToList(), b.Goods, b.Problems, b.Notes, b.Fingerprint);
    }

    public async Task<ConsignmentDocument> GenerateAsync(SessionContext ctx, Guid recordId, long? rowVersion, ConsignmentInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (!IsInvoice(input.Step)) ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var s = await SheetAsync(ctx, recordId, rowVersion ?? 0);
            await RequireFreeAsync(ctx, s, input.Step);
            var b = await BuildAsync(ctx, s, input);
            if (b.Problems.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", b.Problems.Take(5)));
            if (input.Fingerprint != b.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số liệu đã khác bản xem trước; xem trước lại rồi mới lập.");
            ConsignmentDocument made;
            if (b.Invoice is { } draft)
            {
                var inv = await invoices.CreateAsync(ctx, draft);
                db.ConsignmentInvoices.Add(new ConsignmentInvoice { Id = Ids.New(), CompanyId = ctx.CompanyId, RecordId = recordId, Step = input.Step, InvoiceId = inv.Id, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
                made = new("invoice", inv.Id, inv.Number, inv.Status.ToString());
            }
            else
            {
                var (key, _) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, Key(recordId, input.Step));
                var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, b.Date, b.Date,
                    $"{(input.Step == ConsignmentStep.CostOfSale ? "Giá vốn hàng gửi đại lý đã bán" : "Tiền bán hàng nhận đại lý, ký gửi")} theo bảng {s.Record.Number}", b.Lines, SourceSystem: Source, SourceId: key, SourceVersion: "1"));
                foreach (var c in b.Costs) { (c.VoucherId, c.CreatedAt, c.CreatedBy) = (v.Id, clock.UtcNow, ctx.UserId); db.ConsignmentCosts.Add(c); }
                made = new("voucher", v.Id, v.Number, v.Status.ToString());
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "consignment.draft", "form_record", recordId.ToString(), new { s.Record.Number, step = input.Step.ToString(), document = made.Number, b.Net, b.Vat });
            await db.SaveChangesAsync();
            return made;
        });
    }

    /// <summary>Hủy (chưa ghi sổ) hoặc đảo đúng ngày (đã ghi sổ) chứng từ giá vốn, chứng từ thu hộ của bảng. Hóa đơn thì hủy, đảo ở màn Hóa đơn.</summary>
    public async Task UndoAsync(SessionContext ctx, Guid recordId, ConsignmentStep step, string? reason)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy hạch toán.");
        if (IsInvoice(step)) throw new DomainException(ErrorCodes.ValidationFailed, "Hóa đơn hủy hoặc đảo ở màn Hóa đơn.");
        await db.InTransactionAsync(async () =>
        {
            var s = await SheetAsync(ctx, recordId, null);
            var (_, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, Key(recordId, step));
            if (live is null) throw new DomainException(ErrorCodes.NotFound, $"Bảng {s.Record.Number} chưa có chứng từ này.");
            if (live.Status != VoucherStatus.Posted) { await engine.CancelAsync(ctx, live.Id, reason, live.RowVersion); return true; }
            ctx.Require(Permissions.VoucherReverse);
            // Giá bình quân của các bảng sau tính trên phần còn lại sau bảng này.
            var mine = await db.ConsignmentCosts.AsNoTracking().Where(c => c.VoucherId == live.Id).ToListAsync();
            if (mine.Count > 0 && await LaterCostAsync(db, ctx.CompanyId, mine.Select(c => (c.PartnerId, c.ItemId)).ToHashSet(), mine[0].Date, live.Id) is { } later)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Giá vốn hàng gửi của bảng sau (chứng từ {later}) tính trên phần còn lại sau bảng này; hủy chứng từ đó trước.");
            await engine.ReverseCoreAsync(ctx, live.Id, live.PostingDate, reason, allowModuleOwned: true);
            return true;
        });
    }

    /// <summary>Hàng đang gửi ở từng đại lý tại một ngày, theo phiếu kho và các bảng đã ghi giá vốn; so với số dư sổ cái.</summary>
    public async Task<ConsignmentGoods> GoodsAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.RequireAny(Permissions.InvoiceDocument, Permissions.ReportView);
        var account = await RoleAsync(ctx.CompanyId, GoodsRole);
        var pools = await PoolsAsync(ctx.CompanyId, account, asOf, null);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.Id, p.Code, p.Name }).ToDictionaryAsync(p => p.Id);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).Select(i => new { i.Id, i.Code, i.Name, i.Unit }).ToDictionaryAsync(i => i.Id);
        var rows = pools.Select(p => new ConsignmentGoodsRow(p.Key.Partner, partners[p.Key.Partner].Code, partners[p.Key.Partner].Name, p.Key.Item, items[p.Key.Item].Code, items[p.Key.Item].Name, items[p.Key.Item].Unit,
                p.Value.Sent, p.Value.Returned, p.Value.Sold, p.Value.Quantity, p.Value.Uncosted ? null : p.Value.Value))
            .OrderBy(r => r.PartnerCode, StringComparer.Ordinal).ThenBy(r => r.ItemCode, StringComparer.Ordinal).ToList();
        var ledger = (await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id where l.CompanyId == ctx.CompanyId && l.AccountId == account && e.PostingDate <= asOf
                             select new { l.Side, l.Amount }).ToListAsync()).Sum(l => (int)l.Side * l.Amount);
        return new((await RegimeResolver.LabelsAsync(db, ctx.CompanyId, asOf))[account].Code, rows, ledger, rows.Any(r => r.Value is null) ? null : ledger - rows.Sum(r => r.Value!.Value));
    }

    /// <summary>Chứng từ, hóa đơn còn hiệu lực của một bảng, theo từng việc.</summary>
    internal static async Task<Dictionary<ConsignmentStep, ConsignmentDocument>> LiveAsync(HakDbContext db, Guid companyId, Guid recordId)
    {
        var made = await (from c in db.ConsignmentInvoices join i in db.CommercialInvoices on c.InvoiceId equals i.Id where c.CompanyId == companyId && c.RecordId == recordId && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted)
                          select new { c.Step, i.Id, i.Number, i.Status }).AsNoTracking().ToListAsync();
        var result = made.ToDictionary(x => x.Step, x => new ConsignmentDocument("invoice", x.Id, x.Number, x.Status.ToString()));
        foreach (var step in new[] { ConsignmentStep.CostOfSale, ConsignmentStep.Collection })
            if ((await SourceKeys.ResolveAsync(db, companyId, Source, Key(recordId, step))).Live is { } v) result[step] = new("voucher", v.Id, v.Number, v.Status.ToString());
        return result;
    }

    /// <summary>Chứng từ giá vốn nháp phải còn khớp hàng đang gửi ở mọi bước gửi duyệt, duyệt, ghi sổ.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        if (v.Status is not (VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved)) return;
        var rows = await db.ConsignmentCosts.AsNoTracking().Where(c => c.VoucherId == v.Id).ToListAsync();
        if (rows.Count == 0) return;   // chứng từ thu hộ, hoặc đang lập: các dòng ghi ngay sau chứng từ
        var account = await db.AccountRoleMappings.Where(m => m.CompanyId == v.CompanyId && m.RoleCode == GoodsRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var pools = account is { } a ? await PoolsAsync(db, v.CompanyId, a, v.PostingDate, rows[0].PartnerId) : [];
        var dp = await db.Companies.Where(c => c.Id == v.CompanyId).Select(c => c.FunctionalCurrency).Join(db.Currencies, c => c, x => x.Code, (c, x) => x.DecimalPlaces).FirstAsync();
        var later = await LaterCostAsync(db, v.CompanyId, rows.Select(r => (r.PartnerId, r.ItemId)).ToHashSet(), v.PostingDate, v.Id);
        if (later is not null || rows.Any(r => !pools.TryGetValue((r.PartnerId, r.ItemId), out var p) || p.Uncosted || p.Quantity < r.Quantity || CostOf(p, r.Quantity, dp) != r.Value))
            errors.Add(new(ErrorCodes.ValidationFailed, $"Chứng từ {v.Number}: hàng đang gửi đại lý đã thay đổi sau khi lập; hủy hạch toán ở bảng 01-BH rồi lập lại."));
    }

    /// <summary>Không cho đảo phiếu kho hay hủy lần tính giá khi giá vốn hàng gửi đã ghi sổ dựa trên phiếu đó.</summary>
    internal static async Task GuardMovementsAsync(HakDbContext db, Guid companyId, IQueryable<Hak.Domain.Inventory.StockMovement> movements, string who)
    {
        var account = await db.AccountRoleMappings.Where(m => m.CompanyId == companyId && m.RoleCode == GoodsRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        if (account is null) return;
        var touched = await movements.AsNoTracking().Where(m => m.CounterAccountId == account && m.PartnerId != null).Select(m => new { m.PartnerId, m.ItemId, m.MovementDate }).ToListAsync();
        if (touched.Count == 0) return;
        if (await LaterCostAsync(db, companyId, touched.Select(t => (t.PartnerId!.Value, t.ItemId)).ToHashSet(), touched.Min(t => t.MovementDate).AddDays(-1), Guid.Empty) is { } used)
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"{who}: giá vốn hàng gửi đại lý (chứng từ {used}) đã tính trên phiếu này; hủy hạch toán bảng 01-BH trước.");
    }

    /// <summary>
    /// Bảng 01-BH của bên có hàng mới ghi sổ một vế tính đến một ngày: đã ghi doanh thu mà chưa ghi giá vốn, hoặc ngược lại. <c>Total</c>: số bảng đã ghi ít nhất một vế.
    /// </summary>
    public static async Task<(int Total, IReadOnlyList<(string Number, bool MissingCost)> Half)> HalfPostedAsync(HakDbContext db, Guid companyId, DateOnly asOf)
    {
        var sales = await (from c in db.ConsignmentInvoices join i in db.CommercialInvoices on c.InvoiceId equals i.Id where c.CompanyId == companyId && c.Step == ConsignmentStep.Sale && i.Status == InvoiceStatus.Posted && i.PostingDate <= asOf select c.RecordId).Distinct().ToListAsync();
        var costs = await (from c in db.ConsignmentCosts join v in db.Vouchers on c.VoucherId equals v.Id where c.CompanyId == companyId && v.Status == VoucherStatus.Posted && v.PostingDate <= asOf select c.RecordId).Distinct().ToListAsync();
        var half = sales.Except(costs).Select(r => (Id: r, MissingCost: true)).Concat(costs.Except(sales).Select(r => (Id: r, MissingCost: false))).ToDictionary(x => x.Id, x => x.MissingCost);
        var ids = half.Keys.ToList();
        var numbers = await db.FormRecords.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.Number }).ToListAsync();
        return (sales.Union(costs).Count(), numbers.OrderBy(r => r.Number, StringComparer.Ordinal).Select(r => (r.Number, half[r.Id])).ToList());
    }

    // ------------------------------------------------------------------ dựng chứng từ

    private static string Key(Guid recordId, ConsignmentStep step) => $"{recordId}:{(step == ConsignmentStep.CostOfSale ? "cost" : "collection")}";
    private static decimal CostOf(Pool p, decimal sold, int dp) => sold == p.Quantity ? p.Value : MoneyMath.Round(p.Value * sold / p.Quantity, dp);

    private async Task<Built> BuildAsync(SessionContext ctx, Sheet s, ConsignmentInput input)
    {
        if (!(s.Owner ? OwnerSteps : AgentSteps).Contains(input.Step)) throw new DomainException(ErrorCodes.ValidationFailed, s.Owner ? "Bảng này lập với vai trò bên có hàng." : "Bảng này lập với vai trò bên nhận bán.");
        var (problems, notes) = (new List<string>(), new List<string>());
        var date = input.Date ?? s.End;
        var dp = await DecimalsAsync(ctx.CompanyId);
        List<VoucherLineInput> gl = []; List<ConsignmentCost> costs = []; List<ConsignmentCostRow> goods = [];
        InvoiceInput? invoice = null; decimal net = 0, vat = 0;
        if (input.Step is ConsignmentStep.Commission or ConsignmentStep.CommissionIncome && s.Commission <= 0) problems.Add("Bảng không ghi tiền hoa hồng.");
        else if (input.Step != ConsignmentStep.Commission && input.Step != ConsignmentStep.CommissionIncome && s.Lines.Count == 0) problems.Add("Bảng không có hàng đã bán trong kỳ.");
        else if (IsInvoice(input.Step))
        {
            if (input.VatRate is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Thuế suất từ 0 đến 100%.");
            var over = input.VatIncluded ? 1 + (input.VatRate ?? 0) / 100 : 1;
            var sale = input.Step == ConsignmentStep.Sale;
            var account = await RoleAsync(ctx.CompanyId, sale ? "SALES_REVENUE" : input.Step == ConsignmentStep.Commission ? CommissionRole : IncomeRole);
            var lines = sale ? s.Lines.Select(l => new InvoiceLineInput(MoneyMath.Round(l.Amount / l.Quantity / over, 4), Quantity: l.Quantity, AccountId: account, VatRate: input.VatRate, Description: l.Unit is null ? l.Name : $"{l.Name} ({l.Unit})")).ToList()
                : [new InvoiceLineInput(MoneyMath.Round(s.Commission / over, dp), Quantity: 1, AccountId: account, VatRate: input.VatRate, Description: $"Hoa hồng đại lý theo bảng {s.Record.Number}")];
            foreach (var l in lines) { var amount = MoneyMath.Round(l.Quantity!.Value * l.UnitPrice, dp); net += amount; vat += MoneyMath.Round(amount * (l.VatRate ?? 0) / 100, dp); }
            var purchase = input.Step == ConsignmentStep.Commission;
            if (!input.AwaitIssue && (string.IsNullOrWhiteSpace(input.InvoiceSeries) || string.IsNullOrWhiteSpace(input.InvoiceNo)))
                problems.Add(purchase ? "Nhập ký hiệu và số hóa đơn hoa hồng của đại lý." : "Nhập ký hiệu và số hóa đơn, hoặc chọn phát hành hóa đơn điện tử sau.");
            var expected = sale ? s.Amount : s.Commission;
            var shown = input.VatIncluded ? net + vat : net;
            if (shown != expected) notes.Add($"Hóa đơn tính từ đơn giá làm tròn 4 số lẻ nên ra {shown.Vn()}, lệch {(shown - expected).Vn()} so với bảng; sửa đơn giá trên hóa đơn nháp nếu cần khớp từng đồng.");
            if (sale) notes.Add("Doanh thu ghi khi hóa đơn được ghi sổ. Giá vốn lập ở việc riêng của bảng này.");
            else notes.Add(purchase ? "Hoa hồng thành khoản phải trả đại lý; trừ vào tiền đại lý còn nợ ở màn Bù trừ công nợ." : "Hoa hồng thành khoản phải thu bên giao hàng; trừ vào tiền phải trả ở màn Bù trừ công nợ.");
            invoice = new InvoiceInput(purchase ? InvoiceKind.Purchase : InvoiceKind.Sales, s.Partner, input.InvoiceSeries ?? "", input.InvoiceNo ?? "", input.InvoiceDate ?? date, date,
                sale ? $"Hàng gửi đại lý đã bán theo bảng {s.Record.Number}" : $"Hoa hồng đại lý theo bảng {s.Record.Number}", lines, input.DueDate, AwaitIssue: input.AwaitIssue);
        }
        else if (input.Step == ConsignmentStep.CostOfSale)
        {
            var (account, cogs) = (await RoleAsync(ctx.CompanyId, GoodsRole), await RoleAsync(ctx.CompanyId, "COGS"));
            var pools = await PoolsAsync(ctx.CompanyId, account, date, s.Partner);
            var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).Select(i => new { i.Id, i.Code, i.Name, i.Unit }).ToDictionaryAsync(i => i.Id);
            foreach (var l in s.Lines.Where(l => l.ItemId is null)) problems.Add($"{l.Name}: chưa chọn hàng trong danh mục nên không có giá vốn; hủy bảng rồi lập lại, chọn mã hàng.");
            foreach (var g in s.Lines.Where(l => l.ItemId is not null).GroupBy(l => l.ItemId!.Value))
            {
                var (item, sold) = (items[g.Key], g.Sum(l => l.Quantity));
                if (!pools.TryGetValue((s.Partner, g.Key), out var p) || p.Quantity < sold)
                { problems.Add($"{item.Code}: đã bán {sold.Vn()} nhưng theo phiếu kho chỉ còn {(p?.Quantity ?? 0).Vn()} đang gửi đại lý này. Lập phiếu xuất kho gửi đại lý, đối ứng tài khoản hàng gửi đi bán."); continue; }
                if (p.Uncosted) { problems.Add($"{item.Code}: có phiếu xuất gửi đại lý chưa tính giá bình quân tháng; tính giá xuất kho trước."); continue; }
                if (p.Value < 0) { problems.Add($"{item.Code}: giá trị hàng đang gửi âm ({p.Value.Vn()}); kiểm tra giá trị phiếu nhập hàng đại lý trả lại."); continue; }
                var value = CostOf(p, sold, dp);
                goods.Add(new(item.Code, item.Name, item.Unit, p.Quantity, p.Value, sold, value, p.Quantity - sold));
                costs.Add(new ConsignmentCost { Id = Ids.New(), CompanyId = ctx.CompanyId, RecordId = s.Record.Id, PartnerId = s.Partner, ItemId = g.Key, Date = date, Quantity = sold, Value = value });
                if (value == 0) continue;
                gl.Add(new VoucherLineInput(cogs, Side.Debit, value, Description: $"Giá vốn hàng gửi đã bán {item.Code}"));
                gl.Add(new VoucherLineInput(account, Side.Credit, value, await PartnerForAsync(account, s.Partner), Description: $"Hàng gửi đại lý đã bán {item.Code}"));
            }
            if (costs.Count > 0 && await LaterCostAsync(db, ctx.CompanyId, costs.Select(c => (c.PartnerId, c.ItemId)).ToHashSet(), date, Guid.Empty) is { } later)
                problems.Add($"Đã ghi giá vốn của bảng sau ngày {date.Vn()} (chứng từ {later}); hủy chứng từ đó trước.");
            if (problems.Count == 0 && gl.Count == 0) problems.Add("Hàng đã bán không có giá trị ghi sổ, không có bút toán phải lập.");
            net = costs.Sum(c => c.Value);
        }
        else
        {
            net = s.Amount;
            var payable = await RoleAsync(ctx.CompanyId, "AP_TRADE");
            if (input.AccountId is not { } money) problems.Add("Chọn tài khoản nhận tiền bán hàng (tiền mặt, ngân hàng hoặc phải thu khách hàng).");
            else
            {
                var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == money && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Tài khoản không tồn tại.");
                if (acc.RequiresPartner && input.CustomerId is null) problems.Add($"Tài khoản {acc.Code} theo dõi theo đối tượng; chọn khách hàng.");
                gl.Add(new VoucherLineInput(money, Side.Debit, net, acc.RequiresPartner ? input.CustomerId : null, Description: "Tiền bán hàng nhận đại lý, ký gửi", DueDate: acc.RequiresPartner ? input.DueDate : null));
                gl.Add(new VoucherLineInput(payable, Side.Credit, net, s.Partner, Description: $"Phải trả bên giao hàng theo bảng {s.Record.Number}", DueDate: input.DueDate));
            }
            notes.Add("Hàng nhận bán hộ không phải tài sản của công ty: không ghi kho, không ghi doanh thu tiền hàng, chỉ ghi tiền phải trả bên giao.");
        }
        var print = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { input.Step, date, invoice, gl = gl.Select(l => new { l.AccountId, l.Side, l.Amount, l.PartnerId, l.DueDate }), costs = costs.Select(c => new { c.ItemId, c.Quantity, c.Value }) })))[..32];
        return new(date, invoice, gl, costs, goods, net, vat, problems, notes, print);
    }

    private async Task<Sheet> SheetAsync(SessionContext ctx, Guid id, long? rowVersion)
    {
        var r = await db.FormRecords.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.Form == FormNo) ?? throw new DomainException(ErrorCodes.NotFound, "Bảng thanh toán hàng đại lý không tồn tại.");
        if (rowVersion is { } rv && rv != r.RowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Bảng vừa được người khác thay đổi. Tải lại rồi làm tiếp.");
        if (r.Status != FormRecordStatus.Confirmed) throw new DomainException(ErrorCodes.InvalidStateTransition, r.Status == FormRecordStatus.Voided ? $"Bảng {r.Number} đã hủy." : $"Chốt bảng {r.Number} trước khi hạch toán.");
        var (values, lines) = FormRecordService.Unpack(FormCatalog.Get(FormNo), r);
        var sold = lines.Select(l => new Sold(l.GetValueOrDefault("item") is { } i ? Guid.Parse(i) : null, l.GetValueOrDefault("name") ?? "", l.GetValueOrDefault("unit"), FormCalculator.Number(l, "sold") ?? 0, FormCalculator.Number(l, "amount") ?? 0)).Where(l => l.Quantity > 0).ToList();
        return new(r, values.GetValueOrDefault("side") != "agent", r.PartnerId!.Value, r.PeriodTo ?? r.RecordDate, sold, sold.Sum(l => l.Amount), FormCalculator.Number(values, "commission") ?? 0);
    }

    private async Task RequireFreeAsync(SessionContext ctx, Sheet s, ConsignmentStep step)
    {
        if ((await LiveAsync(db, ctx.CompanyId, s.Record.Id)).GetValueOrDefault(step) is { } live) throw new DomainException(ErrorCodes.DuplicateSource, $"Bảng {s.Record.Number} đã có {(live.Type == "invoice" ? "hóa đơn" : "chứng từ")} {live.Number} cho việc này.");
    }

    private async Task<Guid> RoleAsync(Guid companyId, string role)
        => await db.AccountRoleMappings.Where(m => m.CompanyId == companyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Vai trò tài khoản {role} chưa được ánh xạ.");
    private async Task<Guid?> PartnerForAsync(Guid account, Guid partner) => await db.Accounts.Where(a => a.Id == account).Select(a => a.RequiresPartner).FirstAsync() ? partner : null;
    private async Task<int> DecimalsAsync(Guid companyId) => await (from c in db.Companies join x in db.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();

    private Task<Dictionary<(Guid Partner, Guid Item), Pool>> PoolsAsync(Guid companyId, Guid account, DateOnly asOf, Guid? partner) => PoolsAsync(db, companyId, account, asOf, partner);

    /// <summary>Hàng đang gửi theo (đại lý, mặt hàng): phiếu kho đối ứng tài khoản hàng gửi, trừ phần đã ghi giá vốn. Dòng đảo phiếu tự triệt tiêu dòng gốc.</summary>
    private static async Task<Dictionary<(Guid Partner, Guid Item), Pool>> PoolsAsync(HakDbContext db, Guid companyId, Guid account, DateOnly asOf, Guid? partner)
    {
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.CounterAccountId == account && m.PartnerId != null && m.MovementDate <= asOf && (partner == null || m.PartnerId == partner))
            .Select(m => new { m.Id, Partner = m.PartnerId!.Value, m.ItemId, m.Quantity, Value = db.StockValuations.Where(v => v.MovementId == m.Id && v.VoidedAt == null).Select(v => (decimal?)v.Value).FirstOrDefault(), Reverse = m.ReversesMovementId != null }).ToListAsync();
        var costs = (await (from c in db.ConsignmentCosts join v in db.Vouchers on c.VoucherId equals v.Id where c.CompanyId == companyId && v.Status == VoucherStatus.Posted && c.Date <= asOf && (partner == null || c.PartnerId == partner)
                            select new { c.PartnerId, c.ItemId, c.Quantity, c.Value }).AsNoTracking().ToListAsync()).ToLookup(c => (c.PartnerId, c.ItemId));
        return moves.GroupBy(m => (m.Partner, m.ItemId)).ToDictionary(g => g.Key, g =>
        {
            // Xuất gửi đi là số âm trong sổ kho; dòng đảo tính vào đúng cột của dòng gốc.
            var sent = -g.Where(m => m.Reverse ? m.Quantity > 0 : m.Quantity < 0).Sum(m => m.Quantity);
            var back = g.Where(m => m.Reverse ? m.Quantity < 0 : m.Quantity > 0).Sum(m => m.Quantity);
            var sold = costs[g.Key].ToList();
            return new Pool(sent, back, sold.Sum(c => c.Quantity), sent - back - sold.Sum(c => c.Quantity), -g.Sum(m => m.Value ?? 0) - sold.Sum(c => c.Value), g.Any(m => m.Value is null));
        });
    }

    /// <summary>Số chứng từ giá vốn đã ghi sổ sau một ngày cho cùng đại lý và mặt hàng; null nếu không có.</summary>
    private static async Task<string?> LaterCostAsync(HakDbContext db, Guid companyId, HashSet<(Guid, Guid)> keys, DateOnly after, Guid except)
        => (await (from c in db.ConsignmentCosts join v in db.Vouchers on c.VoucherId equals v.Id where c.CompanyId == companyId && v.Status == VoucherStatus.Posted && c.Date > after && c.VoucherId != except
                   orderby c.Date select new { c.PartnerId, c.ItemId, v.Number }).AsNoTracking().ToListAsync()).FirstOrDefault(c => keys.Contains((c.PartnerId, c.ItemId)))?.Number;
}
