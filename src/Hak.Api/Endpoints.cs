using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Audit;
using Hak.Application.Exchange;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

public sealed record LoginRequest(string UserName, string Password, string? Device, string? Code = null);
public sealed record BootstrapRequest(string UserName, string FullName, string Password, bool Solo = false);
public sealed record DirectRequest(string? Ticket, string? FullName = null);
public sealed record EnableLoginRequest(string? UserName, string? Password);
public sealed record DisableLoginRequest(string UserName, string Password);
public sealed record SoloOwnerRequest(bool AllowSelfApproval);
public sealed record CreateUserRequest(string UserName, string FullName, string Password, bool IsSystemAdmin = false);
public sealed record GrantRequest(Guid UserId, Guid CompanyId, string RoleCode);
public sealed record ApprovalPolicyRequest(bool RequireDistinctApprover);
public sealed record VatFrequencyRequest(bool Quarterly);
public sealed record LockPeriodRequest(IReadOnlyList<Hak.Application.Setup.CloseConfirmation>? Confirmations, string? Fingerprint);
public sealed record RoleRequest(string Code, string Name, List<string> Permissions);
public sealed record RegimeVersionRequest(string RegimeCode, string RegimeName, string VersionCode, DateOnly EffectiveFrom, DateOnly? EffectiveTo, List<LegalSourceInput> Sources);
public sealed record VerifyRequest(string Note);
public sealed record CompanyRequest(string Code, string Name, string? TaxCode, string FunctionalCurrency, Guid RegimeVersionId);
public sealed record FiscalYearRequest(string Code, DateOnly StartDate, DateOnly EndDate);
public sealed record AccountRequest(string Code, string Name, string? ParentCode, bool IsPostable = true, bool RequiresPartner = false, BalanceDisplay BalanceDisplay = BalanceDisplay.Net,
    OpenItemNature OpenItemNature = OpenItemNature.None, CashKind CashKind = CashKind.None, NegativeBalancePolicy NegativeBalancePolicy = NegativeBalancePolicy.None);
public sealed record PartnerFullUpdateRequest(long RowVersion, string Name, string? TaxCode, bool IsActive, string? Address, string? Phone, string? Email, decimal? CreditLimit, int? PaymentTermsDays, decimal? PaymentDiscountPercent = null, int? PaymentDiscountDays = null, string? PaymentDiscountOptions = null);
public sealed record PartnerCommercialRequest(string? Address, string? Phone, string? Email, decimal? CreditLimit, int? PaymentTermsDays, decimal? PaymentDiscountPercent = null, int? PaymentDiscountDays = null, string? PaymentDiscountOptions = null);
public sealed record PartnerRequest(string Code, string Name, PartnerRoles Roles, string? TaxCode, Guid? GroupId = null);
public sealed record LineRequest(Guid AccountId, string Side, decimal Amount, Guid? PartnerId, string? ForeignCurrency, decimal? ForeignAmount, decimal? ExchangeRate, string? Description, string? CashFlowCode = null, Guid? CostCenterId = null, Guid? SalesContractId = null);
public sealed record VoucherRequest(string VoucherType, DateOnly VoucherDate, DateOnly PostingDate, string Description, List<LineRequest> Lines, Guid? BranchId = null, int? AttachedCount = null);
public sealed record ReasonRequest(string Reason);

/// <summary>Lệnh "xem trước rồi ghi sổ" phải gửi dấu của bảng đã xem: không có dấu nghĩa là số sắp ghi chưa ai nhìn thấy.</summary>
internal static class Seen
{
    public static string Require(string? fingerprint) => string.IsNullOrWhiteSpace(fingerprint)
        ? throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Phải xem trước số liệu rồi mới ghi sổ.") : fingerprint;
}
public sealed record ReopenPeriodRequest(string Reason, bool AcknowledgeIssued = false);
public sealed record VoucherPickRequest(List<Guid>? Ids);
public sealed record ReverseRequest(DateOnly ReversalDate, string Reason);

public sealed record LineDto(int LineNo, Guid AccountId, string Side, decimal Amount, Guid? PartnerId, string? ForeignCurrency, decimal? ForeignAmount, decimal? ExchangeRate, string? Description, string? CashFlowCode = null,
    Guid? SettleJournalLineId = null, DateOnly? DueDate = null, Guid? CostCenterId = null, Guid? SalesContractId = null);
public sealed record VoucherDto(Guid Id, string Number, string VoucherType, string Status, DateOnly VoucherDate, DateOnly PostingDate, string Description,
    decimal TotalDebit, decimal TotalCredit, long RowVersion, Guid? ReversesVoucherId, Guid? AdjustsVoucherId, string? SourceSystem, string? SourceId, List<LineDto> Lines,
    string? BusinessEvent = null, Guid? MainAccountId = null, Guid? PartnerId = null, string? CounterpartyName = null, string? CounterpartyUnit = null, int? AttachedCount = null)
{
    public static VoucherDto From(Voucher v) => new(v.Id, v.Number, v.VoucherType, v.Status.ToString(), v.VoucherDate, v.PostingDate, v.Description,
        v.TotalDebit, v.TotalCredit, v.RowVersion, v.ReversesVoucherId, v.AdjustsVoucherId, v.SourceSystem, v.SourceId,
        v.Lines.OrderBy(l => l.LineNo).Select(l => new LineDto(l.LineNo, l.AccountId, l.Side == Side.Debit ? "D" : "C", l.Amount, l.PartnerId,
            l.ForeignCurrency, l.ForeignAmount, l.ExchangeRate, l.Description, l.CashFlowCode, l.SettleJournalLineId, l.DueDate, l.CostCenterId, l.SalesContractId)).ToList(),
        v.BusinessEvent, v.MainAccountId, v.PartnerId, v.CounterpartyName, v.CounterpartyUnit, v.AttachedCount);
}

public sealed record DataExportRequest(string FileName, string Sheet, int Rows, bool Sensitive = false);

public static class Endpoints
{
    private static VoucherInput ToInput(VoucherRequest r) => new(r.VoucherType, r.VoucherDate, r.PostingDate, r.Description,
        r.Lines.Select(l => new VoucherLineInput(l.AccountId, l.Side switch
        {
            "D" => Side.Debit,
            "C" => Side.Credit,
            _ => throw new DomainException(ErrorCodes.ValidationFailed, $"Chiều '{l.Side}' không hợp lệ (D hoặc C)."),
        }, l.Amount, l.PartnerId, l.ForeignCurrency, l.ForeignAmount, l.ExchangeRate, l.Description, CashFlowCode: l.CashFlowCode, CostCenterId: l.CostCenterId, SalesContractId: l.SalesContractId)).ToList(), r.BranchId, AttachedCount: r.AttachedCount);

    private static async Task<Guid> AdminAsync(HttpContext http)
    {
        SessionContext.MarkSystemAdmin();
        var (user, _) = await http.AuthAsync();
        if (!user.IsSystemAdmin) throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống.");
        return user.Id;
    }

    public static void MapHakEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", (HakRuntimeOptions o) => Results.Ok(new { status = "ok", environment = o.Environment }));

        // ---- authentication & administration ----
        api.MapPost("/setup/bootstrap", async (BootstrapRequest r, SetupService s, AccessModeService m) =>
        {
            var admin = await s.BootstrapAdminAsync(r.UserName, r.FullName, r.Password);
            if (r.Solo) await m.MarkSoloAsync(admin.Id);
            return Results.Ok(new { admin.Id });
        }).RequireRateLimiting("login");
        // Mở trực tiếp: chỉ từ chính máy này và phải có vé một lần do chương trình trên máy ký.
        api.MapPost("/setup/direct", async (HttpContext http, DirectRequest r, AccessModeService m) =>
            http.IsLocalRequest() ? Results.Ok(await m.InitializeDirectAsync(r.Ticket, r.FullName ?? "", "web")) : throw NotLocal()).RequireRateLimiting("login");
        api.MapPost("/auth/direct", async (HttpContext http, DirectRequest r, AccessModeService m) =>
            http.IsLocalRequest() ? Results.Ok(await m.OpenDirectAsync(r.Ticket, "web")) : throw NotLocal()).RequireRateLimiting("login");
        api.MapGet("/admin/access-mode", async (HttpContext http, AccessModeService m) => Results.Ok(await m.InfoAsync((await http.AuthAsync()).User.Id)));
        api.MapPost("/admin/access-mode/login", async (HttpContext http, EnableLoginRequest r, AccessModeService m) =>
        { await m.EnableLoginAsync((await http.AuthAsync()).User.Id, r.UserName, r.Password); return Results.NoContent(); });
        api.MapPost("/admin/access-mode/direct", async (HttpContext http, DisableLoginRequest r, AccessModeService m) =>
        {
            var user = (await http.AuthAsync()).User;
            if (!http.IsLocalRequest()) throw NotLocal();
            await m.DisableLoginAsync(user.Id, r.UserName ?? "", r.Password ?? "", http.ClientSource());
            return Results.NoContent();
        });
        api.MapPost("/admin/companies/{id:guid}/solo-owner", async (HttpContext http, Guid id, SoloOwnerRequest r, AccessModeService m) =>
        { await m.GrantSoloOwnerAsync((await http.AuthAsync()).User.Id, id, r.AllowSelfApproval); return Results.NoContent(); });
        api.MapPost("/auth/login", async (HttpContext http, LoginRequest r, AuthService a) => Results.Ok(await a.LoginAsync(r.UserName, r.Password, r.Device, http.ClientSource(), r.Code))).RequireRateLimiting("login");
        api.MapPost("/auth/logout", async (HttpContext http, AuthService a) => { var (_, s) = await http.AuthAsync(); await a.LogoutAsync(s.Id); return Results.NoContent(); });
        api.MapGet("/me/companies", async (HttpContext http, HakDbContext db) =>
        {
            var (user, _) = await http.AuthAsync();
            // Each company with the user's role names and whether they can open the accounting screens (voucher.view):
            // an "Administrator" grant alone only manages settings, so the screen says so instead of failing with FORBIDDEN.
            var rows = await (from ucr in db.UserCompanyRoles
                              join c in db.Companies on ucr.CompanyId equals c.Id
                              join r in db.Roles on ucr.RoleId equals r.Id
                              where ucr.UserId == user.Id
                              select new { c.Id, c.Code, c.Name, RoleId = r.Id, RoleName = r.Name }).ToListAsync();
            var roleIds = rows.Select(r => r.RoleId).Distinct().ToList();
            var perms = await db.RolePermissions.Where(p => roleIds.Contains(p.RoleId)).Select(p => new { p.RoleId, p.Permission }).ToListAsync();
            return Results.Ok(rows.GroupBy(r => new { r.Id, r.Code, r.Name }).Select(g => new
            {
                g.Key.Id, g.Key.Code, g.Key.Name,
                roles = g.Select(r => r.RoleName).Distinct().ToList(),
                permissions = perms.Where(p => g.Any(r => r.RoleId == p.RoleId)).Select(p => p.Permission).Distinct().ToList(),
            }).OrderBy(c => c.Code).ToList());
        });

        api.MapPost("/admin/users", async (HttpContext http, CreateUserRequest r, SetupService s) =>
            Results.Ok(new { (await s.CreateUserAsync(await AdminAsync(http), r.UserName, r.FullName, r.Password, r.IsSystemAdmin)).Id }));
        api.MapPost("/admin/grants", async (HttpContext http, GrantRequest r, SetupService s) =>
        { await s.GrantRoleAsync(await AdminAsync(http), r.UserId, r.CompanyId, r.RoleCode); return Results.NoContent(); });
        api.MapPost("/admin/regime-versions", async (HttpContext http, RegimeVersionRequest r, SetupService s) =>
            Results.Ok(new { (await s.CreateRegimeVersionAsync(await AdminAsync(http), r.RegimeCode, r.RegimeName, r.VersionCode, r.EffectiveFrom, r.EffectiveTo, r.Sources)).Id }));
        api.MapPost("/admin/regime-versions/{id:guid}/verify", async (HttpContext http, Guid id, VerifyRequest r, SetupService s) =>
        { await s.VerifyRegimeVersionAsync(await AdminAsync(http), id, r.Note); return Results.NoContent(); });
        api.MapPost("/admin/companies", async (HttpContext http, CompanyRequest r, SetupService s) =>
            Results.Ok(new { (await s.CreateCompanyAsync(await AdminAsync(http), r.Code, r.Name, r.TaxCode, r.FunctionalCurrency, r.RegimeVersionId)).Id }));

        // ---- company-scoped configuration & catalog ----
        api.MapGet("/settings/approval", async (HttpContext http, SetupService s) =>
            Results.Ok(new { requireDistinctApprover = await s.GetRequireDistinctApproverAsync(await http.SessionAsync()) }));
        api.MapPut("/settings/approval", async (HttpContext http, ApprovalPolicyRequest r, SetupService s) =>
        { await s.SetRequireDistinctApproverAsync(await http.SessionAsync(), r.RequireDistinctApprover); return Results.NoContent(); });
        api.MapGet("/settings/vat-frequency", async (HttpContext http, SetupService s) => Results.Ok(new { quarterly = await s.GetVatQuarterlyAsync(await http.SessionAsync()) }));
        api.MapPut("/settings/vat-frequency", async (HttpContext http, VatFrequencyRequest r, SetupService s) =>
        { await s.SetVatQuarterlyAsync(await http.SessionAsync(), r.Quarterly); return Results.NoContent(); });
        // Việc thiết lập ban đầu theo thứ tự nghiệp vụ, trạng thái đọc từ dữ liệu hiện có.
        api.MapGet("/settings/setup-checklist", async (HttpContext http, SetupChecklistService s) => Results.Ok(await s.GetAsync(await http.SessionAsync())));
        api.MapPost("/fiscal-years", async (HttpContext http, FiscalYearRequest r, SetupService s) =>
        {
            var fy = await s.CreateFiscalYearAsync(await http.SessionAsync(), r.Code, r.StartDate, r.EndDate);
            return Results.Ok(new { fy.Id, periods = fy.Periods.OrderBy(p => p.PeriodNo).Select(p => new { p.Id, p.PeriodNo, p.StartDate, p.EndDate, status = p.Status.ToString() }) });
        });
        api.MapGet("/periods", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await db.AccountingPeriods.Where(p => p.CompanyId == ctx.CompanyId).OrderBy(p => p.StartDate)
                .Select(p => new { p.Id, p.FiscalYearId, p.PeriodNo, p.StartDate, p.EndDate, status = p.Status.ToString() }).ToListAsync());
        });
        // Bảng kiểm đóng kỳ (Đợt 5): lỗi chặn / cần xác nhận / chuyển kỳ hợp lệ; khóa theo bảng kiểm từ chối khi còn lỗi chặn.
        api.MapGet("/periods/{id:guid}/close-checklist", async (HttpContext http, Guid id, Hak.Application.Setup.PeriodCloseChecklistService s) => Results.Ok(await s.ForPeriodAsync(await http.SessionAsync(), id)));
        // Bảng phụ thuộc việc cuối kỳ: chỉ đọc, không chạy, không hạch toán.
        api.MapGet("/periods/{id:guid}/dependencies", async (HttpContext http, Guid id, Hak.Application.Setup.PeriodDependencyService s) => Results.Ok(await s.BoardAsync(await http.SessionAsync(), id)));
        api.MapPost("/periods/{id:guid}/lock-checked", async (HttpContext http, Guid id, [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] LockPeriodRequest? r, Hak.Application.Setup.PeriodCloseChecklistService s) => { await s.LockCheckedAsync(await http.SessionAsync(), id, r?.Confirmations, r?.Fingerprint); return Results.NoContent(); });
        // Khóa kỳ luôn đi qua bảng kiểm đóng kỳ (không còn đường khóa thẳng bỏ qua lỗi chặn).
        api.MapPost("/periods/{id:guid}/lock", async (HttpContext http, Guid id, [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] LockPeriodRequest? r, Hak.Application.Setup.PeriodCloseChecklistService s) => { await s.LockCheckedAsync(await http.SessionAsync(), id, r?.Confirmations, r?.Fingerprint); return Results.NoContent(); });
        api.MapPost("/periods/{id:guid}/reopen", async (HttpContext http, Guid id, ReopenPeriodRequest r, SetupService s) => { await s.ReopenPeriodAsync(await http.SessionAsync(), id, r.Reason, r.AcknowledgeIssued); return Results.NoContent(); });

        api.MapGet("/accounts", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            return Results.Ok(await db.Accounts.Where(a => a.CompanyId == ctx.CompanyId).OrderBy(a => a.Code)
                .Select(a => new { a.Id, a.Code, a.Name, a.ParentId, a.IsPostable, a.RequiresPartner, a.IsActive, a.ReportTags, a.RowVersion, balanceDisplay = a.BalanceDisplay.ToString(),
                    openItemNature = a.OpenItemNature.ToString(), cashKind = a.CashKind.ToString(), negativeBalancePolicy = a.NegativeBalancePolicy.ToString() }).ToListAsync());
        });
        api.MapPost("/accounts", async (HttpContext http, AccountRequest r, SetupService s) =>
            Results.Ok(new { (await s.CreateAccountAsync(await http.SessionAsync(), r.Code, r.Name, r.ParentCode, r.IsPostable, r.RequiresPartner, r.BalanceDisplay,
                r.OpenItemNature, r.CashKind, r.NegativeBalancePolicy)).Id }));
        api.MapGet("/partners", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            // Thủ kho không xem chứng từ: chỉ mã, tên và vai trò để chọn đối tượng trên phiếu; không có hạn mức, điều khoản, liên hệ, và không có nhân viên.
            if (!ctx.Permissions.Contains(Permissions.VoucherView))
                return Results.Ok(await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && (p.Roles & (PartnerRoles.Supplier | PartnerRoles.Customer)) != 0).OrderBy(p => p.Code)
                    .Select(p => new { p.Id, p.Code, p.Name, p.IsActive, isSupplier = (p.Roles & PartnerRoles.Supplier) != 0, isCustomer = (p.Roles & PartnerRoles.Customer) != 0, isEmployee = false, supplierStatus = p.SupplierStatus.ToString() }).ToListAsync());
            return Results.Ok(await db.BusinessPartners.Where(p => p.CompanyId == ctx.CompanyId).OrderBy(p => p.Code)
                .Select(p => new { p.Id, p.Code, p.Name, p.TaxCode, p.IsActive, p.Address, p.Phone, p.Email, p.CreditLimit, p.PaymentTermsDays, p.PaymentDiscountPercent, p.PaymentDiscountDays, p.PaymentDiscountOptions, p.RowVersion,
                    isSupplier = (p.Roles & PartnerRoles.Supplier) != 0, isCustomer = (p.Roles & PartnerRoles.Customer) != 0, isEmployee = (p.Roles & PartnerRoles.Employee) != 0, supplierStatus = p.SupplierStatus.ToString(), p.SupplierStatusReason }).ToListAsync());
        });
        api.MapPut("/partners/{id:guid}/full", async (HttpContext http, Guid id, PartnerFullUpdateRequest r, SetupService s) =>
        { await s.UpdatePartnerFullAsync(await http.SessionAsync(), id, r.RowVersion, r.Name, r.TaxCode, r.IsActive, r.Address, r.Phone, r.Email, r.CreditLimit, r.PaymentTermsDays, r.PaymentDiscountPercent, r.PaymentDiscountDays, r.PaymentDiscountOptions); return Results.NoContent(); });
        api.MapPut("/partners/{id:guid}/commercial", async (HttpContext http, Guid id, PartnerCommercialRequest r, SetupService s) =>
        { await s.UpdatePartnerCommercialAsync(await http.SessionAsync(), id, r.Address, r.Phone, r.Email, r.CreditLimit, r.PaymentTermsDays, r.PaymentDiscountPercent, r.PaymentDiscountDays, r.PaymentDiscountOptions); return Results.NoContent(); });
        // Cảnh báo tên gần trùng trước khi thêm danh mục; chỉ đọc, không chặn việc thêm.
        api.MapGet("/catalog/similar", async (HttpContext http, SimilarNameKind kind, string name, string? taxCode, Guid? excludeId, SimilarNameService s) =>
            Results.Ok(await s.FindAsync(await http.SessionAsync(), new(kind, name, taxCode, excludeId))));
        api.MapPost("/partners", async (HttpContext http, PartnerRequest r, SetupService s, GroupService g) =>
        {
            var ctx = await http.SessionAsync();
            return Results.Ok(new { id = await g.CreateInGroupAsync(ctx, Hak.Domain.Catalog.GroupDomain.Partner, r.GroupId, async () => (await s.CreatePartnerAsync(ctx, r.Code, r.Name, r.Roles, r.TaxCode)).Id) });
        });

        // ---- vouchers (Accounting Engine) ----
        // Paged list: filters by date, status, type, account and text (number / description); total is the full match count.
        api.MapGet("/vouchers", async (HttpContext http, HakDbContext db, DateOnly? from, DateOnly? to, string? status, string? type,
            Guid? accountId, string? text, int? skip, int? take, string? after, string? madeBy, bool? newest) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var q = db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId);
            if (from is not null) q = q.Where(v => v.PostingDate >= from);
            if (to is not null) q = q.Where(v => v.PostingDate <= to);
            var statuses = QueryLists.Enums<VoucherStatus>(status);   // một hoặc nhiều trạng thái: "Submitted,Approved"
            if (statuses.Count > 0) q = q.Where(v => statuses.Contains(v.Status));
            var types = QueryLists.Parts(type);   // một hoặc nhiều loại: "CR,CP"
            if (types.Length > 0) q = q.Where(v => types.Contains(v.VoucherType));
            if (!string.IsNullOrWhiteSpace(madeBy)) q = VoucherSearch.MadeBy(db, q, madeBy);
            if (accountId is not null) q = q.Where(v => v.Lines.Any(l => l.AccountId == accountId));
            var size = Math.Clamp(take ?? 200, 1, 1000);
            var offset = Math.Max(skip ?? 0, 0);
            var sorted = newest == true ? q.OrderByDescending(v => v.PostingDate).ThenByDescending(v => v.Number).ThenByDescending(v => v.Id) : q.OrderBy(v => v.PostingDate).ThenBy(v => v.Number).ThenBy(v => v.Id);
            // Tải tiếp theo dòng cuối chỉ dùng cho danh sách mới nhất trước; màn Chứng từ lật trang theo số thứ tự.
            var rest = newest == true && ListCursor.Parse(after) is { } c ? sorted.Where(v => v.PostingDate < c.Date || (v.PostingDate == c.Date && (string.Compare(v.Number, c.Number) < 0 || (v.Number == c.Number && v.Id.CompareTo(c.Id) < 0)))) : null;
            var find = ListSearch.Parse(text, VoucherSearch.Fields).ThrowIfInvalid();
            var hits = find.IsEmpty ? null : await VoucherSearch.FindIdsAsync(db, ctx.CompanyId, sorted, find);   // tìm không phân biệt dấu; chỉ đọc đủ dòng của trang cần xem
            var (page, total, next) = await ListPages.PageAsync(sorted.Include(v => v.Lines), rest?.Include(v => v.Lines), hits, offset, size, v => new ListCursor(v.PostingDate, v.Number, v.Id));
            // Tổng Nợ của toàn bộ kết quả lọc (cột Số tiền trên màn), không chỉ trang đang xem.
            // Màn Chứng từ lật trang theo số thứ tự nên tính ở mỗi trang; danh sách tải tiếp (after) thì giữ tổng của lần đầu.
            var debits = rest is null ? await sorted.Select(v => new { v.Id, v.TotalDebitStored }).ToListAsync() : null;   // tổng Nợ lưu sẵn (Phase69)
            var sums = debits is null ? null : ListSum.Of(ListSum.Matching(debits, hits, v => v.Id), [new("debit", v => v.TotalDebitStored)]);
            return Results.Ok(new { items = page.Select(VoucherDto.From), total, skip = offset, take = size, next, sums });
        });
        // Đọc lại đúng các chứng từ đã chọn để in, xuất (POST vì danh sách khóa dài; không ghi gì). Khóa của công ty khác coi như không có.
        api.MapPost("/vouchers/pick", async (HttpContext http, VoucherPickRequest r, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var ids = (r.Ids ?? []).Distinct().ToList();
            if (ids.Count > 20_000) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn tối đa 20.000 chứng từ một lần.");
            var found = new List<Voucher>(ids.Count);
            foreach (var part in ids.Chunk(500))
                found.AddRange(await db.Vouchers.AsNoTracking().Include(v => v.Lines).Where(v => v.CompanyId == ctx.CompanyId && part.Contains(v.Id)).ToListAsync());
            return Results.Ok(found.Select(VoucherDto.From));
        });
        api.MapGet("/vouchers/{id:guid}", async (HttpContext http, Guid id, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var v = await db.Vouchers.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Chứng từ không tồn tại.");
            return Results.Ok(VoucherDto.From(v));
        });
        api.MapGet("/vouchers/{id:guid}/history", async (HttpContext http, Guid id, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await db.VoucherHistory.Where(h => h.CompanyId == ctx.CompanyId && h.VoucherId == id).OrderBy(h => h.VoucherRowVersion)
                .Select(h => new { h.Action, from = h.FromStatus.ToString(), to = h.ToStatus.ToString(), h.Note, h.UserId, h.At, h.VoucherRowVersion }).ToListAsync());
        });
        api.MapPost("/vouchers", async (HttpContext http, VoucherRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.CreateDraftAsync(await http.SessionAsync(), ToInput(r)))));
        // Hỏi trước khi lưu: có chứng từ nào cùng nội dung chưa (POST vì mang theo nội dung chứng từ; không ghi gì).
        api.MapPost("/vouchers/suspects", async (HttpContext http, VoucherRequest r, HakDbContext db, Guid? excludeId) =>
            Results.Ok(await VoucherSuspects.FindAsync(db, await http.SessionAsync(), ToInput(r), excludeId)));
        api.MapPut("/vouchers/{id:guid}", async (HttpContext http, Guid id, long rowVersion, VoucherRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.UpdateDraftAsync(await http.SessionAsync(), id, rowVersion, ToInput(r)))));
        api.MapPost("/vouchers/{id:guid}/adjust", async (HttpContext http, Guid id, VoucherRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.CreateAdjustmentAsync(await http.SessionAsync(), id, ToInput(r)))));
        api.MapPost("/vouchers/{id:guid}/validate", async (HttpContext http, Guid id, AccountingEngine e) =>
            Results.Ok(await e.ValidateAsync(await http.SessionAsync(), id)));
        // Thao tác của người dùng trên chứng từ BẮT BUỘC mang rowVersion đã xem (thiếu → 400, cũ → 409); lệnh nội bộ gọi thẳng AccountingEngine với version tùy chọn.
        api.MapPost("/vouchers/{id:guid}/submit", async (HttpContext http, Guid id, long rowVersion, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.SubmitAsync(await http.SessionAsync(), id, rowVersion))));
        api.MapPost("/vouchers/{id:guid}/approve", async (HttpContext http, Guid id, long rowVersion, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.ApproveAsync(await http.SessionAsync(), id, rowVersion))));
        api.MapPost("/vouchers/{id:guid}/reject", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.RejectAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/vouchers/{id:guid}/recall", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.RecallAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/vouchers/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.CancelAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/vouchers/{id:guid}/post", async (HttpContext http, Guid id, long rowVersion, AccountingEngine e) =>
        {
            var j = await e.PostAsync(await http.SessionAsync(), id, rowVersion);
            return Results.Ok(new { journalEntryId = j.Id, j.PostingDate, j.VoucherNumber });
        });
        api.MapPost("/vouchers/{id:guid}/reverse", async (HttpContext http, Guid id, ReverseRequest r, AccountingEngine e) =>
            Results.Ok(VoucherDto.From(await e.ReverseAsync(await http.SessionAsync(), id, r.ReversalDate, r.Reason))));

        // ---- reports ----
        api.MapGet("/reports/trial-balance", async (HttpContext http, DateOnly from, DateOnly to, bool? rollup, LedgerQueryService q) =>
        {
            var tb = await q.TrialBalanceAsync(await http.SessionAsync(), from, to, rollup ?? false);
            return Results.Ok(new
            {
                tb.From, tb.To, tb.IsBalanced, rows = tb.Rows, groups = tb.Groups,
                totals = new { tb.TotalOpeningDebit, tb.TotalOpeningCredit, tb.TotalPeriodDebit, tb.TotalPeriodCredit, tb.TotalClosingDebit, tb.TotalClosingCredit },
            });
        });
        api.MapGet("/reports/general-journal", async (HttpContext http, DateOnly from, DateOnly to, LedgerQueryService q) =>
            Results.Ok(await q.GeneralJournalAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/reports/main-ledger", async (HttpContext http, Guid accountId, DateOnly from, DateOnly to, LedgerQueryService q) =>
            Results.Ok(await q.MainLedgerAsync(await http.SessionAsync(), accountId, from, to)));
        api.MapGet("/reports/special-journals", async (HttpContext http, DateOnly from, DateOnly to, SpecialJournalService s) =>
            Results.Ok(await s.ReportAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/reports/special-journal-form", async (HttpContext http, Hak.Domain.Ledger.SpecialJournal journal, DateOnly from, DateOnly to, Guid? accountId, string? columns, SpecialJournalService s) =>
            Results.Ok(await s.FormAsync(await http.SessionAsync(), journal, from, to, accountId, VatEndpoints.ParseIds(columns) ?? [])));

        // ---- JSON exchange ----
        api.MapPost("/exchange/journal-vouchers", async (HttpContext http, bool commit, JournalVoucherPackageService svc) =>
        {
            var ctx = await http.SessionAsync();
            using var reader = new StreamReader(http.Request.Body);
            var result = await svc.ProcessAsync(ctx, await reader.ReadToEndAsync(), commit);
            return Results.Text(result.ToJson(), "application/json");
        }).LargeBody();

        // ---- data export ----
        // Xin phép + ghi nhật ký trước khi trình duyệt dựng tệp Excel: quyền data.export do máy chủ quyết định, không chỉ ẩn nút (SEC-02).
        // Mốc nhật ký cùng công ty. Chỉ trả định danh, không trả nội dung nhật ký.
        api.MapGet("/exports/version", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync();
            var last = await db.AuditLogs.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Action != "data.export")
                .OrderByDescending(x => x.Seq).Select(x => x.Id).FirstOrDefaultAsync();
            return Results.Ok(new { version = $"{ctx.CompanyId:N}/{ctx.UserId:N}/{last:N}" });
        });
        api.MapPost("/exports", async (HttpContext http, DataExportRequest r, DataExportService s) =>
            Results.Ok(await s.AuthorizeAsync(await http.SessionAsync(), r.FileName, r.Sheet, r.Rows, r.Sensitive)));

        // ---- audit ----
        api.MapGet("/audit/verify", async (HttpContext http, AuditService a) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.AuditView);
            var broken = await a.VerifyChainAsync(ctx.CompanyId);
            return Results.Ok(new { intact = broken is null, firstBrokenSeq = broken });
        });
    }

    private static Hak.Domain.Common.DomainException NotLocal() => new(Hak.Domain.Common.ErrorCodes.Unauthenticated, "Mở trực tiếp chỉ dùng được trên chính máy cài ERP.");
}
