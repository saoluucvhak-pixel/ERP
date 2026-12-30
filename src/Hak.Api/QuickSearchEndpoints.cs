using Hak.Application.Accounting;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

/// <summary>
/// Tìm nhanh dữ liệu nghiệp vụ cho hộp Ctrl+K (đợt 4 tìm kiếm, 28/12/2026): chứng từ, hóa đơn, đối tượng, vật tư, tài khoản, đề nghị mua hàng (29/12/2026) của công ty đang mở,
/// mỗi loại chỉ khi người dùng có quyền xem danh sách đó (cùng quyền với các danh sách tương ứng). Không tìm bảng lương, thuế TNCN từng người (chị chốt 28/12/2026).
/// Cùng cách hiểu ô tìm với các danh sách (<see cref="ListSearch"/>); mỗi loại trả tối đa <see cref="Take"/> dòng và tổng số dòng khớp.
/// </summary>
public static class QuickSearchEndpoints
{
    public const int Take = 5;

    public sealed record Hit(Guid Id, string Code, string Name, string? Note = null, string? Kind = null);
    public sealed record Group(List<Hit> Items, int Total);

    public static void MapQuickSearchEndpoints(this WebApplication app)
    {
        app.MapGet("/api/quick-search", async (HttpContext http, HakDbContext db, string? q) =>
        {
            var ctx = await http.SessionAsync();
            var text = (q ?? "").Trim();
            var find = ListSearch.Parse(text);
            if (text.Length < 2 || find.IsEmpty) return Results.Ok(new { query = text });
            if (find.Errors.Count > 0) return Results.Ok(new { query = text, error = string.Join(" ", find.Errors) });
            var has = (string p) => ctx.Permissions.Contains(p);
            var viewer = has(Permissions.VoucherView);
            var stock = viewer || has(Permissions.StockDocument);
            var company = ctx.CompanyId;

            Group? vouchers = null, invoices = null, partners = null, items = null, accounts = null, requests = null;
            if (viewer)
            {
                var ordered = db.Vouchers.AsNoTracking().Where(v => v.CompanyId == company).OrderByDescending(v => v.PostingDate).ThenByDescending(v => v.Number).ThenByDescending(v => v.Id);
                var ids = await VoucherSearch.FindIdsAsync(db, company, ordered, find);
                var top = ids.Take(Take).ToList();
                var rows = await db.Vouchers.AsNoTracking().Where(v => top.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Description, v.PostingDate }).ToListAsync();
                vouchers = new Group(top.Select(id => rows.First(r => r.Id == id)).Select(v => new Hit(v.Id, v.Number, v.Description, v.PostingDate.ToString("dd/MM/yyyy"))).ToList(), ids.Count);

                var names = await ListPages.PartnersAsync(db, company);
                var invs = (await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == company).OrderByDescending(i => i.PostingDate).ThenByDescending(i => i.Number).ThenByDescending(i => i.Id)
                        .Select(i => new { i.Id, i.Number, i.InvoiceSeries, i.InvoiceNo, i.Description, i.PartnerId, i.Kind, i.PostingDate }).ToListAsync())
                    .Where(i => find.Matches(i.Number, [$"{i.InvoiceSeries}/{i.InvoiceNo}", i.Description, names.Text(i.PartnerId)])).ToList();
                invoices = new Group(invs.Take(Take).Select(i => new Hit(i.Id, $"{i.InvoiceSeries}/{i.InvoiceNo}", names.Text(i.PartnerId)?.Split(" | ")[1] ?? i.Description ?? "", i.PostingDate.ToString("dd/MM/yyyy"), i.Kind.ToString())).ToList(), invs.Count);
            }
            if (stock)
            {
                // Thủ kho (chỉ quyền phiếu kho) thấy khách hàng, nhà cung cấp, không thấy nhân viên, như danh mục đối tượng của họ.
                var ps = (await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == company && (viewer || (p.Roles & (PartnerRoles.Supplier | PartnerRoles.Customer)) != 0))
                        .Select(p => new { p.Id, p.Code, p.Name, p.TaxCode, p.IsActive }).ToListAsync())
                    .Where(p => find.Matches(p.Code, [p.Code, p.Name, viewer ? p.TaxCode : null])).ToList();
                partners = new Group(Ranked(ps, p => p.Code, text).Take(Take).Select(p => new Hit(p.Id, p.Code, p.Name, p.IsActive ? null : "Ngừng dùng")).ToList(), ps.Count);
                var its = (await db.Items.AsNoTracking().Where(i => i.CompanyId == company).Select(i => new { i.Id, i.Code, i.Name, i.Unit, i.IsActive }).ToListAsync())
                    .Where(i => find.Matches(i.Code, [i.Code, i.Name])).ToList();
                items = new Group(Ranked(its, i => i.Code, text).Take(Take).Select(i => new Hit(i.Id, i.Code, i.Name, i.IsActive ? i.Unit : "Ngừng dùng")).ToList(), its.Count);
            }
            if (viewer && has(Permissions.ReportView))
            {
                // Số hiệu tài khoản chỉ khớp từ đầu: gõ 331 ra 331, 3311 chứ không ra 1331, 3331.
                var digits = text.All(char.IsAsciiDigit);
                var acs = (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == company).Select(a => new { a.Id, a.Code, a.Name, a.IsActive }).ToListAsync())
                    .Where(a => digits ? a.Code.StartsWith(text, StringComparison.Ordinal) : find.Matches("", [a.Code, a.Name])).OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
                accounts = new Group(acs.Take(Take).Select(a => new Hit(a.Id, a.Code, a.Name, a.IsActive ? null : "Ngừng dùng")).ToList(), acs.Count);
            }
            if (has(Permissions.ReportView))
            {
                // Đề nghị mua hàng: cùng quyền với danh sách ở màn Mua hàng → Thanh toán; tìm theo số, lý do, bộ phận và mã, tên vật tư trên dòng.
                var reqs = await db.PurchaseRequests.AsNoTracking().Where(r => r.CompanyId == company).OrderByDescending(r => r.RequestDate).ThenByDescending(r => r.Number)
                    .Select(r => new { r.Id, r.Number, r.Reason, r.Department, r.CostCenterId, r.RequestDate, r.Status }).ToListAsync();
                var reqIds = reqs.Select(r => r.Id).ToList();
                // Công ty dùng trung tâm chi phí thì bộ phận nằm ở CostCenterId, chữ Department để trống: tìm theo mã, tên trung tâm chi phí.
                var centers = await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == company).ToDictionaryAsync(c => c.Id, c => $"{c.Code} {c.Name}");
                var goods = (await (from l in db.PurchaseRequestLines join i in db.Items on l.ItemId equals i.Id where reqIds.Contains(l.RequestId) select new { l.RequestId, i.Code, i.Name }).ToListAsync())
                    .ToLookup(x => x.RequestId, x => $"{x.Code} {x.Name}");
                var hit = reqs.Where(r => find.Matches(r.Number, [r.Number, r.Reason, r.Department, r.CostCenterId is { } cc ? centers.GetValueOrDefault(cc) : null, string.Join(" ", goods[r.Id])])).ToList();
                requests = new Group(hit.Take(Take).Select(r => new Hit(r.Id, r.Number, r.Reason, r.RequestDate.ToString("dd/MM/yyyy"), r.Status.ToString())).ToList(), hit.Count);
            }
            return Results.Ok(new { query = text, vouchers, invoices, partners, items, accounts, requests });
        });
    }

    /// <summary>Mã trùng hẳn chữ gõ đứng đầu, rồi mã bắt đầu bằng chữ gõ, rồi theo mã.</summary>
    private static IEnumerable<T> Ranked<T>(IEnumerable<T> rows, Func<T, string> code, string text) =>
        rows.OrderBy(r => string.Equals(code(r), text, StringComparison.OrdinalIgnoreCase) ? 0 : code(r).StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 : 2).ThenBy(code, StringComparer.Ordinal);
}
