using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Banking;
using Hak.Application.Common;
using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Loans;
using Hak.Application.Reports;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reconciliation;

/// <summary>Kết luận của một mục hoặc một dòng, theo mức nặng dần: khớp, chờ xử lý hoặc chuyển kỳ hợp lệ, cảnh báo cần người xem, chênh lệch số liệu.</summary>
public enum ReconcileStatus { Matched = 0, CarryOver = 1, Warning = 2, Difference = 3 }

/// <summary>
/// Nơi xử lý một dòng: màn hình, chiều mua hoặc bán, hồ sơ mở thẳng. Màn chưa mở được từng hồ sơ thì mang tab, tài khoản, đối tượng, kỳ, hoặc mẫu báo cáo với ngày bắt đầu.
/// Chỉ mang mã để chọn dòng; quyền vẫn kiểm ở máy chủ của màn đích.
/// </summary>
public sealed record ReconcileTarget(string Screen, string? Kind = null, string? OpenType = null, Guid? OpenId = null, string? Tab = null, Guid? AccountId = null, Guid? PeriodId = null, Guid? ReportId = null, DateOnly? From = null,
    Guid? PartnerId = null)
{
    public static ReconcileTarget Voucher(Guid id) => new("vouchers", OpenType: "voucher", OpenId: id);
    public static ReconcileTarget Invoice(Guid id, bool sales) => new("trade", sales ? "Sales" : "Purchase", "invoice", id);
    public static ReconcileTarget Stock(Guid id) => new("stock", OpenType: "stockDocument", OpenId: id);
    public static ReconcileTarget Ledger(Guid account) => new("ledger", AccountId: account);
}

/// <param name="Check">Phép đối chiếu, ghi hai vế theo thứ tự <paramref name="Left"/> rồi <paramref name="Right"/>.</param>
/// <param name="Unit">Đơn vị tính của số lượng; trống là tiền hạch toán.</param>
/// <param name="Incident">Khóa sự cố: các dòng cùng khóa là một sai lệch của cùng một nguồn (ví dụ một chứng từ lệch ở hai tài khoản), chỉ đếm và cộng tiền một lần.</param>
public sealed record ReconcileLine(ReconcileStatus Status, string Check, string Reference, DateOnly? Date, decimal? Left, decimal? Right, decimal? Difference, string? Unit, string Note, ReconcileTarget Target,
    string? Incident = null);

/// <param name="Count">Số dòng của mọi mức.</param>
/// <param name="WrongCount">Số chứng từ hoặc đối tượng có dòng Chênh lệch; một chứng từ lệch nhiều dòng chỉ đếm một lần.</param>
/// <param name="Amount">Tổng giá trị tuyệt đối của các sự cố Chênh lệch tính bằng tiền: dòng không có khóa sự cố cộng trị tuyệt đối, các dòng cùng một sự cố chỉ cộng một lần số của sự cố.</param>
/// <param name="PendingAmount">Tổng giá trị tuyệt đối của các dòng chờ xử lý, chuyển kỳ và cảnh báo tính bằng tiền.</param>
/// <param name="CarryOverCount">Số dòng Chờ xử lý, chuyển kỳ trên đủ mọi dòng của mục (Lines có thể chỉ là phần đầu), để lọc và xuất không sót mục.</param>
/// <param name="WarningCount">Số dòng Cảnh báo trên đủ mọi dòng của mục.</param>
/// <param name="Truncated">Máy chủ chưa liệt kê hết dòng của mục vì chạm giới hạn an toàn (kể cả khi xem đủ): phải thu hẹp khoảng ngày; biên bản xuất từ mục này chưa đủ.</param>
/// <param name="DataVersion">Dấu phiên bản dữ liệu của lần chạy (xem <see cref="ReconcileReport.DataVersion"/>).</param>
/// <param name="NetAmount">Chênh ròng của các sự cố Chênh lệch tính bằng tiền (vế trái trừ vế phải, có dấu); sai lệch ngược chiều giữa các sự cố không tự triệt tiêu ở <paramref name="Amount"/>.</param>
public sealed record ReconcileItem(string Code, int Group, string Title, ReconcileStatus Status, int Count, int WrongCount, decimal Amount, decimal PendingAmount, string Detail, IReadOnlyList<ReconcileLine> Lines,
    int CarryOverCount = 0, int WarningCount = 0, decimal NetAmount = 0, bool Truncated = false, string? DataVersion = null);

/// <param name="DataVersion">
/// Dấu phiên bản dữ liệu của công ty lúc chạy (số và mốc của bút toán, chứng từ, phiếu kho, phân bổ công nợ). Xem thêm một mục, xuất Excel hay in phải cùng dấu với tổng hợp;
/// khác dấu nghĩa là dữ liệu đã đổi giữa hai lần đọc, phải chạy lại, không ghép số của hai thời điểm.
/// </param>
public sealed record ReconcileReport(DateOnly From, DateOnly To, Guid? PeriodId, int? PeriodNo, int OverdueDays, int Matched, int CarryOver, int Warnings, int Differences, IReadOnlyList<ReconcileItem> Items,
    string? DataVersion = null);

/// <summary>
/// Đối chiếu dữ liệu liên phân hệ: mười lăm cặp giữa màn nghiệp vụ, sổ chi tiết, sổ cái, thuế và báo cáo tài chính ở một kỳ hoặc một khoảng ngày.
/// CHỈ ĐỌC: không sửa, không bù trừ, không lập chứng từ; mỗi dòng nêu nguyên nhân và nơi xử lý. Số liệu lấy từ chính các dịch vụ của từng phân hệ nên không có công thức thứ hai.
/// Nguồn thiếu (chưa khai tài khoản, chưa có mẫu báo cáo) là Cảnh báo "chưa kiểm tra được", không coi là khớp.
/// </summary>
public sealed partial class ReconciliationCenterService(HakDbContext db, LedgerQueryService ledger, StockService stock, SettlementService settlement, AssetService assets, LoanService loans,
    BankReconciliationService bank, InvoiceService invoices, PurchaseMatchService matches, VatService vat, TaxDossierService dossiers, TaxObligationService obligations, ReportService reports,
    Hak.Application.Advances.AdvanceService advances)
{
    /// <summary>Quá số ngày này mà hàng nhận hoặc giao chưa có hóa đơn thì nâng từ chuyển kỳ hợp lệ thành cảnh báo. Người chạy đổi được.</summary>
    public const int DefaultOverdueDays = 30;

    /// <summary>Số dòng chi tiết trả về cho mỗi mục khi chạy toàn bộ; lấy đủ bằng <see cref="ItemAsync"/>.</summary>
    public const int PreviewLines = 100;

    /// <summary>Số bút toán "không qua phân hệ" liệt kê cho mỗi tài khoản lệch khi chạy toàn bộ; <see cref="ItemAsync"/> liệt kê tới <see cref="ListLimits.Rows"/>. Vượt thì có ghi chú.</summary>
    public const int SuspectPreviewLimit = 200;

    /// <param name="Full">Chạy một mục để xem đủ (<see cref="ItemAsync"/>): các danh sách gợi ý không cắt ở mức xem nhanh.</param>
    private sealed record Scope(SessionContext Ctx, DateOnly From, DateOnly To, int OverdueDays, IReadOnlyList<AccountingPeriod> EndedPeriods, AccountingPeriod? LastPeriod, bool Full = false)
    {
        public Guid Company => Ctx.CompanyId;
        public bool Overdue(DateOnly date) => To.DayNumber - date.DayNumber > OverdueDays;
    }

    private sealed class Sheet
    {
        public List<ReconcileLine> Lines { get; } = [];
        public List<string> Notes { get; } = [];
        /// <summary>Số tiền (trị tuyệt đối) và chênh ròng của từng sự cố có khóa <see cref="ReconcileLine.Incident"/>.</summary>
        public Dictionary<string, (decimal Amount, decimal Net)> Incidents { get; } = [];
        /// <summary>Có danh sách chạm giới hạn an toàn nên chưa liệt kê hết.</summary>
        public bool Truncated { get; set; }
        public void Add(ReconcileStatus status, string check, string reference, DateOnly? date, decimal? left, decimal? right, string note, ReconcileTarget target, decimal? difference = null, string? unit = null)
            => Lines.Add(new(status, check, reference, date, left, right, difference ?? (left is { } l && right is { } r ? l - r : null), unit, note, target));
    }

    private sealed record Definition(string Code, int Group, string Title, Func<Scope, Sheet, Task> Run);

    private Definition[] Definitions =>
    [
        new("LEDGER", 1, "Sổ cái, bảng cân đối phát sinh và chứng từ gốc", LedgerAsync),
        new("INVENTORY", 1, "Kho và sổ cái", InventoryAsync),
        new("SUBLEDGER", 1, "Công nợ chi tiết và sổ cái", SubledgerAsync),
        new("ADVANCES", 1, "Sổ theo dõi tạm ứng và sổ cái TK tạm ứng", AdvancesAsync),
        new("ASSETS", 1, "Tài sản, công cụ, chi phí trả trước và sổ cái", AssetsAsync),
        new("ASSET_REPAIRS", 1, "Phiếu sửa chữa tài sản, phiếu xuất kho và chứng từ chi phí", AssetRepairsAsync),
        new("LOANS", 1, "Khế ước vay và sổ cái", LoansAsync),
        new("CASH", 1, "Quỹ tiền mặt, tiền gửi và kiểm kê, sao kê", CashAsync),
        new("PURCHASE", 2, "Mua hàng, nhập kho và hóa đơn mua", PurchaseAsync),
        new("SALES", 2, "Bán hàng, xuất kho và hóa đơn bán", SalesAsync),
        new("EINVOICE", 2, "Hóa đơn bán và hóa đơn điện tử", EInvoiceAsync),
        new("PRODUCTION", 2, "Lệnh sản xuất, kho và giá thành", ProductionAsync),
        new("TAX", 2, "Hóa đơn, bảng kê, tờ khai và sổ thuế", TaxAsync),
        new("PAYROLL", 2, "Bảng lương, chứng từ và thanh toán lương", PayrollAsync),
        new("STATEMENTS", 2, "Báo cáo tài chính và chuyển kỳ", StatementsAsync),
    ];

    public async Task<ReconcileReport> RunAsync(SessionContext ctx, Guid? periodId, DateOnly? from, DateOnly? to, int overdueDays = DefaultOverdueDays, DateOnly? asOf = null)
    {
        var (scope, period) = await ScopeAsync(ctx, periodId, from, to, overdueDays, asOf);
        var version = await DataVersionAsync(ctx.CompanyId);
        var items = new List<ReconcileItem>();
        foreach (var d in Definitions)
        {
            var item = await EvaluateAsync(d, scope);
            items.Add(item with { Lines = item.Lines.Take(PreviewLines).ToList() });
        }
        int Of(ReconcileStatus s) => items.Count(i => i.Status == s);
        return new(scope.From, scope.To, period?.Id, period?.PeriodNo, overdueDays, Of(ReconcileStatus.Matched), Of(ReconcileStatus.CarryOver), Of(ReconcileStatus.Warning), Of(ReconcileStatus.Difference), items, version);
    }

    /// <summary>Chạy lại một mục và trả đủ mọi dòng, để xem hết, xuất Excel hoặc kiểm tra lại sau khi xử lý.</summary>
    public async Task<ReconcileItem> ItemAsync(SessionContext ctx, string code, Guid? periodId, DateOnly? from, DateOnly? to, int overdueDays = DefaultOverdueDays, DateOnly? asOf = null)
    {
        var (scope, _) = await ScopeAsync(ctx, periodId, from, to, overdueDays, asOf);
        var d = Definitions.FirstOrDefault(x => x.Code == code) ?? throw new DomainException(ErrorCodes.NotFound, $"Không có mục đối chiếu {code}.");
        var version = await DataVersionAsync(ctx.CompanyId);
        return await EvaluateAsync(d, scope with { Full = true }) with { DataVersion = version };
    }

    /// <summary>
    /// Dấu phiên bản dữ liệu: đếm và mốc lớn nhất của các bảng mà đối chiếu đọc. Chỉ để phát hiện dữ liệu đổi giữa hai lần đọc; không phải chữ ký, không lưu.
    /// Mỗi lần ghi sổ, đảo, sửa chứng từ, phiếu kho hay phân bổ đều làm đổi ít nhất một thành phần.
    /// </summary>
    private async Task<string> DataVersionAsync(Guid company)
    {
        var entries = await db.JournalEntries.AsNoTracking().Where(e => e.CompanyId == company).GroupBy(_ => 1).Select(g => new { N = g.Count(), At = g.Max(e => e.PostedAt) }).FirstOrDefaultAsync();
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == company).GroupBy(_ => 1).Select(g => new { N = g.Count(), R = g.Sum(v => v.RowVersion) }).FirstOrDefaultAsync();
        var stock = await db.StockDocuments.AsNoTracking().Where(d => d.CompanyId == company).GroupBy(_ => 1).Select(g => new { N = g.Count(), R = g.Sum(d => d.RowVersion) }).FirstOrDefaultAsync();
        var allocs = await db.SettlementAllocations.AsNoTracking().Where(a => a.CompanyId == company).GroupBy(_ => 1).Select(g => new { N = g.Count(), V = g.Count(a => a.VoidedAt != null) }).FirstOrDefaultAsync();
        var raw = $"{entries?.N}|{entries?.At:O}|{vouchers?.N}|{vouchers?.R}|{stock?.N}|{stock?.R}|{allocs?.N}|{allocs?.V}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)))[..16];
    }

    private async Task<(Scope Scope, AccountingPeriod? Period)> ScopeAsync(SessionContext ctx, Guid? periodId, DateOnly? from, DateOnly? to, int overdueDays, DateOnly? asOf)
    {
        ctx.Require(Permissions.ReportView);
        if (overdueDays is < 0 or > 3650) throw new DomainException(ErrorCodes.ValidationFailed, "Số ngày quá hạn phải từ 0 đến 3650.");
        AccountingPeriod? period = null;
        if (periodId is { } id)
        {
            period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại trong công ty.");
            (from, to) = (period.StartDate, period.EndDate);
        }
        // Tại một ngày: số dư đến hết ngày đó, chứng từ phát sinh từ đầu kỳ chứa ngày đó (chưa mở kỳ thì từ đầu tháng).
        if (asOf is { } day)
        {
            if (period is not null || from is not null || to is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn một trong ba: kỳ kế toán, khoảng ngày, hoặc một ngày.");
            var starts = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.StartDate <= day && p.EndDate >= day).Select(p => (DateOnly?)p.StartDate).FirstOrDefaultAsync();
            (from, to) = (starts ?? new DateOnly(day.Year, day.Month, 1), day);
        }
        if (from is not { } f || to is not { } t) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn kỳ kế toán, một ngày, hoặc chọn đủ từ ngày và đến ngày.");
        if (f > t) throw new DomainException(ErrorCodes.ValidationFailed, "Từ ngày phải trước hoặc bằng đến ngày.");
        var ended = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.EndDate >= f && p.EndDate <= t).OrderBy(p => p.EndDate).ToListAsync();
        var last = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == ctx.CompanyId && p.StartDate <= t && p.EndDate >= t);
        return (new Scope(ctx, f, t, overdueDays, ended, last), period);
    }

    private static async Task<ReconcileItem> EvaluateAsync(Definition d, Scope scope)
    {
        var sheet = new Sheet();
        try { await d.Run(scope, sheet); }
        catch (DomainException e) { sheet.Add(ReconcileStatus.Warning, "Chưa kiểm tra được", d.Title, null, null, null, $"Chưa kiểm tra hết mục này: {e.Message}", new(HomeOf(d.Code))); }
        var lines = sheet.Lines.OrderByDescending(l => l.Status).ThenBy(l => l.Difference is null).ThenBy(l => l.Check, StringComparer.Ordinal).ThenBy(l => l.Date).ThenBy(l => l.Reference, StringComparer.Ordinal).ToList();
        var money = lines.Where(l => l.Unit is null && l.Status == ReconcileStatus.Difference).ToList();
        var incidents = money.Where(l => l.Incident is not null).Select(l => l.Incident!).Distinct().Select(k => sheet.Incidents.GetValueOrDefault(k)).ToList();
        var amount = money.Where(l => l.Incident is null).Sum(l => Math.Abs(l.Difference ?? 0)) + incidents.Sum(i => i.Amount);
        var net = money.Where(l => l.Incident is null).Sum(l => l.Difference ?? 0) + incidents.Sum(i => i.Net);
        var pending = lines.Where(l => l.Unit is null && l.Status != ReconcileStatus.Difference).Sum(l => Math.Abs(l.Difference ?? 0));
        return new(d.Code, d.Group, d.Title, lines.Count == 0 ? ReconcileStatus.Matched : lines[0].Status, lines.Count,
            lines.Where(l => l.Status == ReconcileStatus.Difference).Select(l => l.Incident ?? l.Target.OpenId?.ToString() ?? l.Reference).Distinct().Count(), amount, pending, string.Join(" ", sheet.Notes), lines,
            lines.Count(l => l.Status == ReconcileStatus.CarryOver), lines.Count(l => l.Status == ReconcileStatus.Warning), net, sheet.Truncated);
    }

    private static string HomeOf(string code) => code switch
    {
        "INVENTORY" => "stock", "SUBLEDGER" => "arap", "ASSETS" => "depreciation", "ASSET_REPAIRS" => "assetcycle", "LOANS" => "loans", "CASH" => "bank", "PURCHASE" => "procurement", "SALES" => "revenue", "EINVOICE" => "einvoice",
        "PRODUCTION" => "production", "TAX" => "vat", "PAYROLL" => "payroll", "STATEMENTS" => "reports", _ => "tb",
    };

    private async Task<Dictionary<string, Guid>> RolesAsync(Guid companyId, params string[] codes)
        => await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && codes.Contains(m.RoleCode)).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);

    /// <summary>Số dư (Nợ dương) của các tài khoản đến hết một ngày.</summary>
    private async Task<Dictionary<Guid, decimal>> BalancesAsync(Guid companyId, IReadOnlyCollection<Guid> accounts, DateOnly to)
        => (await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate <= to)
                .GroupBy(l => new { l.AccountId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.Side, T = g.Sum(x => x.Amount) }).ToListAsync())
            .GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => (int)x.Side * x.T));
}
