using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>One line of a sales adjustment invoice. Return lines point at a return receipt; Discount/Increase lines carry an amount.</summary>
public sealed record AdjustmentLineInput(int OriginalLineNo, Guid? ReturnReceiptId = null, int? ReturnReceiptLineNo = null, decimal? Amount = null, string? Description = null,
    /// <summary>Chỉ khi sửa hóa đơn trả hàng nháp: số lượng trả mới. Phiếu kho trả hàng nháp gắn với dòng được sửa theo trong cùng giao dịch. Để trống thì giữ số lượng của phiếu.</summary>
    decimal? ReturnQuantity = null);

/// <param name="DiscountKind">Chỉ với Purpose = Discount: chiết khấu thương mại hay giảm giá hàng bán (mặc định giảm giá hàng bán). Hai loại hạch toán vào TK khác nhau và báo cáo riêng.</param>
public sealed record AdjustmentInput(Guid OriginalInvoiceId, InvoicePurpose Purpose, string InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, DateOnly PostingDate,
    string Description, IReadOnlyList<AdjustmentLineInput> Lines, DiscountKind? DiscountKind = null,
    /// <summary>Chỉ do DiscountAgreementService đặt: chiết khấu theo thỏa thuận đã được người có thẩm quyền lập nên không cần phê duyệt từng dòng (xem RecheckAdjustmentLimitsAsync).</summary>
    bool UnderAgreement = false, InvoiceAdjustmentReason AdjustmentReason = InvoiceAdjustmentReason.Unspecified);

/// <summary>
/// Sales adjustments (master prompt §13): returns, discounts/price reductions and increases, each linked to a posted
/// Normal sales invoice. Additional account roles: SALES_RETURNS, SALES_DISCOUNT (may map to the same account).
/// Currency and exchange rate are those of the original invoice [CẦN XÁC MINH chính sách tỷ giá khi điều chỉnh].
/// </summary>
public sealed partial class InvoiceService
{
    private static InvoiceAdjustmentReason ResolveAdjustmentReason(AdjustmentInput input)
    {
        if (!Enum.IsDefined(input.AdjustmentReason)) throw new DomainException(ErrorCodes.ValidationFailed, "Lý do điều chỉnh không hợp lệ.");
        if (input.UnderAgreement) return InvoiceAdjustmentReason.CommercialRebate;
        if (input.AdjustmentReason != InvoiceAdjustmentReason.Unspecified) return input.AdjustmentReason;
        if (input.Purpose == InvoicePurpose.Return) return InvoiceAdjustmentReason.GoodsReturn;
        return input.Purpose == InvoicePurpose.Discount && input.DiscountKind == DiscountKind.Trade
            ? InvoiceAdjustmentReason.CommercialRebate : InvoiceAdjustmentReason.Unspecified;
    }

    /// <summary>
    /// Step 1 of a return: a Draft stock receipt of the returned quantity, valued at the original issue's cost
    /// (Dr inventory / Cr the issue's counter account, i.e. cost of goods sold is reduced by exactly what was booked).
    /// Dryness-tracked goods are then measured on this receipt like any other receipt.
    /// T6: dòng nhập mang bộ phận của dòng hóa đơn gốc (không có thì bộ phận đã ghi trên dòng xuất), nên giá vốn giảm đúng bộ phận đã nhận giá vốn.
    /// T11: vật tư theo dõi lô, số sê-ri nhận lại đúng lô của phiếu xuất gốc (<paramref name="lots"/> để trống thì lấy khi chỉ có một cách hiểu).
    /// </summary>
    public Task<StockDocument> CreateReturnReceiptAsync(SessionContext ctx, Guid originalInvoiceId, int originalLineNo, decimal quantity,
        DateOnly date, Guid? warehouseId = null, string? description = null, IReadOnlyList<LotPick>? lots = null)
        => db.InTransactionAsync(() => CreateReturnReceiptCoreAsync(ctx, originalInvoiceId, originalLineNo, quantity, date, warehouseId, description, lots));

    private async Task<StockDocument> CreateReturnReceiptCoreAsync(SessionContext ctx, Guid originalInvoiceId, int originalLineNo, decimal quantity,
        DateOnly date, Guid? warehouseId, string? description, IReadOnlyList<LotPick>? lots)
    {
        ctx.Require(Permissions.InvoiceDocument);
        var (orig, line) = await OriginalLineAsync(ctx, originalInvoiceId, originalLineNo);
        if (line.StockDocumentId is null) throw new DomainException(ErrorCodes.ValidationFailed, "Dòng hóa đơn gốc không gắn phiếu xuất; dùng điều chỉnh giảm giá thay vì trả hàng.");
        if (quantity <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng trả lại phải lớn hơn 0.");
        await SalesApprovalService.EnsureReturnWithinSoldAsync(db, ctx.CompanyId, orig.Id, originalLineNo, quantity, null, $"Dòng {originalLineNo}");
        await RequireAdjustmentApprovalAsync(ctx, orig.Id, originalLineNo, AdjustmentKind.Return, await SalesApprovalService.ReturnUsedAsync(db, orig.Id, originalLineNo) + quantity);

        var (issue, issueLine, value) = await ReturnCostAsync(ctx.CompanyId, line, quantity);
        var movement = await db.StockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == issue.Id && m.LineNo == issueLine.LineNo && m.Quantity < 0 && m.ReversesMovementId == null);
        var picks = await stock.SourceLotsAsync(ctx.CompanyId, issueLine.ItemId, [movement.Id], await ReturnedLotsAsync(ctx.CompanyId, issue.Id, issueLine.LineNo), quantity, lots, null,
            $"Trả lại từ {issue.Number} dòng {issueLine.LineNo}");
        // Bộ phận kế thừa từ chứng từ gốc (L2): đã ngừng dùng vẫn lập được phiếu trả.
        var center = line.CostCenterId ?? movement.CostCenterId;
        return await engine.WithInheritedCentersAsync([center], () => stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Receipt, warehouseId ?? issue.WarehouseId, date, date,
            description ?? $"Hàng bán bị trả lại theo HĐ {orig.InvoiceSeries}/{orig.InvoiceNo}",
            [new StockLineInput(issueLine.ItemId, quantity, value, issueLine.CounterAccountId, $"Trả lại từ {issue.Number}", SourceInvoiceId: orig.Id, SourceInvoiceLineNo: originalLineNo, Lots: picks, CostCenterId: center)],
            PartnerId: orig.PartnerId)));
    }

    /// <summary>
    /// Giá vốn của <paramref name="quantity"/> hàng bán trả lại, theo đúng giá trị phiếu xuất gốc đã ghi. Tính theo lũy kế mọi lần trả của cùng dòng phiếu xuất
    /// (kể cả từ các hóa đơn khác cùng dòng xuất): giá trị lũy kế làm tròn trừ giá trị đã nhận lại, nên trả hết thì nhận lại đúng giá gốc.
    /// <paramref name="exceptReceipt"/>: dòng phiếu trả hàng nháp đang đổi số lượng, không tính vào phần đã trả.
    /// </summary>
    private async Task<(StockDocument Issue, StockDocumentLine Line, decimal Value)> ReturnCostAsync(Guid companyId, CommercialInvoiceLine line, decimal quantity, (Guid DocumentId, int LineNo)? exceptReceipt = null)
    {
        var issue = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == line.StockDocumentId);
        var issueLine = issue.Lines.Single(l => l.LineNo == line.StockLineNo);
        var movement = await db.StockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == issue.Id && m.LineNo == issueLine.LineNo && m.Quantity < 0);
        var valuation = await db.StockValuations.AsNoTracking().Where(v => v.MovementId == movement.Id && v.VoidedAt == null).Select(v => (decimal?)v.Value).FirstOrDefaultAsync()
                        ?? throw new DomainException(ErrorCodes.CostingPending, $"Phiếu xuất {issue.Number} chưa được tính giá (bình quân cuối tháng); tính giá trước khi nhận hàng trả lại.");
        var dp = await (from c in db.Companies join x in db.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();
        var (returnedQty, returnedValue) = await ReturnedAsync(companyId, issue.Id, issueLine.LineNo, exceptReceipt);
        var cumulative = returnedQty + quantity;
        var cost = -valuation;
        var value = cumulative >= issueLine.Quantity ? cost - returnedValue : MoneyMath.Round(cost * cumulative / issueLine.Quantity, dp) - returnedValue;
        return (issue, issueLine, value);
    }

    /// <summary>Lô đã ghi trên các phiếu trả hàng (nháp hoặc đã ghi sổ) của một dòng phiếu xuất, qua mọi dòng hóa đơn gắn với dòng xuất đó.</summary>
    private async Task<List<string?>> ReturnedLotsAsync(Guid companyId, Guid issueId, int issueLineNo)
    {
        var sold = await db.CommercialInvoiceLines.AsNoTracking().Where(l => l.CompanyId == companyId && l.StockDocumentId == issueId && l.StockLineNo == issueLineNo)
            .Select(l => new { l.InvoiceId, l.LineNo }).ToListAsync();
        if (sold.Count == 0) return [];
        var invoiceIds = sold.Select(x => x.InvoiceId).Distinct().ToList();
        var keys = sold.Select(x => (x.InvoiceId, x.LineNo)).ToHashSet();
        var rows = await (from l in db.StockDocumentLines.AsNoTracking()
                          join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id
                          where d.CompanyId == companyId && d.Type == StockDocumentType.Receipt && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted)
                                && l.SourceInvoiceId != null && invoiceIds.Contains(l.SourceInvoiceId.Value)
                          select new { l.SourceInvoiceId, l.SourceInvoiceLineNo, l.LotsJson }).ToListAsync();
        return rows.Where(r => keys.Contains((r.SourceInvoiceId!.Value, r.SourceInvoiceLineNo ?? 0))).Select(r => (string?)r.LotsJson).ToList();
    }

    /// <summary>Lô đã ghi trên các phiếu xuất trả nhà cung cấp (nháp hoặc đã ghi sổ) của một dòng hóa đơn mua.</summary>
    private Task<List<string?>> PurchaseReturnedLotsAsync(Guid companyId, Guid invoiceId, int lineNo)
        => (from l in db.StockDocumentLines.AsNoTracking() join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id
            where d.CompanyId == companyId && d.Type == StockDocumentType.Issue && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted)
                  && l.SourceInvoiceId == invoiceId && l.SourceInvoiceLineNo == lineNo
            select l.LotsJson).ToListAsync();

    /// <summary>Số lượng và giá trị đã nhận lại (phiếu trả hàng nháp hoặc đã ghi sổ, chưa hủy, chưa đảo) của một dòng phiếu xuất, qua mọi dòng hóa đơn gắn với dòng xuất đó.</summary>
    private async Task<(decimal Quantity, decimal Value)> ReturnedAsync(Guid companyId, Guid issueId, int issueLineNo, (Guid DocumentId, int LineNo)? exceptReceipt)
    {
        var sold = await db.CommercialInvoiceLines.AsNoTracking().Where(l => l.CompanyId == companyId && l.StockDocumentId == issueId && l.StockLineNo == issueLineNo)
            .Select(l => new { l.InvoiceId, l.LineNo }).ToListAsync();
        if (sold.Count == 0) return (0, 0);
        var invoiceIds = sold.Select(x => x.InvoiceId).Distinct().ToList();
        var keys = sold.Select(x => (x.InvoiceId, x.LineNo)).ToHashSet();
        var rows = await (from l in db.StockDocumentLines.AsNoTracking()
                          join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id
                          where d.CompanyId == companyId && d.Type == StockDocumentType.Receipt && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted)
                                && l.SourceInvoiceId != null && invoiceIds.Contains(l.SourceInvoiceId.Value)
                          select new { l.DocumentId, l.LineNo, l.SourceInvoiceId, l.SourceInvoiceLineNo, l.Quantity, l.Amount }).ToListAsync();
        var mine = rows.Where(r => keys.Contains((r.SourceInvoiceId!.Value, r.SourceInvoiceLineNo ?? 0)) && (exceptReceipt is not { } x || (r.DocumentId, r.LineNo) != x)).ToList();
        return (mine.Sum(r => r.Quantity), mine.Sum(r => r.Amount ?? 0));
    }

    /// <summary>
    /// Purchase return, step 1: a Draft stock issue of the returned quantity from the original receipt's warehouse, against the
    /// GRNI clearing account. The warehouse costing method values it when posted; the supplier's credit note then clears GRNI
    /// at that cost and the gap to the purchase price goes to COGS [CẦN XÁC MINH — chính sách chênh lệch khi trả hàng mua].
    /// </summary>
    /// <param name="lots">T11: vật tư theo dõi lô, số sê-ri xuất trả đúng lô của phiếu nhập gốc (còn tồn ở kho); để trống thì lấy khi chỉ có một cách hiểu.</param>
    public Task<StockDocument> CreatePurchaseReturnIssueAsync(SessionContext ctx, Guid originalInvoiceId, int originalLineNo, decimal quantity,
        DateOnly date, string? description = null, IReadOnlyList<LotPick>? lots = null)
        => db.InTransactionAsync(() => CreatePurchaseReturnIssueCoreAsync(ctx, originalInvoiceId, originalLineNo, quantity, date, description, lots));

    private async Task<StockDocument> CreatePurchaseReturnIssueCoreAsync(SessionContext ctx, Guid originalInvoiceId, int originalLineNo, decimal quantity,
        DateOnly date, string? description, IReadOnlyList<LotPick>? lots)
    {
        ctx.Require(Permissions.InvoiceDocument);
        var (orig, line) = await OriginalLineAsync(ctx, originalInvoiceId, originalLineNo, InvoiceKind.Purchase);
        if (line.StockDocumentId is not { } receiptId) throw new DomainException(ErrorCodes.ValidationFailed, "Dòng hóa đơn gốc không gắn phiếu nhập; dùng điều chỉnh giảm giá thay vì trả hàng.");
        if (quantity <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng trả lại phải lớn hơn 0.");
        await SalesApprovalService.EnsureReturnWithinSoldAsync(db, ctx.CompanyId, orig.Id, originalLineNo, quantity, null, $"Dòng {originalLineNo}");
        var receipt = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == receiptId);
        var receiptLine = receipt.Lines.Single(l => l.LineNo == line.StockLineNo);
        var grni = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "GRNI").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                   ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản GRNI.");
        // T11: lô của phiếu nhập gốc, trừ phần các phiếu trả nhà cung cấp khác của cùng dòng hóa đơn đã ghi, không quá tồn của lô ở kho (không lấy lô có hạn gần nhất).
        var used = await PurchaseReturnedLotsAsync(ctx.CompanyId, orig.Id, originalLineNo);
        var picks = await stock.SourceLotsAsync(ctx.CompanyId, receiptLine.ItemId, await stock.SourceMovementIdsAsync(ctx.CompanyId, receipt.Id, receiptLine.LineNo), used, quantity, lots, receipt.WarehouseId,
            $"Trả lại hàng nhập {receipt.Number} dòng {receiptLine.LineNo}");
        return await stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Issue, receipt.WarehouseId, date, date,
            description ?? $"Xuất trả nhà cung cấp theo HĐ {orig.InvoiceSeries}/{orig.InvoiceNo}",
            [new StockLineInput(receiptLine.ItemId, quantity, null, grni, $"Trả lại hàng nhập {receipt.Number}", SourceInvoiceId: orig.Id, SourceInvoiceLineNo: originalLineNo, Lots: picks)], PartnerId: orig.PartnerId));
    }

    /// <summary>Hóa đơn điều chỉnh tiền giống bản sắp lập: cùng hóa đơn gốc, cùng loại, cùng các dòng gốc với cùng số tiền và ngày gần nhau. Trả hàng không cần hỏi vì mỗi dòng phiếu trả chỉ lập được một lần. Chỉ để nhắc.</summary>
    public async Task<IReadOnlyList<DocumentSuspect>> AdjustmentSuspectsAsync(SessionContext ctx, AdjustmentInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (input.Purpose == InvoicePurpose.Return) return [];
        var draft = (await BuildAdjustmentAsync(ctx, input, null)).Invoice;
        var lines = Key(draft);
        var (from, to) = (input.PostingDate.AddDays(-VoucherSuspects.Days), input.PostingDate.AddDays(VoucherSuspects.Days));
        var near = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => i.CompanyId == ctx.CompanyId && i.AdjustsInvoiceId == input.OriginalInvoiceId && i.Purpose == input.Purpose && i.PostingDate >= from && i.PostingDate <= to
                && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted))
            .ToListAsync();
        return near.Where(i => Key(i).SetEquals(lines)).OrderBy(i => i.Number).Take(VoucherSuspects.Max)
            .Select(i => new DocumentSuspect(i.Id, $"{i.Number} (HĐ {i.InvoiceSeries}/{i.InvoiceNo})", i.PostingDate, i.Description, i.Status.ToString(), i.Lines.Sum(l => l.Amount + l.VatAmount))).ToList();

        static HashSet<(int?, decimal)> Key(CommercialInvoice i) => [.. i.Lines.Select(l => (l.AdjustsLineNo, l.Amount))];
    }

    /// <summary>Step 2: the adjustment invoice (Return / Discount / Increase) referencing the original invoice lines.</summary>
    public async Task<CommercialInvoice> CreateAdjustmentAsync(SessionContext ctx, AdjustmentInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var (inv, orig, fy) = await BuildAdjustmentAsync(ctx, input, null);
            inv.Number = await NextNumberAsync(ctx.CompanyId, fy, (orig.Kind == InvoiceKind.Purchase, input.Purpose) switch
            {
                (false, InvoicePurpose.Return) => "HDTL", (false, InvoicePurpose.Discount) => "HDGG", (false, _) => "HDDT",
                (true, InvoicePurpose.Return) => "HMTL", (true, InvoicePurpose.Discount) => "HMGG", (true, _) => "HMDT",
            });
            db.CommercialInvoices.Add(inv);
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.adjustment.create", "invoice", inv.Id.ToString(),
                new { inv.Number, inv.Purpose, original = orig.Number, total = inv.Lines.Sum(x => x.FunctionalAmount + x.VatAmount) });
            await db.SaveChangesAsync();
            return inv;
        });
    }

    /// <summary>
    /// Sửa hóa đơn điều chỉnh hoặc trả hàng còn nháp: giữ ID, số nội bộ, hóa đơn gốc và loại điều chỉnh; tính lại mọi giới hạn (đã trả, đã giảm, phạm vi duyệt) sau khi loại chính bản nháp này ra.
    /// Bản sinh từ quyết toán chiết khấu thương mại không sửa ở đây vì số tiền đã chốt theo bảng kê nguồn. Người sửa thành người lập.
    /// </summary>
    public async Task<CommercialInvoice> UpdateAdjustmentDraftAsync(SessionContext ctx, Guid invoiceId, long expectedRowVersion, AdjustmentInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var inv = await db.CommercialInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, inv.RowVersion, $"Hóa đơn {inv.Number}");
            if (inv.Status != InvoiceStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} không còn là nháp.");
            if (inv.Purpose == InvoicePurpose.Normal) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} là hóa đơn thường; dùng chức năng sửa hóa đơn.");
            if (input.OriginalInvoiceId != inv.AdjustsInvoiceId || input.Purpose != inv.Purpose) throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi được hóa đơn gốc hay loại điều chỉnh; hãy hủy và lập hóa đơn mới.");
            if (await db.DiscountAgreementRunInvoices.AnyAsync(l => l.AdjustmentInvoiceId == inv.Id) || await db.DiscountSettlementInvoiceLinks.AnyAsync(l => l.AdjustmentInvoiceId == inv.Id))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} thuộc quyết toán chiết khấu thương mại; số tiền lấy theo bảng kê đã chốt. Hủy và lập lại ở màn Chiết khấu thương mại.");
            var issued = await EditableEInvoicesAsync(inv);
            if (inv.Purpose == InvoicePurpose.Return) await ApplyReturnQuantitiesAsync(ctx, inv, input);
            var (next, _, fy) = await BuildAdjustmentAsync(ctx, input, inv);
            if (inv.PostingDate < fy.StartDate || inv.PostingDate > fy.EndDate) throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển hóa đơn sang năm tài chính khác (số chứng từ theo năm).");
            var before = Snapshot(inv);
            db.CommercialInvoiceLines.RemoveRange(inv.Lines);
            db.Entry(inv).CurrentValues.SetValues(next);
            inv.Lines = next.Lines;
            db.CommercialInvoiceLines.AddRange(inv.Lines);
            foreach (var d in issued) d.IssueDate = inv.InvoiceDate;
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.adjustment.update", "invoice", inv.Id.ToString(), new { inv.Number, before, after = Snapshot(inv) }, inv.RowVersion);
            await db.SaveChangesAsync();
            return inv;
        });
    }

    /// <summary>Đổi số lượng trên phiếu kho trả hàng nháp đang gắn với đúng hóa đơn này, trước khi dựng lại hóa đơn từ phiếu.</summary>
    private async Task ApplyReturnQuantitiesAsync(SessionContext ctx, CommercialInvoice inv, AdjustmentInput input)
    {
        foreach (var l in input.Lines.Where(x => x.ReturnQuantity is not null))
        {
            var quantity = l.ReturnQuantity!.Value;
            if (l.ReturnReceiptId is not { } docId || l.ReturnReceiptLineNo is not { } lineNo || !inv.Lines.Any(x => x.StockDocumentId == docId && x.StockLineNo == lineNo && x.AdjustsLineNo == l.OriginalLineNo))
                throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ đổi được số lượng của phiếu trả hàng đang gắn với hóa đơn nháp này.");
            if (inv.Lines.Single(x => x.StockDocumentId == docId && x.StockLineNo == lineNo).StockQuantity == quantity) continue;
            decimal? value = null;
            if (inv.Kind == InvoiceKind.Sales)
            {
                var (_, line) = await OriginalLineAsync(ctx, inv.AdjustsInvoiceId!.Value, l.OriginalLineNo);
                value = (await ReturnCostAsync(ctx.CompanyId, line, quantity, (docId, lineNo))).Value;
            }
            await stock.ChangeReturnQuantityAsync(ctx, docId, lineNo, quantity, value);
        }
    }

    /// <summary>Kiểm tra và dựng hóa đơn điều chỉnh (chưa gắn vào DbContext). <paramref name="existing"/>: bản nháp đang sửa, không tự tính vào phần đã trả, đã giảm.</summary>
    private async Task<(CommercialInvoice Invoice, CommercialInvoice Original, Hak.Domain.Organization.FiscalYear Year)> BuildAdjustmentAsync(SessionContext ctx, AdjustmentInput input, CommercialInvoice? existing)
    {
        if (input.Purpose == InvoicePurpose.Normal) throw new DomainException(ErrorCodes.ValidationFailed, "Dùng chức năng lập hóa đơn thường.");
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Hóa đơn điều chỉnh chưa có dòng.");
        if (string.IsNullOrWhiteSpace(input.InvoiceNo) || string.IsNullOrWhiteSpace(input.InvoiceSeries))
            throw new DomainException(ErrorCodes.ValidationFailed, "Phải nhập ký hiệu và số hóa đơn điều chỉnh.");
        var orig = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == input.OriginalInvoiceId && i.CompanyId == ctx.CompanyId)
                   ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn gốc không tồn tại.");
        if (orig.Purpose != InvoicePurpose.Normal || orig.Status != InvoiceStatus.Posted)
            throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ điều chỉnh hóa đơn thường đã ghi sổ.");
        var purchase = orig.Kind == InvoiceKind.Purchase;
        var self = existing?.Id;
        await CheckDuplicateAsync(ctx.CompanyId, orig.Kind, orig.PartnerId, input.InvoiceSeries.Trim(), input.InvoiceNo.Trim(), existing?.Id);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
        var (_, rate, curDp, funcDp) = await CurrencyAsync(company, orig.Currency, orig.ExchangeRate);
        var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.PostingDate && f.EndDate >= input.PostingDate)
                 ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.PostingDate.Vn()}.");

        var inv = new CommercialInvoice
        {
            Id = existing?.Id ?? Ids.New(), CompanyId = ctx.CompanyId, Number = existing?.Number ?? "", Kind = orig.Kind, Purpose = input.Purpose, AdjustsInvoiceId = orig.Id,
            InvoiceSeries = input.InvoiceSeries.Trim(), InvoiceNo = input.InvoiceNo.Trim(), InvoiceDate = input.InvoiceDate, PostingDate = input.PostingDate,
            PartnerId = orig.PartnerId, Currency = orig.Currency, ExchangeRate = orig.ExchangeRate, Description = input.Description.Trim(),
            AdjustmentReason = ResolveAdjustmentReason(input),
            DiscountKind = input.Purpose == InvoicePurpose.Discount ? input.DiscountKind ?? Hak.Domain.Trade.DiscountKind.Allowance : null,
            CreatedAt = existing?.CreatedAt ?? clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = (existing?.RowVersion ?? 0) + 1,
        };
        var n = 0;
        foreach (var l in input.Lines)
        {
            var ol = orig.Lines.FirstOrDefault(x => x.LineNo == l.OriginalLineNo)
                     ?? throw new DomainException(ErrorCodes.NotFound, $"Hóa đơn gốc không có dòng {l.OriginalLineNo}.");
            var line = new CommercialInvoiceLine
            {
                Id = Ids.New(), InvoiceId = inv.Id, CompanyId = ctx.CompanyId, LineNo = ++n, AdjustsLineNo = ol.LineNo, ItemId = ol.ItemId,
                AccountId = ol.AccountId, VatRate = ol.VatRate, Description = l.Description, IsPassThroughFee = ol.IsPassThroughFee, CostCenterId = ol.CostCenterId, SalesContractId = ol.SalesContractId,
            };
            if (input.Purpose == InvoicePurpose.Return)
            {
                if (l.ReturnReceiptId is not { } rid || l.ReturnReceiptLineNo is not { } rln)
                    throw new DomainException(ErrorCodes.ValidationFailed, purchase ? $"Dòng {n}: trả hàng mua phải gắn phiếu xuất trả nhà cung cấp." : $"Dòng {n}: trả hàng phải gắn phiếu nhập hàng trả lại.");
                var receipt = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == rid && d.CompanyId == ctx.CompanyId)
                              ?? throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: phiếu kho trả lại không tồn tại.");
                var expectedType = purchase ? StockDocumentType.Issue : StockDocumentType.Receipt;
                var statusOk = purchase ? receipt.Status is StockDocumentStatus.Draft or StockDocumentStatus.Posted : receipt.Status == StockDocumentStatus.Draft;
                if (receipt.Type != expectedType || !statusOk || receipt.PartnerId != orig.PartnerId)
                    throw new DomainException(ErrorCodes.ValidationFailed, purchase
                        ? $"Dòng {n}: phải là phiếu xuất trả hàng (nháp hoặc đã ghi sổ) của cùng nhà cung cấp."
                        : $"Dòng {n}: phải là phiếu nhập hàng trả lại (nháp) của cùng khách hàng.");
                var rl = receipt.Lines.FirstOrDefault(x => x.LineNo == rln)
                         ?? throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: phiếu {receipt.Number} không có dòng {rln}. Tải lại danh sách và chọn lại dòng phiếu.");
                if (rl.SourceInvoiceId is { } si && (si != orig.Id || rl.SourceInvoiceLineNo != ol.LineNo))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: phiếu {receipt.Number} dòng {rln} được lập cho dòng hóa đơn khác{(si == orig.Id ? $" (dòng {rl.SourceInvoiceLineNo})" : "")}, không gắn với dòng {ol.LineNo}.");
                if (rl.ItemId != ol.ItemId) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: vật tư trả lại khác vật tư trên hóa đơn gốc.");
                if (await db.CommercialInvoiceLines.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.StockDocumentId == receipt.Id && x.StockLineNo == rl.LineNo
                        && db.CommercialInvoices.Any(i => i.Id == x.InvoiceId && i.Id != self && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted))))
                    throw new DomainException(ErrorCodes.OverInvoiced, $"Dòng {n}: phiếu {receipt.Number} đã gắn với hóa đơn khác.");
                if (inv.Lines.Any(x => x.StockDocumentId == receipt.Id && x.StockLineNo == rl.LineNo))
                    throw new DomainException(ErrorCodes.OverInvoiced, $"Dòng {n}: phiếu {receipt.Number} dòng {rl.LineNo} đã có ở dòng khác của hóa đơn này.");
                // Phiếu của chính hóa đơn này (đã có hoặc đang dựng) được tính một lần bằng số lượng trong bộ nhớ, không cộng lại từ cơ sở dữ liệu.
                var own = inv.Lines.Where(x => x.AdjustsLineNo == ol.LineNo).ToList();
                var skip = own.Where(x => x.StockDocumentId is not null && x.StockLineNo is not null).Select(x => (x.StockDocumentId!.Value, x.StockLineNo!.Value)).Append((receipt.Id, rl.LineNo)).ToList();
                await SalesApprovalService.EnsureReturnWithinSoldAsync(db, ctx.CompanyId, orig.Id, ol.LineNo, own.Sum(x => x.StockQuantity ?? 0) + rl.Quantity, skip, $"Dòng {n}", self);
                line.StockDocumentId = receipt.Id;
                line.StockLineNo = rl.LineNo;
                line.StockQuantity = rl.Quantity;
                line.Basis = ol.Basis;
                line.UnitPrice = ol.UnitPrice;
                // Hàng trả lại giảm doanh thu đúng bằng số đã ghi (sau chiết khấu trên hóa đơn): mang theo tỷ lệ chiết khấu của dòng gốc;
                // chiết khấu nhập bằng số tiền thì chia theo tỷ lệ số lượng (BDMT) trả lại.
                line.DiscountPercent = ol.DiscountPercent;
                // Trả nhiều lần: BDMT trả nhà cung cấp và chiết khấu nhập bằng số tiền tính theo lũy kế các lần trả của cùng dòng gốc
                // (hóa đơn trả hàng khác còn hiệu lực + dòng đang dựng của hóa đơn này), lần trả hết nhận phần còn lại, không để dư 0,001 BDMT.
                var before = await ReturnedBeforeAsync(orig.Id, ol.LineNo, self);
                before = (before.Mt + own.Sum(x => x.StockQuantity ?? 0), before.Basis + own.Sum(x => x.BasisQuantity), before.Discount + own.Sum(x => x.DiscountAmount));
                // Goods returned to a supplier are not re-measured: their BDMT is the original line's BDMT pro rata (company decision 16/10/2026).
                line.BasisQuantity = ol.Basis != PricingBasis.Bdmt ? rl.Quantity
                    : purchase ? DrynessCalculator.ProRataPart(ol.BasisQuantity, ol.StockQuantity!.Value, before.Mt, before.Basis, rl.Quantity)
                    : await ActiveBdmtAsync(ctx.CompanyId, receipt.Id, receipt.Number, rl.LineNo);
                if (ol.DiscountPercent is null && ol.DiscountAmount > 0 && ol.BasisQuantity > 0)
                    line.DiscountAmount = Math.Max(0, (before.Basis + line.BasisQuantity >= ol.BasisQuantity ? ol.DiscountAmount
                        : MoneyMath.Round(ol.DiscountAmount * (before.Basis + line.BasisQuantity) / ol.BasisQuantity, curDp)) - before.Discount);
                Price(line, rate, curDp, funcDp);
            }
            else
            {
                if (l.Amount is not { } amt || amt <= 0 || !MoneyMath.HasAtMostDecimals(amt, curDp))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: số tiền điều chỉnh phải lớn hơn 0, tối đa {curDp} chữ số thập phân.");
                line.Basis = PricingBasis.Quantity;
                line.BasisQuantity = 1;
                line.UnitPrice = amt;
                Price(line, rate, curDp, funcDp);
                if (input.Purpose == InvoicePurpose.Discount)
                {
                    // Các dòng cùng dòng gốc đang dựng trong hóa đơn này chưa nằm trong cơ sở dữ liệu nên phải cộng thêm.
                    var pending = inv.Lines.Where(x => x.AdjustsLineNo == ol.LineNo).Sum(x => x.FunctionalAmount);
                    var discounted = await AdjustedAmountAsync(orig.Id, ol.LineNo, InvoicePurpose.Discount, self);
                    var already = discounted + await AdjustedAmountAsync(orig.Id, ol.LineNo, InvoicePurpose.Return, self) + pending;
                    var ceiling = ol.FunctionalAmount + await PostedIncreaseAsync(db, orig.Id, ol.LineNo);   // giá trị dòng gốc đã điều chỉnh tăng giá / sửa sai doanh thu
                    if (already + line.FunctionalAmount > ceiling)
                        throw new DomainException(ErrorCodes.OverInvoiced, $"Dòng {n}: tổng giảm trừ {already + line.FunctionalAmount} vượt giá trị dòng hóa đơn gốc đã điều chỉnh {ceiling}.");
                    if (!purchase && !input.UnderAgreement) await RequireAdjustmentApprovalAsync(ctx, orig.Id, ol.LineNo, AdjustmentKind.Discount, discounted + pending + line.FunctionalAmount);
                }
            }
            inv.Lines.Add(line);
        }
        return (inv, orig, fy);
    }

    /// <summary>
    /// Posts a sales adjustment. Return: the return receipt is posted (Dr inventory / Cr COGS) and the credit note books
    /// Dr SALES_RETURNS + Dr VAT_OUTPUT / Cr AR. Discount: Dr SALES_DISCOUNT + Dr VAT_OUTPUT / Cr AR. Increase: Dr AR /
    /// Cr revenue + VAT. Credits to AR settle the original invoice's receivable while it is still open.
    /// </summary>
    private async Task<CommercialInvoice> PostAdjustmentCoreAsync(SessionContext ctx, CommercialInvoice inv)
    {
        var orig = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstAsync(i => i.Id == inv.AdjustsInvoiceId);
        if (orig.Status != InvoiceStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn gốc {orig.Number} không còn hiệu lực.");
        await RecheckAdjustmentLimitsAsync(ctx, inv, orig);
        var offset = await DiscountAgreementService.InvoiceOffsetAsync(db, stock, inv);
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        Guid Role(string code) => roles.TryGetValue(code, out var id) ? id : throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {code}.");

        var label = $"HĐ {inv.InvoiceSeries}/{inv.InvoiceNo} điều chỉnh {orig.InvoiceSeries}/{orig.InvoiceNo}";
        var vat = inv.Lines.Sum(x => x.VatAmount);
        var total = inv.Lines.Sum(x => x.FunctionalAmount) + vat;
        var gl = inv.Kind == InvoiceKind.Purchase ? await PurchaseAdjustmentLinesAsync(ctx, inv, orig, Role, label, offset?.AlreadyRecognized > 0 ? 0m : null, offset?.ValueApplied == true) : new List<VoucherLineInput>();
        foreach (var l in inv.Lines.Where(_ => inv.Kind == InvoiceKind.Sales).OrderBy(x => x.LineNo))
        {
            if (inv.Purpose == InvoicePurpose.Return)
            {
                var receipt = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == l.StockDocumentId);
                if (l.Basis == PricingBasis.Bdmt && await ActiveBdmtAsync(ctx.CompanyId, receipt.Id, receipt.Number, l.StockLineNo!.Value) != l.BasisQuantity)
                    throw new DomainException(ErrorCodes.MeasurementPending, $"Dòng {l.LineNo}: BDMT của phiếu {receipt.Number} đã thay đổi; hủy và lập lại hóa đơn điều chỉnh.");
                if (receipt.Status == StockDocumentStatus.Draft) await stock.PostDocumentAsync(ctx, receipt.Id);
                gl.Add(new VoucherLineInput(Role("SALES_RETURNS"), Side.Debit, l.FunctionalAmount, Description: l.Description ?? "Hàng bán bị trả lại", CostCenterId: l.CostCenterId));
            }
            else if (inv.Purpose == InvoicePurpose.Discount)
            {
                // Giảm khoản thu hộ là giảm số phải nộp hộ, không phải giảm giá hàng bán.
                if (l.IsPassThroughFee) { gl.Add(new VoucherLineInput(l.AccountId!.Value, Side.Debit, l.FunctionalAmount, Description: l.Description ?? "Giảm khoản thu hộ")); continue; }
                if (offset?.AlreadyRecognized > 0) continue; // The voucher already recognized the commercial rebate; this invoice only supplies VAT/legal evidence.
                // Chiết khấu thương mại dùng TK riêng (vai trò SALES_TRADE_DISCOUNT) nếu công ty đã ánh xạ, nếu chưa thì dùng chung TK giảm giá hàng bán.
                var trade = inv.DiscountKind == DiscountKind.Trade;
                var account = offset?.RecognitionAccountId ?? (trade && roles.TryGetValue("SALES_TRADE_DISCOUNT", out var tradeAccount) ? tradeAccount : Role("SALES_DISCOUNT"));
                gl.Add(new VoucherLineInput(account, Side.Debit, l.FunctionalAmount, Description: l.Description ?? (trade ? "Chiết khấu thương mại" : "Giảm giá hàng bán"), CostCenterId: l.CostCenterId));
            }
            else if (inv.Purpose == InvoicePurpose.Increase && inv.AdjustmentReason == InvoiceAdjustmentReason.CommercialRebate)
                gl.Add(new VoucherLineInput(offset?.RecognitionAccountId ?? throw new DomainException(ErrorCodes.ValidationFailed, "Thu hồi CKTM phải thuộc một lần quyết toán bổ sung đã duyệt."), Side.Credit, l.FunctionalAmount, Description: "Thu hồi chiết khấu thương mại"));
            else
                gl.Add(new VoucherLineInput(l.AccountId ?? Role("SALES_REVENUE"), Side.Credit, l.FunctionalAmount, Description: l.Description ?? "Điều chỉnh tăng", CostCenterId: l.CostCenterId));
        }
        if (inv.Kind == InvoiceKind.Sales && inv.Purpose == InvoicePurpose.Increase)
        {
            gl.InsertRange(0, await PartnerLinesAsync(ctx.CompanyId, inv, Role("AR_TRADE"), Side.Debit, label, orig.DueDate, null));
            if (vat > 0) gl.Add(new VoucherLineInput(Role("VAT_OUTPUT"), Side.Credit, vat, Description: "Thuế GTGT đầu ra"));
        }
        else if (inv.Kind == InvoiceKind.Sales)
        {
            if (vat > 0) gl.Add(new VoucherLineInput(Role("VAT_OUTPUT"), Side.Debit, vat, Description: "Giảm thuế GTGT đầu ra"));
            // Settle the original receivable when it is still open enough (and, in foreign currency, at its carrying amount);
            // otherwise the credit stays unallocated.
            gl.AddRange(await PartnerLinesAsync(ctx.CompanyId, inv, Role("AR_TRADE"), Side.Credit, label, null, orig.VoucherId, offset?.AlreadyRecognized > 0 ? 0m : null));
        }
        if (offset is not null)
        {
            // Reclassify purchase rebates recognized by a voucher to the actual stock/expense destinations once the legal invoice arrives.
            if (inv.Kind == InvoiceKind.Purchase && offset.AlreadyRecognized > 0 && !offset.ValueApplied)
                gl.Add(new VoucherLineInput(offset.RecognitionAccountId!.Value, Side.Debit, offset.AlreadyRecognized, Description: "Bù trừ CKTM đã ghi bằng chứng từ"));
            if (offset.AccruedToClear > 0)
            {
                var sales = inv.Kind == InvoiceKind.Sales;
                gl.Add(new VoucherLineInput(offset.AccrualAccountId!.Value, sales ? Side.Debit : Side.Credit, offset.AccruedToClear, inv.PartnerId, Description: "Bù trừ trích trước theo phần quyết toán"));
                gl.Add(new VoucherLineInput(offset.RecognitionAccountId!.Value, sales ? Side.Credit : Side.Debit, offset.AccruedToClear, Description: "Hoàn nhập phần trích trước tương ứng"));
            }
        }
        gl.RemoveAll(x => x.Amount == 0);
        if (gl.Count == 0 && offset?.AlreadyRecognized > 0)
        {
            // Non-VAT legal evidence still gets an auditable balanced voucher, with no change to any balance or open item.
            gl.Add(new VoucherLineInput(offset.RecognitionAccountId!.Value, Side.Debit, offset.AlreadyRecognized, Description: "Đối chiếu CKTM đã ghi nhận"));
            gl.Add(new VoucherLineInput(offset.RecognitionAccountId.Value, Side.Credit, offset.AlreadyRecognized, Description: "Bù trừ CKTM đã ghi nhận"));
        }

        // L2: bộ phận của dòng điều chỉnh chép từ dòng hóa đơn gốc (kế thừa), đã ngừng dùng vẫn ghi sổ được.
        var v = await engine.WithInheritedCentersAsync(inv.Lines.Select(l => l.CostCenterId), () => engine.PostSystemVoucherAsync(ctx, new VoucherInput(inv.Kind == InvoiceKind.Purchase ? VoucherTypes.PurchaseInvoice : VoucherTypes.SalesInvoice, inv.InvoiceDate, inv.PostingDate,
            $"{inv.Description} ({label})", gl, SourceSystem: Source, SourceId: inv.Id.ToString())));
        inv.VoucherId = v.Id;
        inv.Status = InvoiceStatus.Posted;
        inv.PostedBy = ctx.UserId;
        inv.PostedAt = clock.UtcNow;
        inv.RowVersion++;
        await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.adjustment.post", "invoice", inv.Id.ToString(), new { inv.Number, inv.Purpose, voucher = v.Number, total }, inv.RowVersion);
        await db.SaveChangesAsync();
        return inv;
    }

    /// <summary>
    /// Kiểm tra lại ngay trước khi ghi sổ (cùng transaction): tổng theo từng dòng hóa đơn gốc của hóa đơn này cộng với mọi chứng từ điều chỉnh khác còn hiệu lực
    /// không được vượt số lượng / giá trị dòng gốc, và (hóa đơn bán) không vượt phạm vi đã duyệt. Dữ liệu nháp cũ hoặc chứng từ lập sau không lọt qua.
    /// </summary>
    private async Task RecheckAdjustmentLimitsAsync(SessionContext ctx, CommercialInvoice inv, CommercialInvoice orig)
    {
        foreach (var g in inv.Lines.GroupBy(l => l.AdjustsLineNo ?? 0))
        {
            var ol = orig.Lines.FirstOrDefault(x => x.LineNo == g.Key) ?? throw new DomainException(ErrorCodes.NotFound, $"Hóa đơn gốc không có dòng {g.Key}.");
            if (inv.Purpose == InvoicePurpose.Return)
            {
                var keys = g.Where(x => x.StockDocumentId is not null && x.StockLineNo is not null).Select(x => (x.StockDocumentId!.Value, x.StockLineNo!.Value)).ToList();
                var mine = g.Sum(x => x.StockQuantity ?? 0);
                await SalesApprovalService.EnsureReturnWithinSoldAsync(db, ctx.CompanyId, orig.Id, g.Key, mine, keys, $"Dòng gốc {g.Key}");
                if (inv.Kind == InvoiceKind.Sales)
                    await RequireAdjustmentApprovalAsync(ctx, orig.Id, g.Key, AdjustmentKind.Return, await SalesApprovalService.ReturnUsedAsync(db, orig.Id, g.Key, keys) + mine);
            }
            else if (inv.Purpose == InvoicePurpose.Discount)
            {
                var mine = g.Sum(x => x.FunctionalAmount);
                var discounted = await AdjustedAmountAsync(orig.Id, g.Key, InvoicePurpose.Discount, inv.Id);
                var others = discounted + await AdjustedAmountAsync(orig.Id, g.Key, InvoicePurpose.Return, inv.Id);
                var ceiling = ol.FunctionalAmount + await PostedIncreaseAsync(db, orig.Id, g.Key);
                if (others + mine > ceiling)
                    throw new DomainException(ErrorCodes.OverInvoiced, $"Dòng gốc {g.Key}: tổng giảm trừ {others + mine} vượt giá trị dòng hóa đơn gốc đã điều chỉnh {ceiling}.");
                // Chiết khấu theo thỏa thuận còn hiệu lực (lần quyết toán chưa hủy) đã được duyệt ở cấp thỏa thuận; mọi chiết khấu khác vẫn phải qua phê duyệt từng dòng.
                var underAgreement = await db.DiscountAgreementRunInvoices.AnyAsync(r => r.AdjustmentInvoiceId == inv.Id && db.DiscountAgreementRuns.Any(x => x.Id == r.RunId && x.VoidedAt == null))
                    || await db.DiscountSettlementInvoiceLinks.AnyAsync(r => r.AdjustmentInvoiceId == inv.Id && db.DiscountAgreementRuns.Any(x => x.Id == r.RunId && x.VoidedAt == null));
                if (inv.Kind == InvoiceKind.Sales && !underAgreement) await RequireAdjustmentApprovalAsync(ctx, orig.Id, g.Key, AdjustmentKind.Discount, discounted + mine);
            }
        }
    }

    /// <summary>
    /// Purchase adjustment lines. Return: the return issue is posted if still Draft and must be valued (monthly-average warehouses:
    /// post it and run the month's costing first); Dr AP / Cr GRNI at the issue's cost / Cr VAT input, and the gap between the
    /// purchase price and that cost to COGS [CẦN XÁC MINH]. Discount / Increase: the purchase value changes, so — as confirmed for
    /// purchase price differences — the part still in stock adjusts inventory value and the part already issued adjusts COGS;
    /// lines without stock adjust the original expense account. AP debits settle the original invoice while it is open enough.
    /// </summary>
    private async Task<List<VoucherLineInput>> PurchaseAdjustmentLinesAsync(SessionContext ctx, CommercialInvoice inv, CommercialInvoice orig,
        Func<string, Guid> role, string label, decimal? partnerNetOverride = null, bool valueApplied = false)
    {
        var original = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstAsync(i => i.Id == orig.Id);
        var itemAccounts = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).Where(i => i.InventoryAccountId != null).ToDictionaryAsync(i => i.Id, i => i.InventoryAccountId!.Value);
        var reduces = inv.Purpose != InvoicePurpose.Increase;
        var gl = new List<VoucherLineInput>();
        foreach (var l in inv.Lines.Where(_ => !valueApplied).OrderBy(x => x.LineNo))
        {
            var ol = original.Lines.Single(x => x.LineNo == l.AdjustsLineNo);
            if (inv.Purpose == InvoicePurpose.Return)
            {
                var issue = await db.StockDocuments.AsNoTracking().FirstAsync(d => d.Id == l.StockDocumentId);
                if (issue.Status == StockDocumentStatus.Draft) await stock.PostDocumentAsync(ctx, issue.Id);
                else if (issue.Status != StockDocumentStatus.Posted)
                    throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu xuất trả {issue.Number} không còn hiệu lực.");
                var movement = await db.StockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == issue.Id && m.LineNo == l.StockLineNo && m.Quantity < 0);
                var cost = -(await db.StockValuations.AsNoTracking().Where(v => v.MovementId == movement.Id && v.VoidedAt == null).Select(v => (decimal?)v.Value).FirstOrDefaultAsync()
                             ?? throw new DomainException(ErrorCodes.CostingPending,
                                 $"Phiếu xuất trả {issue.Number} chưa có giá vốn (kho bình quân cuối tháng): ghi sổ phiếu xuất, tính giá tháng rồi mới ghi sổ hóa đơn trả hàng."));
                gl.Add(new VoucherLineInput(role("GRNI"), Side.Credit, cost, orig.PartnerId, Description: l.Description ?? $"Hàng mua trả lại – giá vốn phiếu {issue.Number}"));
                var gap = l.FunctionalAmount - cost;
                if (gap != 0)
                    gl.Add(new VoucherLineInput(role("COGS"), gap > 0 ? Side.Credit : Side.Debit, Math.Abs(gap), Description: $"Chênh lệch giá mua – giá vốn hàng trả lại {issue.Number}"));
                continue;
            }
            var change = reduces ? -l.FunctionalAmount : l.FunctionalAmount;   // change of the purchase value
            if (ol.StockDocumentId is { } receiptId)
            {
                var receipt = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == receiptId);
                var rl = receipt.Lines.Single(x => x.LineNo == ol.StockLineNo);
                // Phần hàng đã xuất theo nơi nhận hàng (anh duyệt 30/12/2026), như hóa đơn mua lệch giá.
                var (split, parts) = await AdjustReceiptToIssuedAsync(ctx, receiptId, rl.LineNo, change, inv.PostingDate, inv.Id, $"{label}", role("COGS"));
                if (split.InStockPart != 0)
                    gl.Add(new VoucherLineInput(itemAccounts[rl.ItemId], split.InStockPart > 0 ? Side.Debit : Side.Credit, Math.Abs(split.InStockPart),
                        Description: $"Điều chỉnh giá trị tồn kho theo {label}"));
                gl.AddRange(IssuedLines(parts, $"hàng đã xuất theo {label}"));
            }
            else
                gl.Add(new VoucherLineInput(ol.AccountId!.Value, change > 0 ? Side.Debit : Side.Credit, Math.Abs(change), Description: l.Description ?? label, SalesContractId: ol.SalesContractId));
        }
        var vat = inv.Lines.Sum(x => x.VatAmount);
        if (vat > 0) gl.Add(new VoucherLineInput(role("VAT_INPUT"), reduces ? Side.Credit : Side.Debit, vat, Description: reduces ? "Giảm thuế GTGT đầu vào" : "Thuế GTGT đầu vào"));
        gl.InsertRange(0, reduces
            ? await PartnerLinesAsync(ctx.CompanyId, inv, role("AP_TRADE"), Side.Debit, label, null, orig.VoucherId, partnerNetOverride)
            : await PartnerLinesAsync(ctx.CompanyId, inv, role("AP_TRADE"), Side.Credit, label, orig.DueDate, null));
        return gl;
    }

    private async Task<(CommercialInvoice Invoice, CommercialInvoiceLine Line)> OriginalLineAsync(SessionContext ctx, Guid invoiceId, int lineNo,
        InvoiceKind kind = InvoiceKind.Sales)
    {
        var orig = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                   ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn gốc không tồn tại.");
        if (orig.Kind != kind || orig.Purpose != InvoicePurpose.Normal || orig.Status != InvoiceStatus.Posted)
            throw new DomainException(ErrorCodes.ValidationFailed, kind == InvoiceKind.Sales
                ? "Chỉ nhận hàng trả lại cho hóa đơn bán thường đã ghi sổ."
                : "Chỉ xuất trả hàng cho hóa đơn mua thường đã ghi sổ.");
        return (orig, orig.Lines.FirstOrDefault(l => l.LineNo == lineNo) ?? throw new DomainException(ErrorCodes.NotFound, $"Hóa đơn gốc không có dòng {lineNo}."));
    }

    /// <summary>Tổng tăng giá / sửa sai doanh thu ĐÃ GHI SỔ trên một dòng hóa đơn gốc (không tính "tăng" lý do thu hồi chiết khấu thương mại — nó chỉ hoàn lại chiết khấu đã cấp).</summary>
    internal static async Task<decimal> PostedIncreaseAsync(Hak.Data.HakDbContext database, Guid originalInvoiceId, int originalLineNo)
        => (await (from l in database.CommercialInvoiceLines.AsNoTracking() join i in database.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                   where i.AdjustsInvoiceId == originalInvoiceId && i.Purpose == InvoicePurpose.Increase && i.AdjustmentReason != InvoiceAdjustmentReason.CommercialRebate
                         && i.Status == InvoiceStatus.Posted && l.AdjustsLineNo == originalLineNo
                   select l.FunctionalAmount).ToListAsync()).Sum();

    /// <summary>Số đã trả của một dòng hóa đơn gốc ở các hóa đơn trả hàng nháp hoặc đã ghi sổ (trừ <paramref name="exclude"/>): MT kho, số lượng tính giá (BDMT), chiết khấu số tiền.</summary>
    private async Task<(decimal Mt, decimal Basis, decimal Discount)> ReturnedBeforeAsync(Guid originalInvoiceId, int originalLineNo, Guid? exclude)
    {
        var rows = await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                          where i.AdjustsInvoiceId == originalInvoiceId && i.Purpose == InvoicePurpose.Return && l.AdjustsLineNo == originalLineNo
                                && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted) && i.Id != exclude
                          select new { l.StockQuantity, l.BasisQuantity, l.DiscountAmount }).AsNoTracking().ToListAsync();
        return (rows.Sum(r => r.StockQuantity ?? 0), rows.Sum(r => r.BasisQuantity), rows.Sum(r => r.DiscountAmount));
    }

    private async Task<decimal> AdjustedAmountAsync(Guid originalInvoiceId, int originalLineNo, InvoicePurpose purpose, Guid? exclude = null)
    {
        var amount = (await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                   where i.AdjustsInvoiceId == originalInvoiceId && i.Purpose == purpose && l.AdjustsLineNo == originalLineNo
                         && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted) && i.Id != exclude
                   select l.FunctionalAmount).ToListAsync()).Sum();
        if (purpose == InvoicePurpose.Discount)
            amount -= (await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                              join ri in db.DiscountAgreementRunInvoices on i.Id equals ri.AdjustmentInvoiceId join r in db.DiscountAgreementRuns on ri.RunId equals r.Id
                              where i.AdjustsInvoiceId == originalInvoiceId && l.AdjustsLineNo == originalLineNo && i.Purpose == InvoicePurpose.Increase
                                  && i.AdjustmentReason == InvoiceAdjustmentReason.CommercialRebate && r.ParentRunId != null && r.VoidedAt == null
                                  && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted) && i.Id != exclude
                              select l.FunctionalAmount).ToListAsync()).Sum();
        return Math.Max(0, amount);
    }
}
