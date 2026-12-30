using Hak.Application.Security;
using Hak.Domain.Advances;
using Hak.Domain.Banking;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Advances;

/// <param name="Paid">Số đã chi tạm ứng (chứng từ chi đã ghi sổ, trừ phần đã đảo) đến hết ngày xét.</param>
/// <param name="Outstanding">Số dư TK tạm ứng của khoản tại ngày xét (âm: chi vượt ghi Có TK tạm ứng theo cách làm cũ). Khớp sổ cái.</param>
/// <param name="SpentAmount">Tổng đã quyết toán chi phí (các đợt còn hiệu lực đến ngày xét); trống khi chưa có đợt nào.</param>
public sealed record AdvanceRow(Guid Id, string Number, Guid EmployeeId, string EmployeeCode, string EmployeeName, string Purpose, decimal Amount, DateOnly RequestDate, DateOnly DueDate,
    AdvanceStatus Status, string? PaymentVoucherNumber, string? SettlementVoucherNumber, bool PaymentPending, bool SettlementPending, decimal Outstanding, decimal? SpentAmount, int OverdueDays)
{
    public string? Department { get; init; }
    public decimal Paid { get; init; }
    public decimal Refunded { get; init; }
    public decimal Payroll { get; init; }
    public decimal ExtraPaid { get; init; }
    /// <summary>Phần chi vượt công ty còn phải chi bổ sung cho nhân viên (TK phải trả phần chi vượt, hoặc số dư Có TK tạm ứng của dữ liệu cũ).</summary>
    public decimal Owed { get; init; }
    public DateOnly? PaidDate { get; init; }
    public Guid? PaymentVoucherId { get; init; }
    public string? PaymentVoucherType { get; init; }
    public string? PaymentOrderNumber { get; init; }
    public int Rounds { get; init; }
    public long RowVersion { get; init; }
}

public sealed record AdvanceLineView(int LineNo, Guid ExpenseAccountId, string ExpenseAccountCode, decimal Amount, string? Description, string? DocumentNo, DateOnly? DocumentDate)
{
    public int? Round { get; init; }
    public AdvanceLineKind Kind { get; init; } = AdvanceLineKind.Expense;
    public string? PartnerCode { get; init; }
    public string? PartnerName { get; init; }
    public string? SellerName { get; init; }
    public string? SellerTaxCode { get; init; }
    public string? InvoiceSeries { get; init; }
    public decimal? VatRate { get; init; }
    public decimal VatAmount { get; init; }
    public string? VatAccountCode { get; init; }
}

/// <summary>Một đợt thanh toán, hoàn ứng. <paramref name="CarriedIn"/>: số tạm ứng các đợt trước chưa chi hết (mục I.1 của 04-TT); <paramref name="AdvancedNow"/>: số tạm ứng đợt này (I.2).</summary>
public sealed record AdvanceRoundView(Guid Id, int RoundNo, DateOnly Date, decimal Spent, decimal Refund, decimal Payroll, decimal Extra, string Handling, bool IsFinal, bool Live,
    Guid? VoucherId, string? VoucherNumber, VoucherStatus? VoucherState, Guid? CashVoucherId, string? CashVoucherNumber, string? CashVoucherType, VoucherStatus? CashVoucherState,
    Guid? PaymentOrderId, string? PaymentOrderNumber, PaymentOrderStatus? PaymentOrderState, decimal CarriedIn, decimal AdvancedNow, string? Note);

/// <summary>Chứng từ chi tạm ứng đã ghi sổ (in ở mục I.2 của 04-TT).</summary>
public sealed record AdvancePaymentView(Guid VoucherId, string Number, string VoucherType, DateOnly Date, decimal Amount);

/// <summary>Một khoản tạm ứng khác của cùng nhân viên còn giữ tiền tại ngày xét.</summary>
public sealed record AdvanceHolding(Guid Id, string Number, decimal Outstanding, DateOnly DueDate, int OverdueDays);

public sealed record AdvanceView(AdvanceRow Row, string? DecisionNote, IReadOnlyList<AdvanceLineView> Lines)
{
    public IReadOnlyList<AdvanceRoundView> Rounds { get; init; } = [];
    public IReadOnlyList<AdvancePaymentView> Payments { get; init; } = [];
    /// <summary>Các khoản tạm ứng khác của nhân viên còn giữ tiền tại ngày đề nghị (cảnh báo khi duyệt).</summary>
    public IReadOnlyList<AdvanceHolding> Holdings { get; init; } = [];
    public string? OverdueOverride { get; init; }
}

/// <summary>
/// Số dư tạm ứng còn mở của từng nhân viên (tuổi nợ theo hạn quyết toán). <c>Owed</c>: phần chi vượt công ty còn phải trả nhân viên (trên TK phải trả phần chi vượt, và số dư Có
/// TK tạm ứng của dữ liệu cũ). Total = số dư TK tạm ứng = phần còn giữ − phần chi vượt còn ghi Có TK tạm ứng (dữ liệu cũ), khớp sổ cái.
/// </summary>
public sealed record AdvanceAgingRow(Guid EmployeeId, string EmployeeCode, string EmployeeName, decimal NotDue, decimal Over1To30, decimal Over31To60, decimal Over60, decimal Total)
{
    public decimal Owed { get; init; }
}

/// <param name="AsOf">Chế độ sổ: tình hình tại ngày đó, chỉ gồm đề nghị lập đến hết ngày đó. Trống: danh sách làm việc, tình hình hôm nay, mọi đề nghị.</param>
/// <param name="From">Lọc theo ngày đề nghị.</param>
/// <param name="Status">Danh sách trạng thái cách nhau dấu phẩy, hoặc "overdue" (quá hạn quyết toán), "pending" (có chứng từ chờ ghi sổ).</param>
public sealed record AdvanceQuery(DateOnly? AsOf = null, DateOnly? From = null, DateOnly? To = null, string? Status = null, Guid? EmployeeId = null, string? Text = null, int Skip = 0, int Take = 100);

/// <param name="Sums">Tổng số tiền đề nghị và còn nợ của toàn bộ kết quả lọc, không chỉ trang đang xem.</param>
public sealed record AdvancePage(IReadOnlyList<AdvanceRow> Items, int Total, bool HasMore, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<ListSum>? Sums = null);

public sealed partial class AdvanceService
{
    /// <summary>Sổ theo dõi tạm ứng tại ngày <paramref name="asOf"/>: chỉ đề nghị lập đến hết ngày đó; số đã chi, đã quyết toán, còn nợ tính theo chứng từ ghi sổ đến hết ngày đó.</summary>
    public async Task<IReadOnlyList<AdvanceRow>> ListAsync(SessionContext ctx, DateOnly asOf, Guid? employeeId = null)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.AdvanceRequests.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.RequestDate <= asOf);
        if (employeeId is not null) q = q.Where(a => a.EmployeeId == employeeId);
        var list = await q.ToListAsync();
        return (await RowsAsync(ctx, list, asOf)).OrderByDescending(r => r.RequestDate).ThenByDescending(r => r.Number, StringComparer.Ordinal).ToList();
    }

    /// <summary>Danh sách lọc, tìm và phân trang ở máy chủ; đếm theo nhóm cho nút lọc nhanh tính trên cùng bộ điều kiện ngày, nhân viên, chữ tìm.</summary>
    public async Task<AdvancePage> PageAsync(SessionContext ctx, AdvanceQuery query)
    {
        ctx.Require(Permissions.ReportView);
        var find = ListSearch.Parse(query.Text).ThrowIfInvalid();
        var q = db.AdvanceRequests.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId);
        if (query.AsOf is { } d) q = q.Where(a => a.RequestDate <= d);
        if (query.From is { } f) q = q.Where(a => a.RequestDate >= f);
        if (query.To is { } t) q = q.Where(a => a.RequestDate <= t);
        if (query.EmployeeId is { } e) q = q.Where(a => a.EmployeeId == e);
        var rows = await RowsAsync(ctx, await q.ToListAsync(), query.AsOf);
        if (!find.IsEmpty) rows = rows.Where(r => find.Matches(r.Number, [r.EmployeeCode, r.EmployeeName, r.Purpose, r.Department, r.PaymentVoucherNumber, r.SettlementVoucherNumber, r.PaymentOrderNumber], r.Amount, r.Outstanding)).ToList();
        var counts = new Dictionary<string, int>
        {
            ["Requested"] = rows.Count(r => r.Status == AdvanceStatus.Requested),
            ["Approved"] = rows.Count(r => r.Status == AdvanceStatus.Approved),
            ["Paid"] = rows.Count(r => r.Status == AdvanceStatus.Paid),
            ["PartiallySettled"] = rows.Count(r => r.Status == AdvanceStatus.PartiallySettled),
            ["Settled"] = rows.Count(r => r.Status == AdvanceStatus.Settled),
            ["overdue"] = rows.Count(r => r.OverdueDays > 0),
            ["pending"] = rows.Count(r => r.PaymentPending || r.SettlementPending),
            ["all"] = rows.Count,
        };
        var wanted = (query.Status ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (wanted.Length > 0)
            rows = rows.Where(r => wanted.Any(w => w == "overdue" ? r.OverdueDays > 0 : w == "pending" ? r.PaymentPending || r.SettlementPending
                : w == "open" ? r.Outstanding != 0 || r.Owed != 0 : Enum.TryParse<AdvanceStatus>(w, out var s) && r.Status == s)).ToList();
        var ordered = rows.OrderByDescending(r => r.RequestDate).ThenByDescending(r => r.Number, StringComparer.Ordinal).ToList();
        var skip = Math.Max(0, query.Skip); var take = Math.Clamp(query.Take, 1, 500);
        var page = ordered.Skip(skip).Take(take).ToList();
        return new AdvancePage(page, ordered.Count, skip + page.Count < ordered.Count, counts, ListSum.Of(ordered, new("amount", r => r.Amount), new("outstanding", r => r.Outstanding)));
    }

    public async Task<AdvanceView> GetAsync(SessionContext ctx, Guid id, DateOnly? asOf = null)
    {
        ctx.Require(Permissions.ReportView);
        var a = await LoadAsync(ctx, id);
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).OrderBy(r => r.RoundNo).ToListAsync();
        var vouchers = await AdvanceBook.VouchersAsync(db, ctx.CompanyId, [a], rounds);
        var row = (await RowsAsync(ctx, [a], asOf)).Single();
        var accs = await db.Accounts.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId).ToDictionaryAsync(x => x.Id, x => x.Code);
        var lines = await db.AdvanceSettlementLines.AsNoTracking().Where(l => l.AdvanceId == id).OrderBy(l => l.LineNo).ToListAsync();
        var pids = lines.Where(l => l.PartnerId != null).Select(l => l.PartnerId!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Code, p.Name, p.TaxCode));
        var poIds = rounds.Where(r => r.PaymentOrderId != null).Select(r => r.PaymentOrderId!.Value).ToList();
        var pos = await db.PaymentOrders.AsNoTracking().Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Number, p.Status));
        var byId = vouchers.Where(v => v.Reverses is null).ToDictionary(v => v.Id);
        var reversed = vouchers.Where(v => v.Reverses != null && v.Status == VoucherStatus.Posted).Select(v => v.Reverses!.Value).ToHashSet();
        bool LiveVoucher(Guid? vid) => vid is { } x && byId.TryGetValue(x, out var v) && AdvanceBook.Live(v.Status) && !reversed.Contains(x);

        // Đợt còn hiệu lực: mọi chứng từ của đợt còn hiệu lực (nháp hoặc đã ghi sổ, chưa hủy, chưa đảo) và lệnh chưa hủy.
        bool LiveRound(AdvanceSettlement r) => (r.VoucherId is null || LiveVoucher(r.VoucherId)) && (r.CashVoucherId is null || LiveVoucher(r.CashVoucherId))
                                                && (r.PaymentOrderId is null || pos.TryGetValue(r.PaymentOrderId.Value, out var p) && p.Status != PaymentOrderStatus.Cancelled)
                                                && (r.VoucherId is not null || r.CashVoucherId is not null || r.PaymentOrderId is not null);
        var payments = vouchers.Where(v => v.Role == AdvanceVoucherRole.Payment && v.Reverses is null && v.Status == VoucherStatus.Posted && !reversed.Contains(v.Id)).OrderBy(v => v.PostingDate).ToList();
        // Mục I của 04-TT từng đợt không phụ thuộc ngày xem: số đã chi tạm ứng theo mọi chứng từ đã ghi sổ.
        var advanced = asOf is null ? (await RowsAsync(ctx, [a], Ever)).Single().Paid : row.Paid;
        decimal carried = 0;
        var views = new List<AdvanceRoundView>();
        foreach (var r in rounds)
        {
            var live = LiveRound(r);
            var first = live && views.All(v => !v.Live);
            var view = new AdvanceRoundView(r.Id, r.RoundNo, r.SettlementDate, r.Spent, r.Refund, r.Payroll, r.Extra, r.Handling, r.IsFinal, live,
                r.VoucherId, r.VoucherId is { } v1 && byId.TryGetValue(v1, out var gv) ? gv.Number : null, r.VoucherId is { } v2 && byId.TryGetValue(v2, out var gv2) ? (reversed.Contains(v2) ? VoucherStatus.Reversed : gv2.Status) : null,
                r.CashVoucherId, r.CashVoucherId is { } c1 && byId.TryGetValue(c1, out var cv) ? cv.Number : null, r.CashVoucherId is { } c2 && byId.TryGetValue(c2, out var cv2) ? cv2.Type : null,
                r.CashVoucherId is { } c3 && byId.TryGetValue(c3, out var cv3) ? (reversed.Contains(c3) ? VoucherStatus.Reversed : cv3.Status) : null,
                r.PaymentOrderId, r.PaymentOrderId is { } p1 && pos.TryGetValue(p1, out var pv) ? pv.Number : null, r.PaymentOrderId is { } p2 && pos.TryGetValue(p2, out var pv2) ? pv2.Status : null,
                first ? 0 : carried, first ? advanced : 0, r.Note);
            if (live) carried = (first ? advanced : carried) - r.Spent - r.Refund - r.Payroll + r.Extra;
            views.Add(view);
        }
        var shownLines = lines.Where(l => l.SettlementId is null ? row.SettlementVoucherNumber is not null : rounds.FirstOrDefault(x => x.Id == l.SettlementId) is { } rr && LiveRound(rr)).ToList();
        var roundNo = rounds.ToDictionary(r => r.Id, r => r.RoundNo);
        return new AdvanceView(row, a.DecisionNote, shownLines.Select(l => new AdvanceLineView(l.LineNo, l.ExpenseAccountId, accs[l.ExpenseAccountId], l.Amount, l.Description, l.DocumentNo, l.DocumentDate)
        {
            Round = l.SettlementId is { } sid && roundNo.TryGetValue(sid, out var n) ? n : null, Kind = l.Kind,
            PartnerCode = l.PartnerId is { } p && partners.TryGetValue(p, out var pp) ? pp.Code : null, PartnerName = l.PartnerId is { } q && partners.TryGetValue(q, out var qq) ? qq.Name : null,
            SellerName = l.SellerName ?? (l.PartnerId is { } s && partners.TryGetValue(s, out var ss) ? ss.Name : null),
            SellerTaxCode = l.SellerTaxCode ?? (l.PartnerId is { } t && partners.TryGetValue(t, out var tt) ? tt.TaxCode : null),
            InvoiceSeries = l.InvoiceSeries, VatRate = l.VatRate, VatAmount = l.VatAmount, VatAccountCode = l.VatAccountId is { } va && accs.TryGetValue(va, out var vc) ? vc : null,
        }).ToList())
        {
            Rounds = views,
            Payments = payments.Select(v => new AdvancePaymentView(v.Id, v.Number, v.Type, v.PostingDate, a.Amount)).ToList(),
            Holdings = await HoldingsAsync(ctx.CompanyId, a.EmployeeId, a.RequestDate, a.Id),
            OverdueOverride = a.OverdueOverride,
        };
    }

    /// <summary>Các khoản tạm ứng khác của nhân viên đang giữ tiền tại ngày đề nghị, dùng để cảnh báo người lập và người duyệt.</summary>
    public async Task<IReadOnlyList<AdvanceHolding>> HoldingsAsync(SessionContext ctx, Guid employeeId, DateOnly date, Guid? except = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.CashDocument);
        return await HoldingsAsync(ctx.CompanyId, employeeId, date, except);
    }

    private async Task<IReadOnlyList<AdvanceHolding>> HoldingsAsync(Guid companyId, Guid employeeId, DateOnly date, Guid? except)
    {
        var list = await db.AdvanceRequests.AsNoTracking().Where(a => a.CompanyId == companyId && a.EmployeeId == employeeId && a.RequestDate <= date && a.Id != except
                                                                      && a.Status != AdvanceStatus.Requested && a.Status != AdvanceStatus.Rejected && a.Status != AdvanceStatus.Cancelled).ToListAsync();
        if (list.Count == 0) return [];
        var rows = await RowsCoreAsync(companyId, list, date);
        return rows.Where(r => r.Outstanding > 0).OrderBy(r => r.DueDate).Select(r => new AdvanceHolding(r.Id, r.Number, r.Outstanding, r.DueDate, r.OverdueDays)).ToList();
    }

    /// <summary>Tuổi nợ tạm ứng theo hạn quyết toán tại ngày <paramref name="asOf"/>, mỗi nhân viên một dòng. Cộng cột Tổng khớp số dư sổ cái TK tạm ứng của các khoản tại ngày đó.</summary>
    public async Task<IReadOnlyList<AdvanceAgingRow>> AgingAsync(SessionContext ctx, DateOnly asOf)
    {
        var rows = (await ListAsync(ctx, asOf)).Where(r => r.Outstanding != 0 || r.Owed != 0).ToList();
        return rows.GroupBy(r => (r.EmployeeId, r.EmployeeCode, r.EmployeeName)).Select(g =>
        {
            decimal Sum(Func<AdvanceRow, bool> f) => g.Where(r => r.Outstanding > 0).Where(f).Sum(r => r.Outstanding);
            return new AdvanceAgingRow(g.Key.EmployeeId, g.Key.EmployeeCode, g.Key.EmployeeName, Sum(r => r.OverdueDays <= 0), Sum(r => r.OverdueDays is >= 1 and <= 30),
                Sum(r => r.OverdueDays is >= 31 and <= 60), Sum(r => r.OverdueDays > 60), g.Sum(r => r.Outstanding)) { Owed = g.Where(r => r.Owed > 0).Sum(r => r.Owed) };
        }).OrderBy(r => r.EmployeeCode, StringComparer.Ordinal).ToList();
    }

    private Task<List<AdvanceRow>> RowsAsync(SessionContext ctx, IReadOnlyList<AdvanceRequest> list, DateOnly? asOf = null) => RowsCoreAsync(ctx.CompanyId, list, asOf ?? clock.Today());

    private async Task<List<AdvanceRow>> RowsCoreAsync(Guid companyId, IReadOnlyList<AdvanceRequest> list, DateOnly day)
    {
        if (list.Count == 0) return [];
        var ids = list.Select(a => a.Id).ToList();
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => ids.Contains(r.AdvanceId)).ToListAsync();
        var vouchers = await AdvanceBook.VouchersAsync(db, companyId, list, rounds);
        var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == Role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var lines = account is { } acc && vouchers.Count > 0
            ? await AdvanceBook.LinesAsync(db, companyId, acc, day, list.Count <= 20 ? vouchers.Select(v => v.Id).ToList() : null) : new List<AdvanceLedgerLine>();
        // Phần chi vượt: chỉ đọc dòng của chứng từ quyết toán, chi bổ sung của các khoản (TK phải trả phần chi vượt dùng chung với các khoản phải trả khác),
        // theo đúng tài khoản ghi trên chứng từ, không theo tài khoản đang gán vai trò (L10).
        var excess = await ExcessLinesAsync(companyId, list, vouchers, account, day);
        var poIds = list.Where(a => a.PaymentOrderId != null).Select(a => a.PaymentOrderId!.Value).Concat(rounds.Where(r => r.PaymentOrderId != null).Select(r => r.PaymentOrderId!.Value)).ToList();
        var pos = poIds.Count == 0 ? new Dictionary<Guid, (string Number, PaymentOrderStatus Status)>()
            : await db.PaymentOrders.AsNoTracking().Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Number, p.Status));
        var statuses = pos.ToDictionary(o => o.Key, o => o.Value.Status);
        var eids = list.Select(a => a.EmployeeId).Distinct().ToList();
        var emps = await db.BusinessPartners.AsNoTracking().Where(p => eids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var byAdvance = rounds.ToLookup(r => r.AdvanceId);
        return list.Select(a =>
        {
            var f = AdvanceBook.Figures(a, vouchers, byAdvance[a.Id].ToList(), lines, statuses, day, excess);
            var status = AdvanceBook.StatusOf(a, f);
            var overdue = f.Outstanding > 0 ? Math.Max(day.DayNumber - a.DueDate.DayNumber, 0) : 0;
            var emp = emps[a.EmployeeId];
            return new AdvanceRow(a.Id, a.Number, a.EmployeeId, emp.Code, emp.Name, a.Purpose, a.Amount, a.RequestDate, a.DueDate, status, f.PaymentVoucher?.Number, f.LastSettlement?.Number,
                f.PaymentPending, f.SettlementPending, f.Outstanding, f.Rounds > 0 || f.Spent > 0 ? f.Spent : (decimal?)null, overdue)
            {
                Department = a.Department, Paid = f.Paid, Refunded = f.Refunded, Payroll = f.Payroll, ExtraPaid = f.ExtraPaid, Owed = f.Owed, PaidDate = f.PaidDate,
                PaymentVoucherId = f.PaymentVoucher?.Id, PaymentVoucherType = f.PaymentVoucher?.Type,
                PaymentOrderNumber = a.PaymentOrderId is { } po && pos.TryGetValue(po, out var o) ? o.Number : null, Rounds = f.Rounds, RowVersion = a.RowVersion,
            };
        }).ToList();
    }

    /// <summary>
    /// Dòng phần chi vượt của các khoản, đọc theo đúng tài khoản ghi trên chứng từ, không theo tài khoản đang gán vai trò <see cref="ExcessRole"/>: đổi ánh xạ thì khoản đã quyết toán
    /// trước đó vẫn còn số phải chi bổ sung (L10, rà 30/12/2026). Phần chi vượt là dòng Có của chứng từ quyết toán và dòng Nợ của chứng từ chi bổ sung, trên tài khoản công nợ phải trả
    /// khác TK tạm ứng, đúng nhân viên của khoản; chứng từ đảo thì ngược chiều. Nhờ xét chiều, dòng Nợ phải trả người lao động (trừ lương) của chứng từ quyết toán không bị lẫn vào.
    /// </summary>
    private async Task<List<AdvanceLedgerLine>> ExcessLinesAsync(Guid companyId, IReadOnlyList<AdvanceRequest> list, IReadOnlyList<AdvanceVoucher> vouchers, Guid? advanceAccount, DateOnly day)
    {
        var over = vouchers.Where(v => v.Role is AdvanceVoucherRole.Settlement or AdvanceVoucherRole.Extra).ToList();
        if (over.Count == 0) return [];
        var ids = over.Select(v => v.Id).Distinct().ToList();
        var employee = list.ToDictionary(a => a.Id, a => a.EmployeeId);
        var rows = await (from l in db.JournalLines.AsNoTracking()
                          join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                          join acc in db.Accounts.AsNoTracking() on l.AccountId equals acc.Id
                          where l.CompanyId == companyId && ids.Contains(e.VoucherId) && l.PostingDate <= day && l.PartnerId != null
                                && acc.OpenItemNature == Hak.Domain.Catalog.OpenItemNature.Payable && (advanceAccount == null || l.AccountId != advanceAccount)
                          select new { l.Id, e.VoucherId, l.PartnerId, l.Side, l.Amount, l.PostingDate, l.LineNo }).ToListAsync();
        var byId = over.ToLookup(v => v.Id);
        // Quyết toán: Có; chi bổ sung: Nợ; chứng từ đảo của chúng: ngược lại.
        static Side SideOf(AdvanceVoucher v) => (v.Role == AdvanceVoucherRole.Settlement) == (v.Reverses is null) ? Side.Credit : Side.Debit;
        return rows.Where(r => byId[r.VoucherId].Any(v => employee.TryGetValue(v.AdvanceId, out var emp) && emp == r.PartnerId && r.Side == SideOf(v)))
            .Select(r => new AdvanceLedgerLine(r.Id, r.VoucherId, r.PartnerId, r.Side, r.Amount, r.PostingDate, r.LineNo)).ToList();
    }

    // ------------------------------------------------------------------ đối chiếu, hàng chờ, đóng kỳ

    /// <summary>Số dư từng khoản và các dòng TK tạm ứng không thuộc khoản nào, tại ngày <paramref name="day"/>, dùng cho màn Đối chiếu dữ liệu.</summary>
    internal async Task<(Guid? AccountId, List<AdvanceRow> Rows, List<(Guid VoucherId, Guid? PartnerId, decimal Signed, DateOnly Date)> Stray)> BookAsync(Guid companyId, DateOnly day)
    {
        var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == Role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        if (account is null) return (null, [], []);
        var list = await db.AdvanceRequests.AsNoTracking().Where(a => a.CompanyId == companyId && a.RequestDate <= day).ToListAsync();
        var rows = await RowsCoreAsync(companyId, list, day);
        var ids = list.Select(a => a.Id).ToList();
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => ids.Contains(r.AdvanceId)).ToListAsync();
        var vouchers = list.Count == 0 ? new List<AdvanceVoucher>() : await AdvanceBook.VouchersAsync(db, companyId, list, rounds);
        var owner = vouchers.ToLookup(v => v.Id);
        var employee = list.ToDictionary(a => a.Id, a => a.EmployeeId);
        var stray = (await AdvanceBook.LinesAsync(db, companyId, account.Value, day))
            .Where(l => !owner[l.VoucherId].Any(v => employee[v.AdvanceId] == l.PartnerId && v.Owns(l)))
            .Select(l => (l.VoucherId, l.PartnerId, (int)l.Side * l.Amount, l.PostingDate)).ToList();
        return (account, rows, stray);
    }

    /// <summary>Số khoản và số tiền tạm ứng quá hạn quyết toán tại ngày <paramref name="day"/> (bảng kiểm đóng kỳ).</summary>
    internal async Task<(int Count, decimal Amount)> OverdueAsync(Guid companyId, DateOnly day)
    {
        var list = await db.AdvanceRequests.AsNoTracking().Where(a => a.CompanyId == companyId && a.RequestDate <= day && a.DueDate < day
                                                                      && a.Status != AdvanceStatus.Requested && a.Status != AdvanceStatus.Rejected && a.Status != AdvanceStatus.Cancelled).ToListAsync();
        var rows = (await RowsCoreAsync(companyId, list, day)).Where(r => r.OverdueDays > 0).ToList();
        return (rows.Count, rows.Sum(r => r.Outstanding));
    }

    /// <summary>Đếm việc chờ của màn Tạm ứng: đề nghị chờ duyệt, đã duyệt chờ chi, khoản quá hạn quyết toán, chi vượt chờ chi bổ sung.</summary>
    internal async Task<(int Requested, int ToPay, int Overdue, int Owed)> QueueAsync(Guid companyId, DateOnly today)
    {
        var list = await db.AdvanceRequests.AsNoTracking().Where(a => a.CompanyId == companyId && a.Status != AdvanceStatus.Rejected && a.Status != AdvanceStatus.Cancelled).ToListAsync();
        var requested = list.Count(a => a.Status == AdvanceStatus.Requested);
        var rows = await RowsCoreAsync(companyId, list.Where(a => a.Status != AdvanceStatus.Requested).ToList(), today);
        return (requested, rows.Count(r => r.Status == AdvanceStatus.Approved && !r.PaymentPending), rows.Count(r => r.OverdueDays > 0), rows.Count(r => r.Owed > 0 && !r.SettlementPending));
    }
}
