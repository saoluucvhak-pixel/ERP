using Hak.Application.Assets;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reconciliation;

public sealed partial class ReconciliationCenterService
{
    /// <summary>
    /// Phiếu sửa chữa đã đóng đến hết ngày: phiếu xuất vật tư và chứng từ chi phí gắn kèm phải đã ghi sổ và còn hiệu lực; cách xử lý chi phí (phân bổ nhiều kỳ, tăng nguyên giá) phải có hồ sơ tương ứng.
    /// Phiếu đóng trước khi có mục cách xử lý thì không nhắc phần thiếu chứng từ, vì lúc đó phần mềm chưa cho gắn.
    /// </summary>
    private async Task AssetRepairsAsync(Scope s, Sheet sheet)
    {
        var until = s.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);   // PostgreSQL chỉ nhận mốc UTC
        var repairs = await db.AssetRepairs.AsNoTracking().Include(r => r.Materials).Where(r => r.CompanyId == s.Company && r.Status == RepairStatus.Closed && r.ClosedAt < until).ToListAsync();
        if (repairs.Count == 0) { sheet.Notes.Add("Chưa có phiếu sửa chữa đã đóng."); return; }
        var costs = await AssetRepairCosts.LoadAsync(db, repairs);
        var ids = repairs.Select(r => r.Id).ToList();
        var docIds = repairs.SelectMany(r => r.Materials).Where(m => m.StockDocumentId != null).Select(m => m.StockDocumentId!.Value).Distinct().ToList();
        var docs = await db.StockDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id)).Select(d => new { d.Id, d.Number, d.Status, d.PostingDate }).ToDictionaryAsync(d => d.Id);
        var cards = (await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == s.Company && a.SourceRepairId != null && ids.Contains(a.SourceRepairId.Value)).Select(a => new { a.SourceRepairId, a.Status }).ToListAsync())
            .Where(a => a.Status is AssetStatus.Active or AssetStatus.Disposed).Select(a => a.SourceRepairId!.Value).ToHashSet();
        var improved = (await db.AssetImprovements.AsNoTracking().Where(i => i.CompanyId == s.Company && i.VoidedAt == null && i.RepairId != null).Select(i => i.RepairId!.Value).ToListAsync()).ToHashSet();
        foreach (var r in repairs.OrderBy(r => r.Number, StringComparer.Ordinal))
        {
            var cost = costs[r.Id];
            var target = new ReconcileTarget("assetcycle", OpenType: "assetRepair", OpenId: r.Id);
            var date = r.EndTime is { } done ? DateOnly.FromDateTime(done) : r.ReportedDate;
            // Một phiếu xuất gồm nhiều vật tư chỉ nêu một dòng.
            foreach (var g in cost.Materials.Where(m => m.State != RepairCostState.Booked).GroupBy(m => (r.Materials.First(x => x.Id == m.MaterialId).StockDocumentId, m.State)))
            {
                var doc = docs.GetValueOrDefault(g.Key.StockDocumentId ?? Guid.Empty);
                var number = $"{r.Number}, {doc?.Number}";
                if (g.Key.State == RepairCostState.Void)
                    sheet.Add(ReconcileStatus.Difference, "Phiếu sửa chữa và phiếu xuất kho", number, date, g.Sum(m => r.Materials.Where(x => x.Id == m.MaterialId).Sum(x => x.QtyIssued * x.UnitPrice)), 0,
                        "Phiếu xuất vật tư đã đảo hoặc hủy sau khi phiếu sửa chữa đóng nên vật tư không còn trong chi phí. Lập lại phiếu xuất ở phiếu sửa chữa nếu vật tư đã dùng.", target);
                else
                    sheet.Add(ReconcileStatus.Warning, "Phiếu sửa chữa và phiếu xuất kho", number, date, g.Sum(m => m.Amount), 0,
                        doc?.Status == StockDocumentStatus.Posted ? "Phiếu xuất vật tư chưa có giá xuất kho; chi phí đang tạm tính. Tính giá xuất kho của kỳ." : "Phiếu xuất vật tư chưa ghi sổ; chi phí đang tạm tính theo đơn giá dự toán.", target);
            }
            foreach (var source in cost.Sources.Where(x => !x.Live))
                sheet.Add(ReconcileStatus.Difference, "Phiếu sửa chữa và chứng từ chi phí", $"{r.Number}, {source.VoucherNumber}", source.PostingDate, source.Amount, 0,
                    "Chứng từ chi phí gắn vào phiếu sửa chữa đã bị đảo. Gắn chứng từ thay thế hoặc bỏ dòng này.", target);
            if (r.Nature is null) continue;
            if (cost.Declared > 0)
                sheet.Add(ReconcileStatus.Warning, "Phiếu sửa chữa và chứng từ chi phí", r.Number, date, cost.Declared, 0, "Chi phí nhân công, thuê ngoài khai tay, chưa gắn chứng từ đã ghi sổ.", target);
            if (r.Nature == RepairNature.Prepaid242 && !cards.Contains(r.Id))
                sheet.Add(ReconcileStatus.Warning, "Sửa chữa lớn và thẻ chi phí trả trước", r.Number, date, cost.Total, 0, "Phiếu chọn phân bổ nhiều kỳ nhưng chưa có thẻ chi phí trả trước nào đang dùng gắn với phiếu.", target);
            if (r.Nature == RepairNature.Capitalize && !improved.Contains(r.Id))
                sheet.Add(ReconcileStatus.Warning, "Nâng cấp và nguyên giá tài sản", r.Number, date, cost.Total, 0, "Phiếu chọn tăng nguyên giá nhưng chưa có lần nâng cấp nào còn hiệu lực gắn với phiếu.", target);
        }
        sheet.Notes.Add($"{repairs.Count} phiếu sửa chữa đã đóng, chi phí khớp sổ {costs.Values.Sum(c => c.Booked).Vn()}.");
    }
}
