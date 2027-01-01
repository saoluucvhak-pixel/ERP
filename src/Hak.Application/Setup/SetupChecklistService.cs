using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Regime;
using Hak.Domain.Rules;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <param name="Key"><c>regime</c>, <c>accounts</c>, <c>roles</c>, <c>stock</c>, <c>vat</c>, <c>closing</c>, <c>approval</c>, <c>operation</c>, <c>opening</c>: màn hình dựa vào đây để mở đúng chỗ xử lý.</param>
/// <param name="Detail">Tình trạng hiện nay; khi chưa xong thì nói còn thiếu gì.</param>
public sealed record SetupStep(string Key, string Title, bool Done, string Detail);
public sealed record SetupChecklist(DateOnly AsOf, bool? VatQuarterly, bool HasFiscalYear, IReadOnlyList<SetupStep> Steps);

/// <summary>
/// Chín việc thiết lập ban đầu của công ty, theo đúng thứ tự phải làm: việc sau dựa vào việc trước. Chỉ đọc; không chặn ghi sổ thay cho các kiểm tra sẵn có của từng phân hệ.
/// </summary>
public sealed class SetupChecklistService(HakDbContext db, IClock clock)
{
    public async Task<SetupChecklist> GetAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.VoucherView);
        var today = clock.Today();
        var company = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => new { c.VatQuarterly, c.RequireDistinctApprover }).FirstAsync();

        var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, today);
        var verified = regime.Status == VerificationStatus.Verified;

        var usable = await db.Accounts.CountAsync(a => a.CompanyId == ctx.CompanyId && a.IsActive && a.IsPostable);

        // Vai trò ánh xạ vào tài khoản đã ngừng dùng hoặc đã thành TK tổng hợp thì chứng từ tự sinh không ghi được: coi như chưa ánh xạ (rà soát đợt 23).
        var mappings = await (from m in db.AccountRoleMappings.AsNoTracking()
                              join a in db.Accounts.AsNoTracking() on m.AccountId equals a.Id
                              where m.CompanyId == ctx.CompanyId
                              select new { m.RoleCode, a.Code, a.IsActive, a.IsPostable }).ToListAsync();
        var mapped = mappings.Where(m => m.IsActive && m.IsPostable).Select(m => m.RoleCode).ToHashSet(StringComparer.Ordinal);
        var stale = mappings.Where(m => !(m.IsActive && m.IsPostable)).OrderBy(m => m.RoleCode, StringComparer.Ordinal).ToList();
        var needed = AccountRoles.Known.Where(r => !r.Optional).ToList();
        var missing = needed.Where(r => !mapped.Contains(r.Code)).ToList();

        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId && w.IsActive).Select(w => new { w.Id, w.Code }).OrderBy(w => w.Code).ToListAsync();
        // Cùng quy tắc với StockService.MethodForAsync: phương pháp có hiệu lực tại ngày (không phải "đã từng khai"); kho chỉ có phương pháp áp dụng từ ngày sau thì chưa xong.
        var policies = await db.CostingPolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.WarehouseId, p.EffectiveFrom }).ToListAsync();
        var unpriced = warehouses.Where(w => !policies.Any(p => p.WarehouseId == w.Id && p.EffectiveFrom <= today))
            .Select(w => policies.Where(p => p.WarehouseId == w.Id).Select(p => (DateOnly?)p.EffectiveFrom).Min() is { } from ? $"{w.Code} (áp dụng từ {from.Vn()})" : w.Code).ToList();

        var closing = await db.ClosingRuleSets.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId).Select(r => new { r.Code, r.Version, r.Status, r.EffectiveFrom, r.EffectiveTo }).ToListAsync();
        var inForce = closing.Where(r => r.Status == RuleStatus.Active && r.EffectiveFrom <= today && (r.EffectiveTo is null || r.EffectiveTo >= today)).OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
        var drafts = closing.Count(r => r.Status == RuleStatus.Draft);

        var (approvalDone, approval) = await ApprovalAsync(ctx.CompanyId, company.RequireDistinctApprover);
        var (operationDone, operation) = await OperationAsync(ctx.CompanyId);

        var year = await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == ctx.CompanyId && f.StartDate <= today && f.EndDate >= today).Select(f => f.Code).FirstOrDefaultAsync();
        var openings = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.VoucherType == VoucherTypes.OpeningBalance && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed)
            .Select(v => new { v.Number, v.Status }).ToListAsync();
        var posted = openings.Where(v => v.Status == VoucherStatus.Posted).Select(v => v.Number).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var waiting = openings.Where(v => v.Status != VoucherStatus.Posted).Select(v => v.Number).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var (openingDone, openingDetail) = await OpeningAsync(ctx.CompanyId, posted, waiting);

        return new SetupChecklist(today, company.VatQuarterly, year is not null,
        [
            new("regime", "Chế độ kế toán đã xác minh", verified, verified ? $"{regime.Code}, phiên bản {regime.VersionCode}." : $"{regime.Code}, phiên bản {regime.VersionCode} chưa được xác minh nên chưa ghi sổ chính thức được."),
            new("accounts", "Hệ thống tài khoản", usable > 0, usable > 0 ? $"{usable} tài khoản chi tiết đang dùng." : "Chưa có tài khoản chi tiết nào. Nhập danh mục từ Excel hoặc thêm từng tài khoản."),
            new("roles", "Vai trò tài khoản bắt buộc", missing.Count == 0, missing.Count == 0 ? $"Đủ {needed.Count} vai trò."
                : $"Còn {missing.Count}/{needed.Count} vai trò chưa ánh xạ, thuộc: {string.Join(", ", missing.Select(r => r.Module).Distinct())}. Phân hệ công ty không dùng thì có thể để sau."
                  + (stale.Count > 0 ? $" Ánh xạ vào TK đã ngừng dùng hoặc không còn là TK chi tiết: {string.Join(", ", stale.Select(m => $"{m.RoleCode} → {m.Code}"))}." : "")),
            new("stock", "Kho và phương pháp tính giá xuất kho", warehouses.Count > 0 && unpriced.Count == 0, warehouses.Count == 0 ? "Chưa có kho nào đang dùng. Công ty không có hàng tồn kho thì không cần làm mục này."
                : unpriced.Count > 0 ? $"Kho chưa có phương pháp hiệu lực tại ngày {today.Vn()}: {string.Join(", ", unpriced)}." : $"{warehouses.Count} kho đã có phương pháp hiệu lực."),
            new("vat", "Kỳ kê khai thuế GTGT", company.VatQuarterly is not null, company.VatQuarterly switch { true => "Theo quý.", false => "Theo tháng.", null => "Chưa chọn kê khai theo tháng hay theo quý." }),
            new("closing", "Bộ quy tắc kết chuyển cuối kỳ", inForce.Count > 0, inForce.Count > 0 ? $"Đang hiệu lực: {string.Join(", ", inForce.Select(r => $"{r.Code} phiên bản {r.Version}"))}."
                : drafts > 0 ? $"Có {drafts} bản nháp chưa kích hoạt." : "Chưa có bộ quy tắc nào đang hiệu lực."),
            new("approval", "Quy trình lập và duyệt", approvalDone, approval),
            new("operation", "Đủ quyền vận hành từ lập đến ghi sổ", operationDone, operation),
            new("opening", "Năm tài chính và số dư đầu kỳ", year is not null && openingDone,
                year is null ? $"Chưa mở năm tài chính chứa ngày {today.Vn()}." : $"Năm {year} đã mở. " + openingDetail),
        ]);
    }

    /// <summary>
    /// Số dư đầu kỳ chỉ coi là xong khi đợt chuyển số đã được người kiểm xác nhận (đối chiếu khớp tổng kiểm soát, đủ dữ liệu) hoặc công ty đã xác nhận không có số đầu kỳ,
    /// và số dư tại ngày cắt không đổi sau lần kiểm. Có chứng từ số dư đầu kỳ đã ghi sổ chưa đủ để kết luận hoàn tất (rà soát đợt 23).
    /// Đợt đã kiểm ở năm đầu tiên thì các năm sau không phải nhập lại số dư đầu kỳ.
    /// </summary>
    private async Task<(bool Done, string Detail)> OpeningAsync(Guid companyId, List<string> posted, List<string> waiting)
    {
        if (waiting.Count > 0) return (false, $"Chứng từ số dư đầu kỳ chưa ghi sổ: {string.Join(", ", waiting)}.");
        var batch = await db.OpeningBatches.AsNoTracking().Where(b => b.CompanyId == companyId && b.Status != OpeningBatch.Cancelled)
            .OrderByDescending(b => b.Status == OpeningBatch.Checked).ThenByDescending(b => b.Cutoff).FirstOrDefaultAsync();
        if (batch is null)
            return (false, posted.Count > 0
                ? $"Số dư đầu kỳ đã ghi sổ ({string.Join(", ", posted)}) nhưng chưa khai đợt chuyển số có tổng kiểm soát từ hệ thống cũ nên chưa kết luận được là đủ và không nhập lặp. Khai đợt và kiểm ở màn Số dư ban đầu."
                : "Chưa khai đợt chuyển số. Nhập số dư ban đầu theo đợt, hoặc công ty mới thành lập thì xác nhận không có số đầu kỳ ở màn Số dư ban đầu.");
        if (batch.Status != OpeningBatch.Checked)
            return (false, $"Đợt chuyển số {batch.Code} (ngày cắt {batch.Cutoff.Vn()}) đang khai, chưa được kiểm. Người kiểm xác nhận khi đối chiếu số dư ban đầu không còn chênh lệch.");
        // Đổi sau lần kiểm: chứng từ số dư đầu kỳ hoặc chứng từ đảo của nó, chứng từ ghi trước ngày cắt, phiếu nhập tồn đầu kỳ (ghi Có TK trung gian của đợt) ghi sổ sau thời điểm kiểm.
        var changed = await db.Vouchers.AsNoTracking()
            .Where(v => v.CompanyId == companyId && v.PostedAt > batch.CheckedAt
                        && (v.PostingDate < batch.Cutoff || v.VoucherType == VoucherTypes.OpeningBalance
                            || (v.ReversesVoucherId != null && db.Vouchers.Any(o => o.Id == v.ReversesVoucherId && o.VoucherType == VoucherTypes.OpeningBalance))))
            .Select(v => v.Number).Take(5).ToListAsync();
        if (batch.ClearingAccountId is { } via)
            changed.AddRange(await db.StockDocuments.AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.PostedAt > batch.CheckedAt && d.PostingDate <= batch.Cutoff && d.Lines.Any(l => l.CounterAccountId == via))
                .Select(d => d.Number).Take(5).ToListAsync());
        if (changed.Count > 0)
            return (false, $"Đợt {batch.Code} đã kiểm nhưng sau đó có chứng từ ghi sổ vào ngày cắt hoặc trước ({string.Join(", ", changed)}): số dư ban đầu đã đổi, cần đối chiếu và kiểm lại.");
        return (true, batch.NoOpening ? $"Đợt {batch.Code} xác nhận công ty không có số đầu kỳ: {batch.NoOpeningReason}"
            : $"Đợt chuyển số {batch.Code} phiên bản {batch.Version} (ngày cắt {batch.Cutoff.Vn()}) đã kiểm khớp tổng kiểm soát." + (posted.Count > 0 ? $" Số dư đầu kỳ: {string.Join(", ", posted)}." : ""));
    }

    /// <summary>
    /// Đủ người vận hành chuỗi lập → gửi → duyệt → ghi sổ (rà soát đợt 23): tách khỏi "đủ người lập và duyệt" của <see cref="ApprovalAsync"/>. Quyền gộp qua mọi vai trò
    /// của người dùng đang hoạt động tại công ty này (thu hồi một vai trò mà quyền còn từ vai trò khác vẫn tính; người ngừng hoạt động, công ty khác không tính).
    /// Cùng các quyền mà <c>AccountingEngine</c> kiểm ở từng bước.
    /// </summary>
    private async Task<(bool Done, string Detail)> OperationAsync(Guid companyId)
    {
        string[] steps = [Permissions.VoucherCreate, Permissions.VoucherSubmit, Permissions.VoucherApprove, Permissions.VoucherPost];
        var held = await (from g in db.UserCompanyRoles join u in db.Users on g.UserId equals u.Id
                          join p in db.Set<RolePermission>() on g.RoleId equals p.RoleId
                          where g.CompanyId == companyId && u.IsActive && steps.Contains(p.Permission)
                          select p.Permission).AsNoTracking().Distinct().ToListAsync();
        var names = new Dictionary<string, string> { [Permissions.VoucherCreate] = "lập", [Permissions.VoucherSubmit] = "gửi duyệt", [Permissions.VoucherApprove] = "duyệt", [Permissions.VoucherPost] = "ghi sổ" };
        var missing = steps.Where(p => !held.Contains(p)).Select(p => names[p]).ToList();
        return missing.Count == 0 ? (true, "Có người được lập, gửi duyệt, duyệt và ghi sổ chứng từ.")
            : (false, $"Chưa có người dùng đang hoạt động nào được {string.Join(", ", missing)} chứng từ: chứng từ sẽ dừng ở bước đó. Cấp vai trò có quyền này ở Quản trị, người dùng và phân quyền.");
    }

    /// <summary>Bật kiểm soát hai người mà không có đủ hai người thì mọi chứng từ dừng ở bước duyệt, nên coi là chưa xong.</summary>
    private async Task<(bool Done, string Detail)> ApprovalAsync(Guid companyId, bool distinct)
    {
        var grants = await (from g in db.UserCompanyRoles join u in db.Users on g.UserId equals u.Id
                            join p in db.Set<RolePermission>() on g.RoleId equals p.RoleId
                            where g.CompanyId == companyId && u.IsActive && (p.Permission == Permissions.VoucherCreate || p.Permission == Permissions.VoucherApprove)
                            select new { g.UserId, p.Permission }).AsNoTracking().Distinct().ToListAsync();
        var makers = grants.Where(g => g.Permission == Permissions.VoucherCreate).Select(g => g.UserId).ToHashSet();
        var approvers = grants.Where(g => g.Permission == Permissions.VoucherApprove).Select(g => g.UserId).ToHashSet();
        if (makers.Count == 0 || approvers.Count == 0) return (false, makers.Count == 0 ? "Chưa có người nào được lập chứng từ." : "Chưa có người nào được duyệt chứng từ.");
        if (!distinct) return (true, "Một người được lập và duyệt chứng từ của mình.");
        return approvers.Any(a => makers.Any(m => m != a)) ? (true, "Người duyệt phải khác người lập, đã có đủ người cho hai việc.")
            : (false, "Đang yêu cầu người duyệt khác người lập, nhưng công ty chỉ có một người làm cả hai việc. Thêm người dùng hoặc đổi quy trình duyệt.");
    }
}
