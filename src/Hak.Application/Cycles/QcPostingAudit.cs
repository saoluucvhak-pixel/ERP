using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Vấn đề của một dòng phiếu nhập đã ghi sổ so với biên bản kiểm nghiệm.</summary>
public enum QcAuditIssue
{
    /// <summary>Không còn biên bản nào còn hiệu lực.</summary>
    Missing,
    /// <summary>Biên bản còn hiệu lực đạt ít hơn số nhập.</summary>
    Partial,
    /// <summary>Dòng biên bản khác dòng phiếu (vật tư, số nhận): biên bản lập cho phiên bản khác của phiếu.</summary>
    LineChanged,
    /// <summary>Biên bản còn hiệu lực lập sau khi phiếu đã ghi sổ (kết quả mới thay kết quả lúc ghi).</summary>
    ReplacedAfterPosting,
    /// <summary>Biên bản làm căn cứ lúc ghi sổ đã bị hủy sau đó.</summary>
    CancelledAfterPosting,
}

/// <param name="RuleKnown">false: không có lịch sử bật, tắt "bắt buộc kiểm tra chất lượng" trước lúc ghi sổ (dữ liệu nhập từ hệ thống cũ, sao lưu) nên không biết lúc ghi vật tư có bắt buộc không.</param>
public sealed record QcAuditRow(Guid StockDocumentId, string StockNumber, DateOnly PostingDate, string PartnerName, int LineNo, string ItemCode, string ItemName, string Unit, decimal Quantity,
    bool RuleKnown, QcAuditIssue Issue, string? InspectionNumber, decimal? AcceptedQty, string Detail);

/// <summary>
/// ERP 22, nhóm 3: danh sách chỉ đọc các phiếu nhập từ đối tác đã ghi sổ mà vật tư bắt buộc kiểm tra chất lượng lúc ghi nhưng biên bản nay thiếu, đạt thiếu, khác dòng phiếu,
/// bị hủy hoặc bị thay sau khi ghi. Quy định lúc ghi lấy từ nhật ký thao tác (lần bật, tắt gần nhất trước lần ghi sổ, so theo số thứ tự nhật ký), không suy từ cờ hiện tại:
/// thiếu lịch sử thì ghi "chưa rõ". Không phụ thuộc đã có hóa đơn mua. Không sửa gì.
/// </summary>
public sealed class QcPostingAuditService(HakDbContext db)
{
    public async Task<IReadOnlyList<QcAuditRow>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.VoucherView);
        var company = ctx.CompanyId;
        var flagEvents = (await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == company && a.Action == "item.requires_qc" && a.Result == "OK")
            .Select(a => new { a.EntityId, a.Seq, a.DataJson }).ToListAsync())
            .Select(a => (Item: Guid.TryParse(a.EntityId, out var id) ? id : Guid.Empty, a.Seq, Requires: Requires(a.DataJson))).Where(a => a.Item != Guid.Empty).ToList();
        var flagged = await db.Items.AsNoTracking().Where(i => i.CompanyId == company && i.RequiresQc).Select(i => i.Id).ToListAsync();
        var candidates = flagEvents.Where(e => e.Requires == true).Select(e => e.Item).Concat(flagged).ToHashSet();
        if (candidates.Count == 0) return [];

        var docs = await db.StockDocuments.AsNoTracking().Include(d => d.Lines)
            .Where(d => d.CompanyId == company && d.Type == StockDocumentType.Receipt && d.Status == StockDocumentStatus.Posted && d.PartnerId != null && d.ReversesDocumentId == null
                        && d.Lines.Any(l => candidates.Contains(l.ItemId)))
            .OrderByDescending(d => d.PostingDate).ThenByDescending(d => d.Number).Take(ListLimits.Rows).ToListAsync();
        if (docs.Count == 0) return [];
        var docIds = docs.Select(d => d.Id).ToList();
        var docKeys = docIds.Select(id => id.ToString()).ToList();
        var posts = (await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == company && a.Action == "stock.post" && a.Result == "OK" && docKeys.Contains(a.EntityId!))
            .Select(a => new { a.EntityId, a.Seq }).ToListAsync()).GroupBy(a => a.EntityId!).ToDictionary(g => Guid.Parse(g.Key), g => g.Max(a => a.Seq));
        var inspections = await db.GoodsInspections.AsNoTracking().Include(i => i.Lines).Where(i => docIds.Contains(i.StockDocumentId)).ToListAsync();
        var inspKeys = inspections.Select(i => i.Id.ToString()).ToList();
        var inspEvents = (await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == company && (a.Action == "goods_inspection.create" || a.Action == "goods_inspection.cancel") && inspKeys.Contains(a.EntityId!))
            .Select(a => new { a.EntityId, a.Action, a.Seq }).ToListAsync()).ToLookup(a => (Guid.Parse(a.EntityId!), a.Action), a => a.Seq);
        var itemIds = docs.SelectMany(d => d.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var partnerIds = docs.Select(d => d.PartnerId!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);

        var rows = new List<QcAuditRow>();
        foreach (var d in docs)
        {
            long? postSeq = posts.TryGetValue(d.Id, out var ps) ? ps : null;
            var active = inspections.Where(i => i.StockDocumentId == d.Id && !i.IsCancelled).OrderByDescending(i => i.CreatedAt).FirstOrDefault();
            var cancelledAfter = postSeq is { } p0 ? inspections.Where(i => i.StockDocumentId == d.Id && i.IsCancelled && inspEvents[(i.Id, "goods_inspection.cancel")].Any(s => s > p0)).ToList() : [];
            var replacedAfter = active is not null && postSeq is { } p1 && inspEvents[(active.Id, "goods_inspection.create")].Any(s => s > p1);
            foreach (var l in d.Lines.Where(l => candidates.Contains(l.ItemId)).OrderBy(l => l.LineNo))
            {
                // Quy định lúc ghi: lần bật/tắt gần nhất trước lần ghi sổ. Không có lần nào trước đó: vật tư chưa từng bật (mặc định không bắt buộc), trừ khi cờ nay đang bật hoặc có lần
                // bật/tắt sau đó mà không có lịch sử trước (dữ liệu chuyển sang) thì chưa rõ.
                bool known; bool required;
                var before = postSeq is { } p2 ? flagEvents.Where(e => e.Item == l.ItemId && e.Seq < p2).OrderByDescending(e => e.Seq).FirstOrDefault() : default;
                if (postSeq is null) { known = false; required = true; }
                else if (before.Item != Guid.Empty && before.Requires is { } r) { known = true; required = r; }
                else if (items[l.ItemId].RequiresQc || flagEvents.Any(e => e.Item == l.ItemId))
                {
                    // Lần đổi đầu tiên sau lúc ghi là "tắt" thì lúc ghi đang bật mà không có lịch sử; là "bật" thì trước đó đang tắt.
                    var first = flagEvents.Where(e => e.Item == l.ItemId).OrderBy(e => e.Seq).FirstOrDefault();
                    if (first.Item != Guid.Empty && first.Requires == true) { known = true; required = false; }
                    else { known = false; required = true; }
                }
                else { known = true; required = false; }
                if (!required) continue;
                var it = items[l.ItemId];
                QcAuditRow Row(QcAuditIssue issue, string detail, decimal? accepted = null, string? number = null)
                    => new(d.Id, d.Number, d.PostingDate, partners.GetValueOrDefault(d.PartnerId!.Value, ""), l.LineNo, it.Code, it.Name, it.Unit, l.Quantity, known, issue, number ?? active?.Number, accepted, detail);
                foreach (var c in cancelledAfter)
                    rows.Add(Row(QcAuditIssue.CancelledAfterPosting, $"Biên bản {c.Number} hủy sau khi ghi sổ: {c.CancelReason}", c.Lines.FirstOrDefault(x => x.StockLineNo == l.LineNo)?.AcceptedQty, c.Number));
                if (active is null) { rows.Add(Row(QcAuditIssue.Missing, "Không còn biên bản kiểm nghiệm còn hiệu lực.")); continue; }
                var il = active.Lines.FirstOrDefault(x => x.StockLineNo == l.LineNo);
                if (il is null || il.ItemId != l.ItemId || il.ReceivedQty != l.Quantity)
                    rows.Add(Row(QcAuditIssue.LineChanged, il is null ? $"Biên bản {active.Number} không có dòng {l.LineNo}." : $"Biên bản {active.Number} dòng {l.LineNo} ghi vật tư hoặc số nhận khác phiếu.", il?.AcceptedQty));
                else if (il.AcceptedQty < l.Quantity)
                    rows.Add(Row(QcAuditIssue.Partial, $"Đạt {il.AcceptedQty.Vn()}/{l.Quantity.Vn()} {it.Unit}.", il.AcceptedQty));
                if (replacedAfter) rows.Add(Row(QcAuditIssue.ReplacedAfterPosting, $"Biên bản {active.Number} lập sau khi phiếu đã ghi sổ; kết quả lúc ghi đã bị thay.", il?.AcceptedQty));
            }
        }
        return rows;
    }

    private static bool? Requires(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var p in doc.RootElement.EnumerateObject())
                if (string.Equals(p.Name, "requires", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) return p.Value.GetBoolean();
        }
        catch (JsonException) { }
        return null;
    }
}
