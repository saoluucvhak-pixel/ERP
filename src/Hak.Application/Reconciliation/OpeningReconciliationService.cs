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

/// <summary>Kết quả đối chiếu số dư ban đầu tại ngày cắt dữ liệu <see cref="Cutoff"/> (null: chưa có chứng từ số dư đầu kỳ và người dùng chưa chọn ngày).</summary>
public sealed record OpeningReconcileReport(DateOnly? Cutoff, string Currency, IReadOnlyList<OpeningVoucherInfo> OpeningVouchers, int Matched, int Warnings, int Differences, IReadOnlyList<ReconcileItem> Items);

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
        // Ngày cắt mặc định: ngày sớm nhất của chứng từ số dư đầu kỳ thuộc năm gần nhất có số dư đầu kỳ.
        if (cutoff is null && all.Count > 0)
        {
            var years = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId).ToDictionaryAsync(y => y.Id, y => y.StartDate);
            var latest = all.MaxBy(v => years.GetValueOrDefault(v.FiscalYearId))!.FiscalYearId;
            cutoff = all.Where(v => v.FiscalYearId == latest).Min(v => v.PostingDate);
        }
        var items = new List<ReconcileItem>();
        if (cutoff is not { } day)
        {
            items.Add(Item("OPENING_CUTOFF", "Ngày cắt dữ liệu", [new(ReconcileStatus.Warning, "Chứng từ số dư đầu kỳ", "", null, null, null, null, null,
                "Chưa có chứng từ số dư đầu kỳ. Nhập số dư tài khoản, công nợ ở màn này, hoặc chọn ngày cắt để đối chiếu.", new("opening"))]));
            return Report(null, currency, [], items);
        }
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.CompanyId == ctx.CompanyId && y.StartDate <= day && y.EndDate >= day)
                   ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Ngày {day:dd/MM/yyyy} không thuộc năm tài chính nào của công ty.");
        var opening = all.Where(v => v.FiscalYearId == year.Id).OrderBy(v => v.PostingDate).ThenBy(v => v.Number, StringComparer.Ordinal).ToList();
        var ids = opening.Select(v => v.Id).ToList();
        var oplines = await db.VoucherLines.AsNoTracking().Where(l => ids.Contains(l.VoucherId)).ToListAsync();
        var vouchers = opening.Select(v => new OpeningVoucherInfo(v.Id, v.Number, v.PostingDate, v.Status.ToString(),
            oplines.Where(l => l.VoucherId == v.Id && l.Side == Side.Debit).Sum(l => l.Amount))).ToList();

        var clearing = await ClearingAccountsAsync(ctx.CompanyId, day, oplines.Where(l => l.Side == Side.Debit).Select(l => l.AccountId).Distinct().ToList());
        items.Add(await CutoffAsync(ctx.CompanyId, day, year.StartDate, year.EndDate, opening.Select(v => (v.Id, v.Number, v.PostingDate, v.Status)).ToList(), clearing.Keys.ToList()));
        items.Add(await ClearingAsync(ctx.CompanyId, day, clearing));
        items.Add(await ForeignAsync(ctx.CompanyId, day, currency, opening.Where(v => v.Status == VoucherStatus.Posted).Select(v => v.Id).ToList()));
        foreach (var (code, title) in CenterItems)
        {
            var item = await center.ItemAsync(ctx, code, null, null, null, asOf: day);
            items.Add(item with { Code = "OPENING_" + code, Title = title, Lines = item.Lines.Take(MaxLines).ToList() });
        }
        return Report(day, currency, vouchers, items);
    }

    private static OpeningReconcileReport Report(DateOnly? day, string currency, IReadOnlyList<OpeningVoucherInfo> vouchers, List<ReconcileItem> items)
        => new(day, currency, vouchers, items.Count(i => i.Status == ReconcileStatus.Matched), items.Count(i => i.Status is ReconcileStatus.Warning or ReconcileStatus.CarryOver),
            items.Count(i => i.Status == ReconcileStatus.Difference), items);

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
    private async Task<ReconcileItem> CutoffAsync(Guid companyId, DateOnly day, DateOnly yearStart, DateOnly yearEnd, List<(Guid Id, string Number, DateOnly Date, VoucherStatus Status)> opening, List<Guid> clearing)
    {
        var lines = new List<ReconcileLine>();
        if (opening.Count == 0)
            lines.Add(new(ReconcileStatus.Warning, "Chứng từ số dư đầu kỳ", $"Năm {yearStart:dd/MM/yyyy}–{yearEnd:dd/MM/yyyy}", day, null, null, null, null,
                "Năm tài chính chứa ngày cắt chưa có chứng từ số dư đầu kỳ: số dư sổ cái tại ngày cắt chỉ gồm phát sinh.", new("opening")));
        foreach (var v in opening)
        {
            if (v.Date != day)
                lines.Add(new(ReconcileStatus.Difference, "Ngày chứng từ số dư đầu kỳ và ngày cắt", v.Number, v.Date, null, null, null, null,
                    $"Chứng từ số dư đầu kỳ ghi ngày {v.Date:dd/MM/yyyy}, khác ngày cắt {day:dd/MM/yyyy}: số dư lệch ngày với kho, công nợ, tài sản. Đảo chứng từ rồi nhập lại đúng ngày cắt.", ReconcileTarget.Voucher(v.Id)));
            if (v.Status != VoucherStatus.Posted)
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
