using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reconciliation;

/// <summary>Một chứng từ số dư đầu kỳ: số, ngày, trạng thái, tổng Nợ.</summary>
public sealed record OpeningVoucherInfo(Guid Id, string Number, DateOnly PostingDate, string Status, decimal Debit);

/// <summary>Đợt chuyển số dùng làm tổng kiểm soát cho ngày cắt.</summary>
public sealed record OpeningBatchInfo(Guid Id, string Code, int Version, string Status, bool NoOpening, string? NoOpeningReason, DateTime? CheckedAt);

/// <summary>
/// Kết quả đối chiếu số dư ban đầu tại ngày cắt dữ liệu <see cref="Cutoff"/> (null: chưa có chứng từ số dư đầu kỳ và người dùng chưa chọn ngày).
/// <see cref="State"/>: <see cref="OpeningReconcileState"/>; không kết luận "đã đối chiếu" chỉ vì đã có chứng từ số dư đầu kỳ.
/// </summary>
public sealed record OpeningReconcileReport(DateOnly? Cutoff, string Currency, IReadOnlyList<OpeningVoucherInfo> OpeningVouchers, int Matched, int Warnings, int Differences, IReadOnlyList<ReconcileItem> Items,
    string State = OpeningReconcileState.NotApplicable, OpeningBatchInfo? Batch = null);

/// <summary>Bốn trạng thái tách riêng của đối chiếu số dư ban đầu.</summary>
public static class OpeningReconcileState
{
    /// <summary>Chưa áp dụng: chưa khai đợt chuyển số và chưa có chứng từ, phiếu số dư đầu kỳ nào.</summary>
    public const string NotApplicable = "NotApplicable";
    /// <summary>Chưa đủ dữ liệu: có số đầu kỳ nhưng chưa khai đợt hoặc thiếu tổng kiểm soát, chứng từ chưa ghi sổ; không suy ra là khớp.</summary>
    public const string InsufficientData = "InsufficientData";
    public const string Difference = "Difference";
    public const string Reconciled = "Reconciled";

    public static string Vietnamese(string state) => state switch
    {
        NotApplicable => "Chưa áp dụng", InsufficientData => "Chưa đủ dữ liệu", Difference => "Có chênh lệch", Reconciled => "Đã đối chiếu", _ => state,
    };
}

/// <summary>
/// Đối chiếu số dư ban đầu (rà soát nhập liệu giai đoạn 3): cùng ngày cắt, cùng công ty, cùng đơn vị tiền; sổ cái đầu kỳ so với công nợ đối tác, ngoại tệ, kho, tài sản, chi phí trả trước,
/// tạm ứng, vay và quỹ tại ngày cắt; tài khoản trung gian của tồn kho đầu kỳ phải về 0, nếu không là tồn kho bị tính hai lần hoặc còn thiếu phiếu.
/// CHỈ ĐỌC: không sửa, không lập chứng từ. Phần sổ chi tiết so với sổ cái dùng lại các mục của <see cref="ReconciliationCenterService"/> chạy tại ngày cắt, nên không có công thức thứ hai.
/// </summary>
public sealed class OpeningReconciliationService(HakDbContext db, ReconciliationCenterService center)
{
    /// <summary>Số dòng chi tiết trả về cho mỗi mục; xem đủ ở màn Đối chiếu dữ liệu, chọn "tại một ngày" là ngày cắt.</summary>
    public const int MaxLines = 200;

    /// <summary>Các mục sổ chi tiết so với sổ cái của trung tâm đối chiếu, chạy tại ngày cắt, và tên gọi ở màn số dư ban đầu.</summary>
    private static readonly (string Code, string Title)[] CenterItems =
    [
        ("SUBLEDGER", "Công nợ đối tác đầu kỳ và sổ cái"),
        ("INVENTORY", "Tồn kho đầu kỳ và sổ cái"),
        ("ASSETS", "Tài sản, công cụ, chi phí trả trước đầu kỳ và sổ cái"),
        ("ADVANCES", "Tạm ứng đầu kỳ và sổ cái"),
        ("LOANS", "Khế ước vay đầu kỳ và sổ cái"),
        ("CASH", "Quỹ, tiền gửi đầu kỳ"),
    ];

    public async Task<OpeningReconcileReport> RunAsync(SessionContext ctx, DateOnly? cutoff = null)
    {
        ctx.Require(Permissions.ReportView);
        var currency = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var all = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.VoucherType == VoucherTypes.OpeningBalance && v.Status != VoucherStatus.Cancelled)
            .Select(v => new { v.Id, v.Number, v.PostingDate, v.Status, v.FiscalYearId }).ToListAsync();
        var batches = await db.OpeningBatches.AsNoTracking().Include(b => b.Totals).Include(b => b.Warehouses)
            .Where(b => b.CompanyId == ctx.CompanyId && b.Status != OpeningBatch.Cancelled).ToListAsync();
        // Ngày cắt mặc định: ngày sớm nhất của chứng từ số dư đầu kỳ thuộc năm gần nhất có số dư đầu kỳ; chưa có chứng từ thì ngày cắt của đợt chuyển số gần nhất.
        if (cutoff is null && all.Count > 0)
        {
            var years = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId).ToDictionaryAsync(y => y.Id, y => y.StartDate);
            var latest = all.MaxBy(v => years.GetValueOrDefault(v.FiscalYearId))!.FiscalYearId;
            cutoff = batches.Where(b => b.FiscalYearId == latest).Select(b => (DateOnly?)b.Cutoff).Max() ?? all.Where(v => v.FiscalYearId == latest).Min(v => v.PostingDate);
        }
        cutoff ??= batches.Select(b => (DateOnly?)b.Cutoff).Max();
        var items = new List<ReconcileItem>();
        if (cutoff is not { } day)
        {
            items.Add(Item("OPENING_CUTOFF", "Ngày cắt dữ liệu", [new(ReconcileStatus.Warning, "Chứng từ số dư đầu kỳ", "", null, null, null, null, null,
                "Chưa có đợt chuyển số và chứng từ số dư đầu kỳ. Khai đợt chuyển số (hoặc xác nhận công ty không có số đầu kỳ), rồi nhập số dư ở màn này, hoặc chọn ngày cắt để đối chiếu.", new("opening"))]));
            return Report(null, currency, [], items, OpeningReconcileState.NotApplicable, null);
        }
        var batch = batches.FirstOrDefault(b => b.Cutoff == day);
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.CompanyId == ctx.CompanyId && y.StartDate <= day && y.EndDate >= day)
                   ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Ngày {day:dd/MM/yyyy} không thuộc năm tài chính nào của công ty.");
        var opening = all.Where(v => v.FiscalYearId == year.Id).OrderBy(v => v.PostingDate).ThenBy(v => v.Number, StringComparer.Ordinal).ToList();
        var ids = opening.Select(v => v.Id).ToList();
        var oplines = await db.VoucherLines.AsNoTracking().Where(l => ids.Contains(l.VoucherId)).ToListAsync();
        var vouchers = opening.Select(v => new OpeningVoucherInfo(v.Id, v.Number, v.PostingDate, v.Status.ToString(),
            oplines.Where(l => l.VoucherId == v.Id && l.Side == Side.Debit).Sum(l => l.Amount))).ToList();

        var clearing = await ClearingAccountsAsync(ctx.CompanyId, day, oplines.Where(l => l.Side == Side.Debit).Select(l => l.AccountId).Distinct().ToList());
        // TK trung gian khai trong đợt luôn được xét, kể cả khi chưa có phiếu nhập tồn nào dùng nó (thiếu toàn bộ phiếu nhập đầu kỳ).
        if (batch?.ClearingAccountId is { } declared && !clearing.ContainsKey(declared))
            clearing[declared] = await db.Accounts.AsNoTracking().Where(a => a.Id == declared).Select(a => a.Code).FirstAsync();
        var insufficient = new List<string>();
        items.Add(await CutoffAsync(ctx.CompanyId, day, year.StartDate, year.EndDate, opening.Select(v => (v.Id, v.Number, v.PostingDate, v.Status)).ToList(), clearing.Keys.ToList(), batch));
        items.Add(await ClearingAsync(ctx.CompanyId, day, clearing));
        items.Add(await BatchAsync(ctx.CompanyId, day, batch, opening.Select(v => (v.Id, v.Number, v.Status)).ToList(), oplines, clearing.Keys.ToHashSet(), insufficient));
        items.Add(await ForeignAsync(ctx.CompanyId, day, currency, opening.Where(v => v.Status == VoucherStatus.Posted).Select(v => v.Id).ToList()));
        foreach (var (code, title) in CenterItems)
        {
            var item = await center.ItemAsync(ctx, code, null, null, null, asOf: day);
            items.Add(item with { Code = "OPENING_" + code, Title = title, Lines = item.Lines.Take(MaxLines).ToList() });
        }
        if (opening.Any(v => v.Status is not (VoucherStatus.Posted or VoucherStatus.Reversed))) insufficient.Add("unposted");
        var receipts = clearing.Count > 0 && await HasOpeningReceiptsAsync(ctx.CompanyId, clearing.Keys.ToList());
        var state = items.Any(i => i.Status == ReconcileStatus.Difference) ? OpeningReconcileState.Difference
            : batch is null ? (opening.Count == 0 && !receipts ? OpeningReconcileState.NotApplicable : OpeningReconcileState.InsufficientData)
            : insufficient.Count > 0 ? OpeningReconcileState.InsufficientData : OpeningReconcileState.Reconciled;
        var info = batch is null ? null : new OpeningBatchInfo(batch.Id, batch.Code, batch.Version, batch.Status, batch.NoOpening, batch.NoOpeningReason, batch.CheckedAt);
        return Report(day, currency, vouchers, items, state, info);
    }

    private static OpeningReconcileReport Report(DateOnly? day, string currency, IReadOnlyList<OpeningVoucherInfo> vouchers, List<ReconcileItem> items, string state, OpeningBatchInfo? batch)
        => new(day, currency, vouchers, items.Count(i => i.Status == ReconcileStatus.Matched), items.Count(i => i.Status is ReconcileStatus.Warning or ReconcileStatus.CarryOver),
            items.Count(i => i.Status == ReconcileStatus.Difference), items, state, batch);

    private Task<bool> HasOpeningReceiptsAsync(Guid companyId, List<Guid> clearing)
        => db.StockDocumentLines.AnyAsync(l => l.CounterAccountId != null && clearing.Contains(l.CounterAccountId.Value)
                                                && db.StockDocuments.Any(d => d.Id == l.DocumentId && d.CompanyId == companyId && d.Type == StockDocumentType.Receipt
                                                                             && d.Status != StockDocumentStatus.Cancelled && d.Status != StockDocumentStatus.Reversed));

    /// <summary>
    /// Nguồn thứ ba: tổng kiểm soát của đợt chuyển số (lấy độc lập từ hệ thống cũ) so với sổ cái tại ngày cắt, tách dư Nợ, dư Có theo từng tài khoản và đối tượng.
    /// Nhập lặp làm sổ cái và sổ chi tiết cùng tăng thì hai sổ vẫn khớp nhau, chỉ lệch ở đây. Tài khoản có số dư đầu kỳ mà tổng kiểm soát không khai cũng là chênh lệch.
    /// Chưa khai đợt, đợt chưa có tổng kiểm soát, phân hệ chưa có sổ chi tiết: báo rõ giới hạn (chưa đủ dữ liệu), không coi là khớp.
    /// </summary>
    private async Task<ReconcileItem> BatchAsync(Guid companyId, DateOnly day, OpeningBatch? batch, List<(Guid Id, string Number, VoucherStatus Status)> opening,
        List<VoucherLine> oplines, IReadOnlySet<Guid> clearing, List<string> insufficient)
    {
        const string title = "Tổng kiểm soát của đợt chuyển số và sổ cái";
        var lines = new List<ReconcileLine>();
        var live = opening.Where(v => v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed).ToList();
        if (batch is null)
        {
            if (live.Count > 0 || clearing.Count > 0)
                lines.Add(new(ReconcileStatus.Warning, "Đợt chuyển số đầu kỳ", $"Ngày cắt {day:dd/MM/yyyy}", day, null, null, null, null,
                    "Chưa khai đợt chuyển số cho ngày cắt này nên không có tổng kiểm soát độc lập: nhập lặp hoặc thiếu nguồn không phát hiện được khi sổ cái và sổ chi tiết cùng sai. "
                    + "Khai đợt (ngày cắt, nguồn, phân hệ, kho, TK trung gian, tổng theo tài khoản từ hệ thống cũ) rồi đối chiếu lại.", new("opening")));
            return Item("OPENING_BATCH", title, lines, "Chưa đủ dữ liệu: chưa khai đợt chuyển số.");
        }
        if (batch.NoOpening)
        {
            foreach (var v in live)
                lines.Add(new(ReconcileStatus.Difference, "Công ty xác nhận không có số đầu kỳ", v.Number, day, null, null, null, null,
                    $"Đợt {batch.Code} xác nhận không có số đầu kỳ nhưng năm này có chứng từ số dư đầu kỳ {v.Number}: hủy, đảo chứng từ hoặc sửa đợt.", ReconcileTarget.Voucher(v.Id)));
            return Item("OPENING_BATCH", title, lines, $"Đợt {batch.Code} xác nhận không có số đầu kỳ: {batch.NoOpeningReason}");
        }
        if (batch.Totals.Count == 0)
        {
            insufficient.Add("totals");
            lines.Add(new(ReconcileStatus.Warning, "Tổng kiểm soát từ hệ thống cũ", $"Đợt {batch.Code}", day, null, null, null, null,
                "Đợt chưa khai tổng kiểm soát theo tài khoản nên chưa so được với sổ cái. Nhập tổng dư Nợ, dư Có của từng tài khoản lấy từ hệ thống cũ.", new("opening")));
        }
        var accountIds = batch.Totals.Select(t => t.AccountId).Concat(oplines.Select(l => l.AccountId)).Where(a => !clearing.Contains(a)).Distinct().ToList();
        var balances = await (from l in db.JournalLines.AsNoTracking()
                              where l.CompanyId == companyId && accountIds.Contains(l.AccountId) && l.PostingDate <= day
                              group l by new { l.AccountId, l.PartnerId, l.Side } into g
                              select new { g.Key.AccountId, g.Key.PartnerId, g.Key.Side, Amount = g.Sum(x => x.Amount) }).ToListAsync();
        var codes = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        (decimal Dr, decimal Cr) Sides(Guid account)
        {
            decimal dr = 0, cr = 0;
            foreach (var g in balances.Where(b => b.AccountId == account).GroupBy(b => b.PartnerId))
            {
                var net = g.Where(x => x.Side == Side.Debit).Sum(x => x.Amount) - g.Where(x => x.Side == Side.Credit).Sum(x => x.Amount);
                if (net > 0) dr += net; else cr -= net;
            }
            return (dr, cr);
        }
        foreach (var t in batch.Totals.OrderBy(t => codes.GetValueOrDefault(t.AccountId), StringComparer.Ordinal))
        {
            var (dr, cr) = Sides(t.AccountId);
            var code = codes.GetValueOrDefault(t.AccountId, "");
            if (dr != t.Debit)
                lines.Add(new(ReconcileStatus.Difference, "Dư Nợ theo tổng kiểm soát và sổ cái", $"TK {code}", day, t.Debit, dr, t.Debit - dr, null,
                    dr > t.Debit ? $"Sổ cái dư Nợ TK {code} nhiều hơn tổng kiểm soát của đợt {batch.Code}: có thể nhập lặp (số dư hoặc phiếu nhập tồn nhập hai lần), hoặc tổng kiểm soát chưa gồm lô bổ sung. Xem các chứng từ số dư đầu kỳ, phiếu nhập tồn của ngày cắt; nhập lặp thì đảo bản thừa, bổ sung hợp lệ thì sửa tổng kiểm soát."
                                 : $"Sổ cái dư Nợ TK {code} ít hơn tổng kiểm soát của đợt {batch.Code}: còn thiếu dòng số dư, phiếu nhập tồn hoặc chứng từ chưa ghi sổ.", ReconcileTarget.Ledger(t.AccountId)));
            if (cr != t.Credit)
                lines.Add(new(ReconcileStatus.Difference, "Dư Có theo tổng kiểm soát và sổ cái", $"TK {code}", day, t.Credit, cr, t.Credit - cr, null,
                    cr > t.Credit ? $"Sổ cái dư Có TK {code} nhiều hơn tổng kiểm soát của đợt {batch.Code}: có thể nhập lặp, hoặc tổng kiểm soát chưa gồm lô bổ sung."
                                 : $"Sổ cái dư Có TK {code} ít hơn tổng kiểm soát của đợt {batch.Code}: còn thiếu dòng số dư hoặc chứng từ chưa ghi sổ.", ReconcileTarget.Ledger(t.AccountId)));
        }
        var declared = batch.Totals.Select(t => t.AccountId).ToHashSet();
        foreach (var account in oplines.Where(l => live.Any(v => v.Id == l.VoucherId)).Select(l => l.AccountId).Distinct().Where(a => !declared.Contains(a) && !clearing.Contains(a)).OrderBy(a => codes.GetValueOrDefault(a), StringComparer.Ordinal))
        {
            var (dr, cr) = Sides(account);
            if (dr == 0 && cr == 0 && batch.Totals.Count == 0) continue;
            lines.Add(new(ReconcileStatus.Difference, "Tài khoản có số dư đầu kỳ nhưng không có trong tổng kiểm soát", $"TK {codes.GetValueOrDefault(account)}", day, null, dr - cr, null, null,
                $"Chứng từ số dư đầu kỳ có TK {codes.GetValueOrDefault(account)} mà đợt {batch.Code} không khai tổng kiểm soát cho TK này: bổ sung tổng từ hệ thống cũ (kể cả bằng 0) hoặc kiểm tra dòng nhập nhầm.", ReconcileTarget.Ledger(account)));
        }
        if (batch.ExpectedLines is { } expected)
        {
            var posted = live.Where(v => v.Status == VoucherStatus.Posted).Select(v => v.Id).ToHashSet();
            var count = oplines.Count(l => posted.Contains(l.VoucherId));
            if (count != expected)
                lines.Add(new(ReconcileStatus.Difference, "Số dòng số dư theo nguồn cũ và chứng từ đã ghi sổ", $"Đợt {batch.Code}", day, expected, count, expected - count, "dòng",
                    count > expected ? "Chứng từ số dư đầu kỳ đã ghi sổ có nhiều dòng hơn nguồn cũ: kiểm tra dòng nhập lặp." : "Chứng từ số dư đầu kỳ đã ghi sổ có ít dòng hơn nguồn cũ: còn thiếu dòng hoặc chứng từ chưa ghi sổ.", new("opening")));
        }
        foreach (var m in batch.Modules.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(OpeningModules.WithoutDetail.Contains))
            lines.Add(new(ReconcileStatus.Warning, "Phân hệ chưa có sổ chi tiết để đối chiếu", OpeningModules.Names.GetValueOrDefault(m, m), day, null, null, null, null,
                "Phần mềm chưa có sổ chi tiết riêng của phân hệ này tại ngày cắt: chỉ so được tổng kiểm soát với sổ cái, chưa so được từng đối tượng chi tiết. Không coi là bằng 0.", new("opening")));
        return Item("OPENING_BATCH", title, lines, $"Đợt {batch.Code}, phiên bản {batch.Version}, nguồn {batch.SourceSystem}.");
    }

    private static ReconcileItem Item(string code, string title, List<ReconcileLine> lines, string detail = "")
    {
        var status = lines.Count == 0 ? ReconcileStatus.Matched : lines.Max(l => l.Status);
        decimal Sum(bool wrong) => lines.Where(l => (l.Status == ReconcileStatus.Difference) == wrong && l.Status != ReconcileStatus.Matched && l.Unit is null).Sum(l => Math.Abs(l.Difference ?? 0));
        return new(code, 1, title, status, lines.Count, lines.Where(l => l.Status == ReconcileStatus.Difference).Select(l => l.Reference).Distinct().Count(), Sum(true), Sum(false), detail, lines);
    }

    /// <summary>
    /// Tài khoản trung gian của tồn kho đầu kỳ. Cách nhập tồn đầu kỳ của phần mềm: phiếu nhập ghi Nợ TK kho, Có TK trung gian; chứng từ số dư đầu kỳ ghi Nợ TK trung gian thay vì TK kho,
    /// nên TK trung gian về 0 và kho không bị tính hai lần. Gồm tài khoản đối ứng của phiếu nhập kho mà chứng từ số dư đầu kỳ ghi Nợ, và tài khoản đối ứng của phiếu nhập ghi đúng ngày cắt
    /// (không theo dõi đối tượng, không phải TK hàng về chưa có hóa đơn): trường hợp chứng từ số dư đầu kỳ ghi thẳng TK kho thì TK trung gian không có trên chứng từ đó.
    /// </summary>
    private async Task<Dictionary<Guid, string>> ClearingAccountsAsync(Guid companyId, DateOnly day, List<Guid> openingDebitAccounts)
    {
        var grni = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "GRNI").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var used = await (from l in db.StockDocumentLines.AsNoTracking()
                          join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id
                          join a in db.Accounts.AsNoTracking() on l.CounterAccountId equals (Guid?)a.Id
                          where d.CompanyId == companyId && d.Type == StockDocumentType.Receipt && d.Status != StockDocumentStatus.Cancelled
                                && (openingDebitAccounts.Contains(a.Id) || (d.PostingDate == day && !a.RequiresPartner && a.Id != grni))
                          select new { a.Id, a.Code }).Distinct().ToListAsync();
        return used.ToDictionary(a => a.Id, a => a.Code);
    }

    /// <summary>Chứng từ số dư đầu kỳ và phiếu nhập tồn đầu kỳ cùng một ngày cắt và đã ghi sổ.</summary>
    private async Task<ReconcileItem> CutoffAsync(Guid companyId, DateOnly day, DateOnly yearStart, DateOnly yearEnd, List<(Guid Id, string Number, DateOnly Date, VoucherStatus Status)> opening, List<Guid> clearing,
        OpeningBatch? batch)
    {
        var lines = new List<ReconcileLine>();
        // Kho khai trong đợt phải có phiếu nhập tồn đầu kỳ đã ghi sổ đúng ngày cắt, ghi Có TK trung gian của đợt.
        if (batch is { NoOpening: false, ClearingAccountId: { } via } && batch.Warehouses.Count > 0)
        {
            var whIds = batch.Warehouses.Select(w => w.WarehouseId).ToList();
            var covered = await (from d in db.StockDocuments.AsNoTracking()
                                 where d.CompanyId == companyId && d.Type == StockDocumentType.Receipt && d.Status == StockDocumentStatus.Posted && d.PostingDate == day && whIds.Contains(d.WarehouseId)
                                       && db.StockDocumentLines.Any(l => l.DocumentId == d.Id && l.CounterAccountId == via)
                                 select d.WarehouseId).Distinct().ToListAsync();
            var names = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code);
            foreach (var w in whIds.Except(covered).OrderBy(w => names.GetValueOrDefault(w), StringComparer.Ordinal))
                lines.Add(new(ReconcileStatus.Difference, "Kho khai trong đợt có phiếu nhập tồn đầu kỳ đã ghi sổ", $"Kho {names.GetValueOrDefault(w)}", day, null, null, null, null,
                    $"Đợt {batch.Code} khai kho {names.GetValueOrDefault(w)} nhưng chưa có phiếu nhập tồn đầu kỳ đã ghi sổ ngày {day:dd/MM/yyyy} ghi Có TK trung gian của đợt. Nhập tồn kho đầu kỳ và ghi sổ phiếu, hoặc bỏ kho khỏi đợt nếu kho không có tồn.",
                    new("opening")));
        }
        if (opening.Count == 0)
            lines.Add(new(ReconcileStatus.Warning, "Chứng từ số dư đầu kỳ", $"Năm {yearStart:dd/MM/yyyy}–{yearEnd:dd/MM/yyyy}", day, null, null, null, null,
                "Năm tài chính chứa ngày cắt chưa có chứng từ số dư đầu kỳ: số dư sổ cái tại ngày cắt chỉ gồm phát sinh.", new("opening")));
        foreach (var v in opening)
        {
            if (v.Date != day)
                lines.Add(new(ReconcileStatus.Difference, "Ngày chứng từ số dư đầu kỳ và ngày cắt", v.Number, v.Date, null, null, null, null,
                    $"Chứng từ số dư đầu kỳ ghi ngày {v.Date:dd/MM/yyyy}, khác ngày cắt {day:dd/MM/yyyy}: số dư lệch ngày với kho, công nợ, tài sản. Đảo chứng từ rồi nhập lại đúng ngày cắt.", ReconcileTarget.Voucher(v.Id)));
            if (v.Status is not (VoucherStatus.Posted or VoucherStatus.Reversed))
                lines.Add(new(ReconcileStatus.Warning, "Chứng từ số dư đầu kỳ đã ghi sổ", v.Number, v.Date, null, null, null, null,
                    "Chứng từ số dư đầu kỳ chưa ghi sổ nên chưa có trên sổ cái: gửi duyệt, duyệt và ghi sổ.", ReconcileTarget.Voucher(v.Id)));
        }
        if (clearing.Count > 0)
        {
            var docs = await (from d in db.StockDocuments.AsNoTracking()
                              where d.CompanyId == companyId && d.Type == StockDocumentType.Receipt && d.Status != StockDocumentStatus.Cancelled && d.Status != StockDocumentStatus.Reversed
                                    && db.StockDocumentLines.Any(l => l.DocumentId == d.Id && l.CounterAccountId != null && clearing.Contains(l.CounterAccountId.Value))
                              select new { d.Id, d.Number, d.PostingDate, d.Status }).ToListAsync();
            foreach (var d in docs.OrderBy(d => d.PostingDate).ThenBy(d => d.Number, StringComparer.Ordinal))
            {
                if (d.PostingDate != day)
                    lines.Add(new(ReconcileStatus.Difference, "Ngày phiếu nhập tồn đầu kỳ và ngày cắt", d.Number, d.PostingDate, null, null, null, null,
                        $"Phiếu nhập tồn đầu kỳ ghi ngày {d.PostingDate:dd/MM/yyyy}, khác ngày cắt {day:dd/MM/yyyy}.", ReconcileTarget.Stock(d.Id)));
                if (d.Status != StockDocumentStatus.Posted)
                    lines.Add(new(ReconcileStatus.Warning, "Phiếu nhập tồn đầu kỳ đã ghi sổ", d.Number, d.PostingDate, null, null, null, null,
                        "Phiếu nhập tồn đầu kỳ còn nháp: kho và sổ cái chưa có số tồn này.", ReconcileTarget.Stock(d.Id)));
            }
        }
        return Item("OPENING_CUTOFF", "Cùng ngày cắt dữ liệu, đã ghi sổ", lines);
    }

    /// <summary>Tài khoản trung gian của tồn kho đầu kỳ phải về 0 tại ngày cắt.</summary>
    private async Task<ReconcileItem> ClearingAsync(Guid companyId, DateOnly day, Dictionary<Guid, string> clearing)
    {
        var lines = new List<ReconcileLine>();
        var ids = clearing.Keys.ToList();
        var sums = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && ids.Contains(l.AccountId) && l.PostingDate <= day)
            .GroupBy(l => new { l.AccountId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.Side, Amount = g.Sum(l => l.Amount) }).ToListAsync();
        foreach (var (id, code) in clearing.OrderBy(c => c.Value, StringComparer.Ordinal))
        {
            var dr = sums.Where(s => s.AccountId == id && s.Side == Side.Debit).Sum(s => s.Amount);
            var cr = sums.Where(s => s.AccountId == id && s.Side == Side.Credit).Sum(s => s.Amount);
            if (dr == cr) continue;
            lines.Add(new(ReconcileStatus.Difference, "Nợ từ số dư đầu kỳ và Có từ phiếu nhập tồn đầu kỳ", $"TK {code}", day, dr, cr, dr - cr, null,
                dr > cr ? $"Số dư đầu kỳ ghi Nợ TK {code} nhiều hơn giá trị phiếu nhập tồn đầu kỳ đã ghi sổ: còn thiếu phiếu nhập tồn, phiếu chưa ghi sổ, hoặc số dư đầu kỳ của kho nhập thừa. Bổ sung phiếu, hoặc đảo và nhập lại dòng này của chứng từ số dư đầu kỳ."
                        : $"Phiếu nhập tồn đầu kỳ ghi Có TK {code} nhiều hơn số dư đầu kỳ: thường do chứng từ số dư đầu kỳ ghi thẳng Nợ TK kho, nên tồn kho bị tính hai lần (một lần ở số dư đầu kỳ, một lần ở phiếu nhập). Đảo dòng TK kho của chứng từ số dư đầu kỳ và ghi vào TK {code}.",
                ReconcileTarget.Ledger(id)));
        }
        return Item("OPENING_CLEARING", "Tài khoản trung gian tồn kho đầu kỳ về 0", lines,
            clearing.Count == 0 ? "Không có phiếu nhập tồn đầu kỳ dùng tài khoản trung gian mà chứng từ số dư đầu kỳ ghi Nợ." : "");
    }

    /// <summary>
    /// Ngoại tệ đầu kỳ: dòng số dư đầu kỳ có loại tiền phải có số nguyên tệ; tài khoản, đối tượng có phát sinh ngoại tệ sau ngày cắt mà số dư đầu kỳ không có nguyên tệ thì đánh giá lại,
    /// thu chi theo nguyên tệ sẽ sai.
    /// </summary>
    private async Task<ReconcileItem> ForeignAsync(Guid companyId, DateOnly day, string currency, List<Guid> posted)
    {
        var lines = new List<ReconcileLine>();
        var open = await (from l in db.JournalLines.AsNoTracking()
                          join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                          join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                          where l.CompanyId == companyId && posted.Contains(e.VoucherId)
                          select new { e.VoucherId, e.VoucherNumber, l.AccountId, a.Code, l.PartnerId, l.ForeignCurrency, l.ForeignAmount, l.Amount }).ToListAsync();
        foreach (var l in open.Where(l => l.ForeignCurrency is not null && l.ForeignCurrency != currency && (l.ForeignAmount is null or 0) && l.Amount != 0))
            lines.Add(new(ReconcileStatus.Difference, "Số dư ngoại tệ có số nguyên tệ", $"{l.VoucherNumber} · TK {l.Code}", day, l.Amount, null, null, null,
                $"Dòng số dư đầu kỳ ghi loại tiền {l.ForeignCurrency} nhưng không có số nguyên tệ.", ReconcileTarget.Voucher(l.VoucherId)));
        var plain = open.Where(l => l.ForeignCurrency is null || l.ForeignCurrency == currency).Select(l => new { l.AccountId, l.Code, l.PartnerId, l.VoucherId, l.VoucherNumber, l.Amount }).ToList();
        if (plain.Count > 0)
        {
            var accounts = plain.Select(p => p.AccountId).Distinct().ToList();
            var foreignLater = (await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate > day && l.ForeignCurrency != null && l.ForeignCurrency != currency)
                .Select(l => new { l.AccountId, l.PartnerId, l.ForeignCurrency }).Distinct().ToListAsync());
            foreach (var g in plain.GroupBy(p => new { p.AccountId, p.Code, p.PartnerId }))
            {
                var cur = foreignLater.FirstOrDefault(f => f.AccountId == g.Key.AccountId && f.PartnerId == g.Key.PartnerId)?.ForeignCurrency;
                if (cur is null) continue;
                var first = g.First();
                lines.Add(new(ReconcileStatus.Warning, "Số dư đầu kỳ của tài khoản có phát sinh ngoại tệ", $"{first.VoucherNumber} · TK {g.Key.Code}", day, g.Sum(x => x.Amount), null, null, null,
                    $"Sau ngày cắt tài khoản này phát sinh {cur} nhưng số dư đầu kỳ không có nguyên tệ: nếu số dư đầu kỳ là ngoại tệ thì đảo và nhập lại kèm loại tiền, số nguyên tệ.", ReconcileTarget.Voucher(first.VoucherId)));
            }
        }
        return Item("OPENING_FX", "Số dư ngoại tệ đầu kỳ có nguyên tệ", lines);
    }
}
