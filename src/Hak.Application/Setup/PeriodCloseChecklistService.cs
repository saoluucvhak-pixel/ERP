using Hak.Application.Assets;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Loans;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <param name="Severity">Blocking: sai lệch phải xử lý trước khi khóa kỳ. Confirm: còn việc dở, người khóa kỳ phải biết rõ. CarryOver: số chuyển kỳ hợp lệ (không buộc bằng 0). Ok: đạt.</param>
public sealed record CloseCheckItem(string Code, string Severity, string Title, int Count, decimal? Amount, string Detail, string Screen);

public sealed record PeriodCloseChecklist(Guid PeriodId, int PeriodNo, DateOnly From, DateOnly To, string Status, bool CanLock, IReadOnlyList<CloseCheckItem> Items, string Fingerprint);

/// <summary>Người khóa kỳ xác nhận một mục còn mở và ghi lý do.</summary>
public sealed record CloseConfirmation(string Code, string Reason);

/// <summary>
/// Bảng kiểm đóng kỳ (Đợt 5): đối chiếu kho–sổ cái, công nợ–sổ cái, tài sản–sổ cái, vay–sổ cái, xuất kho chờ tính giá, chứng từ chưa xử lý, sao kê chưa khớp. Phân biệt rõ
/// LỖI CHẶN (sai lệch số liệu) với việc cần xác nhận và khoản CHUYỂN KỲ HỢP LỆ — hàng về chưa có hóa đơn (GRNI), hàng giao chưa lập hóa đơn, tiền đang chuyển: không buộc bằng 0.
/// Chỉ đọc. Khóa kỳ theo bảng kiểm (<see cref="LockCheckedAsync"/>) từ chối khi còn lỗi chặn hoặc còn mục cần xác nhận mà chưa ghi lý do; bảng kiểm lúc khóa được lưu vào nhật ký.
/// </summary>
public sealed class PeriodCloseChecklistService(HakDbContext db, StockService stock, SettlementService settlement, AssetService assets, LoanService loans, InvoiceService invoices, SetupService setup, Hak.Application.Tax.VatOffsetService vat, Hak.Application.Audit.AuditService audit,
    Hak.Application.Advances.AdvanceService? advances = null, Hak.Application.Fx.FxService? fx = null)
{
    public async Task<PeriodCloseChecklist> ForPeriodAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.ReportView);
        var p = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(x => x.Id == periodId && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại trong công ty.");
        var (periodStart, periodEnd) = (p.StartDate, p.EndDate);
        var items = new List<CloseCheckItem>();
        void Add(string code, string severity, string title, int count, decimal? amount, string detail, string screen) => items.Add(new(code, severity, title, count, amount, detail, screen));
        static string Sev(bool bad, string severity) => bad ? severity : "Ok";

        // ---- chứng từ chưa xử lý
        var pending = await db.Vouchers.CountAsync(v => v.CompanyId == ctx.CompanyId && v.PostingDate >= periodStart && v.PostingDate <= periodEnd && (v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved));
        Add("VOUCHERS_PENDING", Sev(pending > 0, "Blocking"), "Chứng từ đã gửi duyệt hoặc đã duyệt nhưng chưa ghi sổ", pending, null, pending > 0 ? "Duyệt và ghi sổ, hoặc từ chối trước khi khóa kỳ." : "", "vouchers");
        // Dấu bảng kiểm gồm cả danh sách chứng từ (Id, phiên bản) của mục cần xác nhận: thay nháp A bằng nháp B mà số lượng không đổi thì vẫn phải xác nhận lại (quyết định 10).
        var keys = new Dictionary<string, IReadOnlyList<string>>();
        static List<string> Keys(IEnumerable<(Guid Id, long Version)> rows) => rows.Select(r => $"{r.Id:N}:{r.Version}").Order(StringComparer.Ordinal).ToList();
        var draftKeys = Keys((await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.PostingDate >= periodStart && v.PostingDate <= periodEnd && v.Status == VoucherStatus.Draft)
            .Select(v => new { v.Id, v.RowVersion }).ToListAsync()).Select(v => (v.Id, v.RowVersion)));
        var drafts = draftKeys.Count; keys["VOUCHERS_DRAFT"] = draftKeys;
        Add("VOUCHERS_DRAFT", Sev(drafts > 0, "Confirm"), "Chứng từ nháp trong kỳ", drafts, null, drafts > 0 ? "Sau khi khóa kỳ không ghi sổ được vào kỳ này; ghi sổ hoặc hủy nháp." : "", "vouchers");
        var stockKeys = Keys((await db.StockDocuments.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.PostingDate >= periodStart && d.PostingDate <= periodEnd && d.Status == StockDocumentStatus.Draft)
            .Select(d => new { d.Id, d.RowVersion }).ToListAsync()).Select(d => (d.Id, d.RowVersion)));
        var stockDrafts = stockKeys.Count; keys["STOCK_DRAFT"] = stockKeys;
        Add("STOCK_DRAFT", Sev(stockDrafts > 0, "Confirm"), "Phiếu kho nháp trong kỳ", stockDrafts, null, stockDrafts > 0 ? "Phiếu nháp chưa tác động kho và sổ cái." : "", "stock");
        var invoiceKeys = Keys((await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.PostingDate >= periodStart && i.PostingDate <= periodEnd && i.Status == InvoiceStatus.Draft)
            .Select(i => new { i.Id, i.RowVersion }).ToListAsync()).Select(i => (i.Id, i.RowVersion)));
        var invoiceDrafts = invoiceKeys.Count; keys["INVOICE_DRAFT"] = invoiceKeys;
        Add("INVOICE_DRAFT", Sev(invoiceDrafts > 0, "Confirm"), "Hóa đơn nháp trong kỳ", invoiceDrafts, null, invoiceDrafts > 0 ? "Hóa đơn nháp chưa vào công nợ, thuế và sổ cái." : "", "trade");

        // ---- tạm ứng: chứng từ chi, quyết toán, thu hoàn ứng, chi bổ sung còn nháp trong kỳ; khoản quá hạn quyết toán ở cuối kỳ
        var advanceKeys = Keys((await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.SourceSystem == Hak.Application.Advances.AdvanceService.Source && v.PostingDate >= periodStart && v.PostingDate <= periodEnd
                                                              && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved))
            .Select(v => new { v.Id, v.RowVersion }).ToListAsync()).Select(v => (v.Id, v.RowVersion)));
        var advanceDrafts = advanceKeys.Count; keys["ADVANCE_DRAFTS"] = advanceKeys;
        Add("ADVANCE_DRAFTS", Sev(advanceDrafts > 0, "Confirm"), "Chứng từ tạm ứng, quyết toán tạm ứng chưa ghi sổ", advanceDrafts, null,
            advanceDrafts > 0 ? "Còn phiếu chi tạm ứng, chứng từ quyết toán, phiếu thu hoàn ứng hoặc chi bổ sung chưa ghi sổ trong kỳ: số dư TK tạm ứng cuối kỳ chưa phản ánh các khoản này." : "", "advances");
        if (advances is not null)
        {
            var (overdueCount, overdueAmount) = await advances.OverdueAsync(ctx.CompanyId, periodEnd);
            Add("ADVANCE_OVERDUE", Sev(overdueCount > 0, "Confirm"), "Tạm ứng quá hạn quyết toán ở cuối kỳ", overdueCount, overdueCount > 0 ? overdueAmount : null,
                overdueCount > 0 ? "Nhân viên còn giữ tiền tạm ứng quá hạn quyết toán: đôn đốc quyết toán, thu hồi hoặc trừ lương; xác nhận lý do nếu vẫn khóa kỳ." : "", "advances");
        }

        // ---- kho – sổ cái, định giá chờ
        var inventory = await stock.ReconcileAsync(ctx, periodEnd);
        // Cùng quy tắc với trung tâm đối chiếu: phần chênh đúng bằng giá xuất bình quân cuối tháng đã tính mà bút toán ghi ngày cuối kỳ là chênh do thời điểm, không phải sai lệch.
        var invDiff = inventory.Where(r => r.Difference - r.UnpostedCostingValue != 0).ToList();
        Add("INVENTORY_GL", Sev(invDiff.Count > 0, "Blocking"), "Giá trị kho khớp sổ cái", invDiff.Count, invDiff.Sum(r => Math.Abs(r.Difference - r.UnpostedCostingValue)),
            string.Join("; ", invDiff.Select(r => $"TK {r.AccountCode}: kho {(r.StockValue - r.UnpostedCostingValue).Vn()} ≠ sổ {r.LedgerBalance.Vn()}, chênh {(r.Difference - r.UnpostedCostingValue).Vn()}"
                + (r.UnpostedCostingValue != 0 ? $" (ngoài {r.UnpostedCostingValue.Vn()} giá bình quân cuối tháng chờ hạch toán)" : ""))), "stock");
        // Bút toán ghi thẳng vào TK kho trong kỳ không qua phiếu kho: dù số dư cuối khớp vẫn cần xác minh; Cảnh báo kèm lý do, không chặn (quyết định 11, 14).
        var invAccounts = inventory.Select(r => r.AccountId).ToList();
        var direct = invAccounts.Count == 0 ? [] : await DirectPostings.Query(db, ctx.CompanyId, invAccounts, periodStart, periodEnd).ToListAsync();
        Add("INVENTORY_DIRECT", Sev(direct.Count > 0, "Confirm"), "Bút toán vào TK kho không có phiếu kho", direct.Count, direct.Count > 0 ? direct.Sum(d => Math.Abs(d.Signed)) : null,
            direct.Count > 0 ? $"Chứng từ: {string.Join(", ", direct.Select(d => d.Number).Distinct().Order(StringComparer.Ordinal).Take(10))}{(direct.Select(d => d.Number).Distinct().Count() > 10 ? " và các chứng từ khác" : "")}. Xác minh ở màn Đối chiếu dữ liệu." : "", "reconciliation");
        keys["INVENTORY_DIRECT"] = direct.Select(d => d.LineId.ToString("N")).Order(StringComparer.Ordinal).ToList();
        // Đếm phiếu và dòng; số lượng ghi theo từng vật tư và đơn vị, không cộng tấn với cái, không đặt vào cột tiền.
        var pendingIssues = await stock.PendingIssuesAsync(ctx.CompanyId, periodEnd);
        var pendingDocs = pendingIssues.Select(p => p.DocumentId).Distinct().Count();
        var byItem = pendingIssues.GroupBy(p => (p.ItemCode, p.Unit)).OrderBy(g => g.Key.ItemCode, StringComparer.Ordinal)
            .Select(g => $"{g.Key.ItemCode} {g.Sum(x => x.Quantity).Vn()} {g.Key.Unit}").ToList();
        Add("COSTING_PENDING", Sev(pendingIssues.Count > 0, "Blocking"), "Xuất kho chờ tính giá (bình quân cuối tháng)", pendingDocs, null,
            pendingIssues.Count > 0 ? $"Còn {pendingDocs} phiếu, {pendingIssues.Count} dòng chưa có giá vốn ({string.Join("; ", byItem.Take(10))}{(byItem.Count > 10 ? $"; và {byItem.Count - 10} vật tư khác" : "")}); tính giá kỳ trước khi khóa." : "", "stock");

        // ---- công nợ, tài sản, vay – sổ cái
        var sub = await settlement.ReconcileAsync(ctx, periodEnd);
        // Số tiền như trung tâm: chênh số dư theo trị tuyệt đối cộng phần phân bổ vượt (phân bổ vượt không làm lệch số dư nên không cộng trùng).
        Add("SUBLEDGER_GL", Sev(!sub.IsReconciled, "Blocking"), "Sổ chi tiết công nợ khớp sổ cái", sub.Rows.Count, sub.Rows.Count > 0 ? sub.Rows.Sum(r => Math.Abs(r.Difference) + r.Overallocated) : null,
            string.Join("; ", sub.Rows.Take(5).Select(r => $"TK {r.AccountCode}: {(r.Overallocated != 0 ? $"phân bổ vượt {r.Overallocated.Vn()}" : r.Issue ?? $"chi tiết {r.SubledgerBalance.Vn()} ≠ sổ {r.LedgerBalance.Vn()}, chênh {r.Difference.Vn()}")}"))
            + (sub.Rows.Count > 5 ? $"; và {sub.Rows.Count - 5} dòng khác" : ""), "arap");
        var assetAll = await assets.ReconcileAsync(ctx, periodEnd);
        var assetRows = assetAll.Where(r => !r.NoCards && r.Difference != 0).ToList();
        var noCard = assetAll.Where(r => r.NoCards && r.LedgerBalance != 0).ToList();
        // Tài khoản tài sản có số dư mà chưa có thẻ: Cảnh báo, không chặn; người khóa kỳ ghi lý do (quyết định 13, 14).
        Add("ASSET_NO_CARD", Sev(noCard.Count > 0, "Confirm"), "Tài khoản tài sản có số dư nhưng chưa có thẻ", noCard.Count, noCard.Count > 0 ? noCard.Sum(r => Math.Abs(r.LedgerBalance)) : null,
            string.Join("; ", noCard.Select(r => $"TK {r.AccountCode} ({r.Kind}): số dư {r.LedgerBalance.Vn()}")), "depreciation");
        Add("ASSET_GL", Sev(assetRows.Count > 0, "Blocking"), "Thẻ tài sản / CCDC khớp sổ cái", assetRows.Count, assetRows.Sum(r => Math.Abs(r.Difference)),
            string.Join("; ", assetRows.Select(r => $"TK {r.AccountCode} ({r.Kind}): thẻ {r.RegisterBalance.Vn()} ≠ sổ {r.LedgerBalance.Vn()}, chênh {(r.RegisterBalance - r.LedgerBalance).Vn()}")), "depreciation");
        var outsideLoans = await loans.OutsideContractsAsync(ctx, periodEnd);
        Add("LOAN_UNLINKED", Sev(outsideLoans.Count > 0, "Confirm"), "Số dư tài khoản vay chưa gắn khế ước", outsideLoans.Count, outsideLoans.Count > 0 ? outsideLoans.Sum(r => Math.Abs(r.Balance)) : null,
            string.Join("; ", outsideLoans.Select(r => $"TK {r.AccountCode}, {r.PartnerCode ?? "không có đối tượng"}: {r.Balance.Vn()}")), "loans");
        var loanRows = (await loans.ReconcileAsync(ctx, periodEnd)).Where(r => r.Difference != 0).ToList();
        Add("LOAN_GL", Sev(loanRows.Count > 0, "Blocking"), "Sổ vay khớp sổ cái", loanRows.Count, loanRows.Sum(r => Math.Abs(r.Difference)),
            string.Join("; ", loanRows.Select(r => r.Describe())), "loans");

        // ---- sao kê ngân hàng
        var unmatched = await (from l in db.BankStatementLines join st in db.BankStatements on l.StatementId equals st.Id
                               where st.CompanyId == ctx.CompanyId && l.TransactionDate >= periodStart && l.TransactionDate <= periodEnd && l.Status != StatementLineStatus.Matched select l.Id).CountAsync();
        Add("BANK_UNMATCHED", Sev(unmatched > 0, "Confirm"), "Dòng sao kê chưa khớp sổ", unmatched, null, unmatched > 0 ? "Đối chiếu ngân hàng là bước riêng; còn dòng chưa khớp (kể cả phí, lãi chờ xử lý)." : "", "bank");
        // Chi ngoại tệ đã ghi sổ mà giá bình quân đổi do chứng từ ghi lùi ngày: vẫn cho khóa kỳ, người khóa xác nhận kèm lý do, không tự sửa phiếu đã ghi (quyết định 17).
        var shifts = await Hak.Application.Fx.FxPaymentService.AverageShiftsAsync(db, ctx.CompanyId, periodStart, periodEnd);
        Add("FX_AVERAGE_SHIFT", Sev(shifts.Count > 0, "Confirm"), "Chi ngoại tệ lệch giá bình quân do chứng từ ghi lùi ngày", shifts.Count, shifts.Count > 0 ? shifts.Sum(x => Math.Abs(x.Difference)) : null,
            shifts.Count > 0 ? $"{string.Join("; ", shifts.Take(10).Select(x => $"{x.VoucherNumber} TK {x.AccountCode} {x.Foreign.Vn(2)} {x.Currency}: đã ghi {x.Booked.Vn()}, theo thứ tự đúng {x.Expected.Vn()}"))}{(shifts.Count > 10 ? $"; và {shifts.Count - 10} phiếu khác" : "")}. Xử lý theo quy trình duyệt (đảo và lập lại, hoặc ghi lý do)." : "", "fx");
        keys["FX_AVERAGE_SHIFT"] = shifts.Select(x => $"{x.VoucherId:N}:{x.Expected}").Order(StringComparer.Ordinal).ToList();
        // Tài khoản tiền gửi có phát sinh trong kỳ mà sao kê chưa phủ đến cuối kỳ: không chặn (khoản chuyển kỳ hợp lệ vẫn có), người khóa kỳ xác nhận kèm lý do (quyết định 7, 8).
        var bankCodes = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.CashKind == CashKind.Bank).ToDictionaryAsync(a => a.Id, a => a.Code);
        var bankActive = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.PostingDate >= periodStart && l.PostingDate <= periodEnd && bankCodes.Keys.Contains(l.AccountId))
            .Select(l => l.AccountId).Distinct().ToListAsync();
        var coveredTo = await db.BankStatements.AsNoTracking().Where(b => b.CompanyId == ctx.CompanyId && b.FromDate <= periodEnd).GroupBy(b => b.BankAccountId)
            .Select(g => new { g.Key, To = g.Max(b => b.ToDate) }).ToDictionaryAsync(x => x.Key, x => x.To);
        var shortBanks = bankActive.Where(a => !coveredTo.TryGetValue(a, out var t) || t < periodEnd).OrderBy(a => bankCodes[a], StringComparer.Ordinal)
            .Select(a => coveredTo.TryGetValue(a, out var t) ? $"TK {bankCodes[a]} (sao kê đến {t.Vn()})" : $"TK {bankCodes[a]} (chưa có sao kê)").ToList();
        Add("BANK_STATEMENT_MISSING", Sev(shortBanks.Count > 0, "Confirm"), "Tài khoản tiền gửi thiếu sao kê đến cuối kỳ", shortBanks.Count, null,
            shortBanks.Count > 0 ? $"Có phát sinh trong kỳ nhưng sao kê chưa đến {periodEnd.Vn()}: {string.Join("; ", shortBanks)}. Nhập sao kê, hoặc ghi lý do nếu vẫn khóa kỳ." : "", "bank");

        // ---- chuyển kỳ hợp lệ: không buộc bằng 0
        var grniAccount = (await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "GRNI"))?.AccountId;
        if (grniAccount is { } gid)
        {
            var grni = -(await db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == gid && l.PostingDate <= periodEnd)
                .GroupBy(l => l.Side).Select(g => new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync()).Sum(x => (int)x.Key * x.T);
            Add("GRNI_CARRYOVER", grni != 0 ? "CarryOver" : "Ok", "Hàng về chưa có hóa đơn (GRNI)", grni != 0 ? 1 : 0, grni, grni != 0 ? "Chuyển kỳ hợp lệ: chờ hóa đơn của nhà cung cấp. Không buộc bằng 0." : "", "procurement");
        }
        var undelivered = (await invoices.UninvoicedAsync(ctx, InvoiceKind.Sales, periodEnd)).Count;
        Add("DELIVERED_NOT_INVOICED", undelivered > 0 ? "CarryOver" : "Ok", "Hàng đã giao chưa lập hóa đơn", undelivered, null, undelivered > 0 ? "Chuyển kỳ hợp lệ nếu đúng điều khoản; theo dõi để lập hóa đơn." : "", "trade");
        var inTransit = await db.PaymentOrders.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId && (o.Status == PaymentOrderStatus.SentToBank || o.Status == PaymentOrderStatus.ExecutedByBank)).ToListAsync();
        Add("PAYMENTS_IN_TRANSIT", inTransit.Count > 0 ? "CarryOver" : "Ok", "Lệnh chi đã gửi ngân hàng, chưa ghi sổ", inTransit.Count, inTransit.Where(o => o.Currency is null).Sum(o => o.Amount),
            inTransit.Count == 0 ? "" : "Tiền đang đi: chuyển kỳ hợp lệ." + string.Concat(inTransit.Where(o => o.Currency is not null).GroupBy(o => o.Currency).Select(g => $" Ngoài ra {g.Sum(o => o.Amount).Vn(2)} {g.Key}.")), "bank");

        // ---- việc cuối kỳ chưa làm (cần xác nhận, không chặn): khấu hao, lãi vay, khấu trừ GTGT, kết chuyển — mỗi mục dẫn tới màn hình để xử lý
        var cid = ctx.CompanyId;
        if (await db.LongTermAssets.AnyAsync(a => a.CompanyId == cid && a.Status == Hak.Domain.Assets.AssetStatus.Active))
        {
            var done = await db.DepreciationRuns.AnyAsync(r => r.CompanyId == cid && r.Status == Hak.Domain.Assets.DepreciationRunStatus.Active && r.PeriodEnd >= periodEnd);
            Add("DEPRECIATION_RUN", Sev(!done, "Confirm"), "Khấu hao / phân bổ kỳ này đã chạy", done ? 0 : 1, null, done ? "" : "Còn thẻ tài sản / CCDC đang dùng nhưng chưa có lần chạy khấu hao / phân bổ phủ kỳ này.", "depreciation");
        }
        if (await db.DeferredSchedules.AnyAsync(s => s.CompanyId == cid && s.Status == Hak.Domain.Management.DeferredScheduleStatus.Active))
        {
            var (due, amount) = await Hak.Application.Management.DeferredScheduleService.PendingAsync(db, cid, periodEnd);
            Add("DEFERRED_SCHEDULE", Sev(due > 0, "Confirm"), "Doanh thu nhận trước, chi phí trả trước kỳ này đã phân bổ", due, due > 0 ? amount : null, due > 0 ? $"Còn {due} khoản đang hiệu lực đến hạn phân bổ {amount.Vn()} chưa ghi sổ. Chạy phân bổ kỳ này, hoặc xác nhận nếu để kỳ sau." : "", "deferred");
        }
        if (await db.LoanContracts.AnyAsync(l => l.CompanyId == cid && l.Status == Hak.Domain.Loans.LoanStatus.Active))
        {
            var done = await db.LoanInterestRuns.AnyAsync(r => r.CompanyId == cid && r.Status == Hak.Domain.Loans.LoanRunStatus.Active && r.PeriodEnd >= periodEnd);
            Add("LOAN_INTEREST_RUN", Sev(!done, "Confirm"), "Lãi vay kỳ này đã trích", done ? 0 : 1, null, done ? "" : "Còn khế ước vay đang hiệu lực nhưng chưa có lần trích lãi phủ kỳ này.", "loans");
        }
        await VatOffsetItemAsync(ctx, p, Add);
        // Giá thành: tài khoản dở dang của đối tượng tính giá còn số dư mà kỳ chưa tính giá thành thực tế.
        var wipObjects = await db.CostObjects.AsNoTracking().Where(c => c.CompanyId == cid && !db.ProductionCostRuns.Any(r => r.CostObjectId == c.Id && r.Status == Hak.Domain.Production.ProductionRunStatus.Active && r.PeriodEnd >= periodEnd))
            .Select(c => new { c.Code, c.WipAccountId }).ToListAsync();
        if (wipObjects.Count > 0)
        {
            var wipIds = wipObjects.Select(c => c.WipAccountId).ToList();
            var wip = (await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == cid && wipIds.Contains(l.AccountId) && l.PostingDate <= periodEnd).GroupBy(l => new { l.AccountId, l.Side })
                .Select(g => new { g.Key.AccountId, g.Key.Side, T = g.Sum(x => x.Amount) }).ToListAsync()).GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => (int)x.Side * x.T));
            var openWip = wipObjects.Where(c => wip.GetValueOrDefault(c.WipAccountId) != 0).ToList();
            Add("PRODUCTION_COST", Sev(openWip.Count > 0, "Confirm"), "Giá thành kỳ này đã tính", openWip.Count, openWip.Sum(c => wip[c.WipAccountId]),
                openWip.Count > 0 ? $"Còn chi phí dở dang chưa tính giá thành: {string.Join(", ", openWip.Select(c => c.Code))}. Nếu toàn bộ là dở dang cuối kỳ thì xác nhận." : "", "production");
        }
        // Đánh giá lại ngoại tệ khi lập báo cáo tài chính năm: chỉ nhắc ở kỳ cuối năm tài chính.
        if (await db.FiscalYears.AnyAsync(f => f.CompanyId == cid && f.EndDate == periodEnd)
            && await db.JournalLines.AnyAsync(l => l.CompanyId == cid && l.PostingDate <= periodEnd && l.ForeignAmount != null && l.ForeignAmount != 0))
        {
            var done = await db.FxRevaluationRuns.AnyAsync(r => r.CompanyId == cid && r.Status == Hak.Domain.Fx.FxRunStatus.Active && r.RevaluationDate == periodEnd);
            // Lần chạy đã cũ (có chứng từ ngoại tệ ghi sau đó): xác nhận kèm lý do, không chặn; xử lý bằng chạy bổ sung phần chênh cùng ngày (quyết định 18).
            var stale = done && fx is not null ? await fx.StalenessAsync(ctx, periodEnd) : null;
            if (stale is { Stale: true })
                Add("FX_REVALUATION", "Confirm", "Đánh giá lại ngoại tệ cuối năm đã chạy", 1, stale.Pending is { } pend ? Math.Abs(pend) : null,
                    stale.Problem is { } why ? $"Không kiểm lại được lần đánh giá lại ngày {periodEnd.Vn()}: {why} Xem lại ở màn Ngoại tệ."
                    : stale.NewCurrencies.Count > 0 ? $"Lần đánh giá lại ngày {periodEnd.Vn()} đã cũ: sổ có số dư {string.Join(", ", stale.NewCurrencies)} mà lần đó chưa nhập tỷ giá. {Hak.Application.Fx.FxService.RerunGuide(periodEnd)} Hoặc ghi lý do."
                    : $"Lần đánh giá lại ngày {periodEnd.Vn()} đã cũ: có chứng từ ngoại tệ ghi sau lần chạy, còn chênh {stale.Pending!.Value.Vn()} chưa đánh giá. Chạy bổ sung phần chênh cùng ngày với cùng tỷ giá, hoặc ghi lý do.", "fx");
            else
                Add("FX_REVALUATION", Sev(!done, "Confirm"), "Đánh giá lại ngoại tệ cuối năm đã chạy", done ? 0 : 1, null, done ? "" : "Sổ có phát sinh ngoại tệ nhưng chưa đánh giá lại tại ngày cuối năm tài chính.", "fx");
        }
        // Hóa đơn điện tử phát hành từ HAK trong kỳ: còn chờ nhà cung cấp, bị từ chối, hoặc đã phát hành nhưng chưa ghi sổ được thì kỳ không đóng được (sổ và hệ thống HĐĐT sẽ lệch).
        if (await db.EInvoiceDocuments.AnyAsync(d => d.CompanyId == cid && d.InvoiceId != null))
        {
            var stuck = await db.EInvoiceDocuments.CountAsync(d => d.CompanyId == cid && d.InvoiceId != null && d.IssueDate >= periodStart && d.IssueDate <= periodEnd
                && (d.Status == Hak.Domain.Tax.EInvoiceDocStatus.Issuing || d.Status == Hak.Domain.Tax.EInvoiceDocStatus.Rejected || d.PostError != null));
            Add("EINVOICE_PENDING", Sev(stuck > 0, "Blocking"), "Hóa đơn điện tử đã xử lý xong (không chờ, không bị từ chối, đã ghi sổ)", stuck, null,
                stuck == 0 ? "" : $"{stuck} hóa đơn điện tử của kỳ còn chờ nhà cung cấp, bị từ chối hoặc đã phát hành nhưng chưa ghi sổ: xử lý ở màn Hóa đơn điện tử.", "einvoice");
        }
        // Thông báo 01/TB-RSĐT của cơ quan thuế chưa phản hồi: nhắc (không chặn cứng), quá hạn thì ghi rõ.
        var pendingRisk = await db.EInvoiceRiskNotices.AsNoTracking().Where(n => n.CompanyId == cid && n.Status == Hak.Domain.Tax.RiskNoticeStatus.Received).Select(n => n.ResponseDeadline).ToListAsync();
        if (pendingRisk.Count > 0)
        {
            var overdue = pendingRisk.Count(d => d is { } x && x < periodEnd);
            Add("EINVOICE_RISK_NOTICE", Sev(true, "Confirm"), "Thông báo 01/TB-RSĐT của cơ quan thuế đã phản hồi", pendingRisk.Count, null,
                $"{pendingRisk.Count} thông báo chưa phản hồi" + (overdue > 0 ? $", trong đó {overdue} thông báo có hạn phản hồi trước ngày cuối kỳ" : "") + ": xử lý ở màn Hóa đơn điện tử › Thông báo của cơ quan thuế.", "einvoice");
        }
        // Kết chuyển: chưa có quy tắc, chưa lập, nháp, đã ghi nhưng có phát sinh thêm, và không phát sinh là các trạng thái khác nhau.
        var cls = await Hak.Application.Rules.ClosingService.StateAsync(db, cid, p);
        var (closingOk, closingText) = cls switch
        {
            { ErrorCode: ErrorCodes.RuleMissing } => (false, "Chưa có bộ quy tắc kết chuyển hiệu lực cho kỳ này; khai ở Thiết lập › Hạch toán tự động, hoặc xác nhận nếu công ty chưa kết chuyển ở kỳ này."),
            { Error: { } e } => (false, e),
            { VoucherStatus: null, ResidualCount: 0 } => (true, "Đã kiểm tra, không phát sinh số cần kết chuyển."),
            { VoucherStatus: null } => (false, "Kỳ chưa có chứng từ kết chuyển (làm sau khi các bút toán điều chỉnh xong)."),
            { VoucherStatus: VoucherStatus.Posted, ResidualCount: 0 } => (true, $"Đã ghi sổ {cls.VoucherNumber}."),
            { VoucherStatus: VoucherStatus.Posted } => (false, $"Đã kết chuyển bằng {cls.VoucherNumber} nhưng sau đó có thêm phát sinh; đảo chứng từ này rồi kết chuyển lại."),
            _ => (false, $"Chứng từ {cls.VoucherNumber} chưa ghi sổ."),
        };
        Add("CLOSING_VOUCHER", Sev(!closingOk, "Confirm"), "Chứng từ kết chuyển cuối kỳ đã ghi sổ", closingOk ? 0 : 1, closingOk ? null : cls.Residual, closingText, "periods");
        if (await Hak.Application.Rules.YearResultTransferService.CheckAsync(db, p) is { } yearResult)
            Add("YEAR_RESULT", Sev(!yearResult.Done, "Confirm"), "Lãi, lỗ năm trước đã chuyển sang lũy kế (4212 sang 4211)", yearResult.Done ? 0 : 1, yearResult.Done ? null : yearResult.Balance, yearResult.Message, "periods");

        if (await ConsignmentService.HalfPostedAsync(db, ctx.CompanyId, periodEnd) is { Total: > 0 } agents)
        {
            string List(bool missingCost, string text) => agents.Half.Where(h => h.MissingCost == missingCost).Select(h => h.Number).ToList() is { Count: > 0 } n ? $"{text}: {string.Join(", ", n.Take(5))}{(n.Count > 5 ? $" và {n.Count - 5} bảng khác" : "")}. " : "";
            Add("CONSIGNMENT_HALF", Sev(agents.Half.Count > 0, "Confirm"), "Hàng gửi đại lý đã bán ghi đủ doanh thu và giá vốn", agents.Half.Count, null,
                agents.Half.Count == 0 ? "" : (List(true, "Đã ghi doanh thu, chưa ghi giá vốn") + List(false, "Đã ghi giá vốn, chưa ghi doanh thu") + "Doanh thu và giá vốn của cùng số hàng phải ghi trong cùng kỳ; lập nốt ở bảng 01-BH."), "salesforms");
        }

        var blocking = items.Count(i => i.Severity == "Blocking");
        return new PeriodCloseChecklist(p.Id, p.PeriodNo, periodStart, periodEnd, p.Status.ToString(), blocking == 0 && p.Status == PeriodStatus.Open, items, Fingerprint(items, keys));
    }

    private async Task VatOffsetItemAsync(SessionContext ctx, AccountingPeriod p, Action<string, string, string, int, decimal?, string, string> add)
    {
        const string title = "Khấu trừ thuế GTGT cuối kỳ đã ghi sổ";
        var quarterly = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.VatQuarterly).FirstAsync();
        if (quarterly == true && p.EndDate.Month % 3 != 0) { add("VAT_OFFSET", "Ok", title, 0, null, "Công ty khấu trừ theo quý: chưa đến tháng cuối quý.", "vat"); return; }
        try
        {
            var preview = await vat.PreviewAsync(ctx, p.Id, quarterly: quarterly == true);
            var (_, live) = await Hak.Application.Common.SourceKeys.ResolveAsync(db, ctx.CompanyId, Hak.Application.Tax.VatOffsetService.SourceSystem, preview.PeriodId.ToString());
            var ok = preview.OffsetAmount == 0;
            var text = (live?.Status, ok) switch
            {
                (null, true) => "Đã kiểm tra, không có số cần khấu trừ.",
                (null, false) => "Chưa có chứng từ khấu trừ của kỳ." + (quarterly is null ? " Nếu công ty kê khai theo quý thì chọn kỳ quý ở màn Thuế GTGT › Khấu trừ." : ""),
                (VoucherStatus.Posted, true) => $"Đã ghi sổ {live!.Number}.",
                (VoucherStatus.Posted, false) => $"Đã khấu trừ bằng {live!.Number} nhưng sau đó có thêm phát sinh; đảo chứng từ này rồi lập lại.",
                _ => $"Chứng từ {live!.Number} chưa ghi sổ.",
            };
            if (live is not null && live.Status != VoucherStatus.Posted) ok = false;
            add("VAT_OFFSET", ok ? "Ok" : "Confirm", title, ok ? 0 : 1, preview.OffsetAmount, text, "vat");
        }
        catch (DomainException e) when (e.Code == ErrorCodes.RuleMissing)
        {
            // Chưa ánh xạ tài khoản thuế: chỉ bỏ qua khi kỳ thật sự không có thuế trên hóa đơn.
            var taxed = await db.CommercialInvoices.CountAsync(i => i.CompanyId == ctx.CompanyId && i.Status == InvoiceStatus.Posted && i.PostingDate >= p.StartDate && i.PostingDate <= p.EndDate && i.Lines.Any(l => l.VatAmount != 0));
            add("VAT_OFFSET", taxed > 0 ? "Confirm" : "Ok", title, taxed, null, taxed > 0 ? $"{taxed} hóa đơn có thuế nhưng không tính được số khấu trừ: {e.Message}" : "Không áp dụng: chưa khai tài khoản thuế và kỳ không có hóa đơn có thuế.", "vat");
        }
        catch (DomainException e) { add("VAT_OFFSET", "Confirm", title, 1, null, $"Không kiểm tra được: {e.Message}", "vat"); }
    }

    private static string Fingerprint(IEnumerable<CloseCheckItem> items, IReadOnlyDictionary<string, IReadOnlyList<string>> keys) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
        items.Where(i => i.Severity != "Ok").Select(i => new { i.Code, i.Severity, i.Count, Amount = i.Amount?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), i.Detail, Keys = keys.GetValueOrDefault(i.Code) }))))[..32];

    /// <summary>
    /// Khóa kỳ theo bảng kiểm: không còn lỗi chặn, và mỗi mục cần xác nhận đều có lý do. Bảng kiểm chạy lại và khóa trong CÙNG một giao dịch ghi (khóa ghi duy nhất của SQLite / PostgreSQL),
    /// nên không chứng từ nào ghi sổ chen giữa lúc kiểm và lúc khóa.
    /// </summary>
    /// <param name="fingerprint">Dấu của bảng kiểm người khóa đã xem; khác bảng kiểm hiện tại thì phải xem lại.</param>
    public async Task LockCheckedAsync(SessionContext ctx, Guid periodId, IReadOnlyList<CloseConfirmation>? confirmations = null, string? fingerprint = null)
    {
        ctx.Require(Permissions.PeriodLock);
        await db.InTransactionAsync(async () =>
        {
            var list = await ForPeriodAsync(ctx, periodId);
            if (list.Status == nameof(PeriodStatus.Locked)) return;
            var blocking = list.Items.Where(i => i.Severity == "Blocking").ToList();
            if (blocking.Count > 0)
                throw new DomainException(ErrorCodes.PeriodHasPending, $"Bảng kiểm đóng kỳ còn {blocking.Count} lỗi chặn: {string.Join("; ", blocking.Select(b => b.Title))}.");
            if (fingerprint is not null && fingerprint != list.Fingerprint)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Bảng kiểm đóng kỳ đã thay đổi sau khi xem; mở lại bảng kiểm, xem các mục còn mở rồi khóa.");
            var reasons = (confirmations ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Reason)).GroupBy(c => c.Code).ToDictionary(g => g.Key, g => g.First().Reason.Trim());
            var unanswered = list.Items.Where(i => i.Severity == "Confirm" && !reasons.ContainsKey(i.Code)).ToList();
            if (unanswered.Count > 0)
                throw new DomainException(ErrorCodes.ReasonRequired, $"Còn {unanswered.Count} mục cần xác nhận kèm lý do trước khi khóa kỳ: {string.Join("; ", unanswered.Select(i => i.Title))}.");
            await audit.AppendAsync(ctx.CompanyId, ctx, "period.lock_checklist", "accounting_period", periodId.ToString(),
                new { list.PeriodNo, list.From, list.To, list.Fingerprint, items = list.Items.Select(i => new { i.Code, i.Severity, i.Title, i.Count, i.Amount, i.Detail, reason = reasons.GetValueOrDefault(i.Code) }) });
            await setup.LockPeriodAsync(ctx, periodId);
        });
    }
}
