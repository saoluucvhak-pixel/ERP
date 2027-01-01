using Hak.Application.Setup;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát đợt 23 (P1): danh sách thiết lập, xem trước nhập Excel và lúc lưu dùng cùng một quy tắc ngày hiệu lực, trạng thái hoạt động và năm tài chính.
/// Dựng lại từ Audit23.cs, Policy23.cs, More23.cs của bộ thử, đổi dòng in thành assert. Số liệu giả.
/// </summary>
public class Setup23Tests
{
    [Fact]
    public async Task Checklist_WarehouseWithOnlyAFuturePolicy_IsNotDone_AndSaysWhenItApplies_WithoutChangingHistory()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var svc = new SetupChecklistService(s.Db, h.Clock);   // hôm nay theo đồng hồ thử: 15/03/2026
        var start = new DateOnly(2027, 1, 1);
        if (!await s.Db.FiscalYears.AnyAsync(x => x.CompanyId == h.CompanyId && x.StartDate == start)) await s.Setup.CreateFiscalYearAsync(h.Admin, "Y2027", start, new(2027, 12, 31));
        var wh = await s.Stock.CreateWarehouseAsync(h.Admin, "WH23", "Kho thử");
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh.Id, Domain.Inventory.CostingMethod.Fifo, start, "Áp dụng từ năm 2027");
        var step = (await svc.GetAsync(h.Approver)).Steps.Single(x => x.Key == "stock");
        Assert.False(step.Done);
        Assert.Contains("WH23 (áp dụng từ 01/01/2027)", step.Detail);
        Assert.Equal(ErrorCodes.CostingPolicyMissing, (await Assert.ThrowsAsync<DomainException>(() => s.Stock.MethodForAsync(h.CompanyId, wh.Id, new(2026, 3, 15)))).Code);

        // Đối chứng: khai thêm phương pháp hiệu lực từ đầu năm 2026 thì xong; phương pháp 2027 vẫn giữ nguyên.
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh.Id, Domain.Inventory.CostingMethod.MovingAverage, new(2026, 1, 1), "Bình quân năm 2026");
        Assert.True((await svc.GetAsync(h.Approver)).Steps.Single(x => x.Key == "stock").Done);
        Assert.Equal(Domain.Inventory.CostingMethod.Fifo, await s.Stock.MethodForAsync(h.CompanyId, wh.Id, start));
    }

    [Fact]
    public async Task OpeningStockPreview_ReportsAStoppedWarehouseOnItsLine_AndAPolicyMissingAtTheDateAsANote()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)");
        await s.Setup.CreateAccountAsync(h.Admin, "OPEN", "Trung gian số dư đầu kỳ (thử)");
        var k1 = await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho 1");
        var k2 = await s.Stock.CreateWarehouseAsync(h.Admin, "K2", "Kho 2");
        await s.Setup.CreateFiscalYearAsync(h.Admin, "Y2027", new(2027, 1, 1), new(2027, 12, 31));
        await s.Stock.SetCostingPolicyAsync(h.Admin, k1.Id, Domain.Inventory.CostingMethod.Fifo, new(2026, 1, 1), "Quyết định thử");
        await s.Stock.SetCostingPolicyAsync(h.Admin, k2.Id, Domain.Inventory.CostingMethod.Fifo, new(2027, 1, 1), "Áp dụng năm sau");
        Assert.True((await s.CatalogImport.ImportItemsAsync(h.Admin, [new(2, "VT01", "Dăm gỗ", "tấn", "INV")], commit: true)).Committed);
        await s.Stock.UpdateWarehouseAsync(h.Admin, k1.Id, new("Kho 1", null, true), new("Kho 1", null, false));

        // Trước đây: xem trước 1 dòng hợp lệ, 0 lỗi; lưu mới báo NOT_FOUND. Nay xem trước báo đúng dòng, không lưu.
        OpeningStockRow[] rows = [new(2, "K1", "VT01", "10", "50000000")];
        var preview = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, new(2026, 1, 1), "OPEN", null, rows, false);
        var issue = Assert.Single(preview.Issues);
        Assert.Equal((2, "Kho"), (issue.Line, issue.Field));
        Assert.Contains("ngừng sử dụng", issue.Message);
        var commit = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, new(2026, 1, 1), "OPEN", null, rows, true);
        Assert.False(commit.Committed);
        Assert.Equal(0, await s.Db.StockDocuments.CountAsync(d => d.CompanyId == h.CompanyId));

        // Kho đang dùng nhưng phương pháp chỉ hiệu lực từ 2027: lưu nháp được (ghi chú), ghi sổ mới cần phương pháp.
        var k2Preview = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, new(2026, 1, 1), "OPEN", null, [new(2, "K2", "VT01", "10", "50000000")], false);
        Assert.Empty(k2Preview.Issues);
        Assert.Contains(k2Preview.Notes, n => n.Contains("Kho K2 chưa có phương pháp tính giá hiệu lực tại ngày 01/01/2026") && n.Contains("áp dụng từ 01/01/2027"));
    }

    [Fact]
    public async Task OpeningBalancePreview_DateOutsideAnOpenYear_IsAnIssueBeforeSaving()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        OpeningImportRow[] rows = [new(2, "CASH", Debit: "10000000"), new(3, "EQUITY", Credit: "10000000")];
        var closed = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, new(2031, 1, 1), null, rows, false);
        var issue = Assert.Single(closed.Issues);
        Assert.Equal((0, "Ngày số dư"), (issue.Line, issue.Field));
        Assert.Contains("01/01/2031", issue.Message);
        Assert.False((await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, new(2031, 1, 1), null, rows, true)).Committed);
        // Ngày cắt giữa năm đã mở vẫn được, không ép 01/01.
        Assert.Empty((await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, new(2026, 7, 1), null, rows, false)).Issues);
    }

    [Fact]
    public async Task Checklist_RoleMappedToAStoppedAccount_CountsAsMissing_AndNamesTheAccount()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var svc = new SetupChecklistService(s.Db, h.Clock);
        await s.Setup.CreateAccountAsync(h.Admin, "TM2", "Quỹ phụ (thử)");
        await s.Rules.SetRoleMappingAsync(h.Admin, "CASH_DEFAULT", "TM2");
        var before = (await svc.GetAsync(h.Approver)).Steps.Single(x => x.Key == "roles");
        Assert.DoesNotContain("CASH_DEFAULT → TM2", before.Detail);
        // Màn danh mục đã chặn ngừng TK đang được ánh xạ; dữ liệu cũ (trước khi có chặn, hoặc chuyển từ hệ thống khác) vẫn có thể còn: dựng thẳng trong CSDL thử.
        await Assert.ThrowsAsync<DomainException>(() => s.Setup.UpdateAccountAsync(h.Admin, s.Db.Accounts.First(a => a.CompanyId == h.CompanyId && a.Code == "TM2").Id, "Quỹ phụ (thử)", false));
        await s.Db.Accounts.Where(a => a.CompanyId == h.CompanyId && a.Code == "TM2").ExecuteUpdateAsync(u => u.SetProperty(a => a.IsActive, false));
        var after = (await svc.GetAsync(h.Approver)).Steps.Single(x => x.Key == "roles");
        Assert.False(after.Done);
        Assert.Contains("CASH_DEFAULT → TM2", after.Detail);
    }
}
