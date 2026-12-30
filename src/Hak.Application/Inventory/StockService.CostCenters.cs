using System.Text.Json;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Hak.Application.Accounting;
using Hak.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <summary>
/// Bộ phận của giá vốn hàng bán (anh duyệt 30/12/2026): theo bộ phận của dòng hóa đơn bán. Phiếu xuất ghi sổ trước hóa đơn thì giá vốn ghi theo bộ phận của dòng xuất (hoặc kho),
/// đến khi ghi sổ hóa đơn thì chuyển phần giá vốn đó sang bộ phận của dòng hóa đơn.
/// T5 (rà soát 30/12/2026): kho bình quân cuối tháng, lúc tính giá giá vốn ghi theo bộ phận đã ghi trên dòng xuất rồi chuyển ngay phần của từng dòng hóa đơn đã ghi sổ
/// (theo tỷ lệ số lượng, như lúc ghi sổ hóa đơn) sang bộ phận của dòng đó; phần chưa có hóa đơn luôn ở bộ phận của dòng xuất, nên hóa đơn ghi sổ sau chuyển đúng từ bộ phận đó.
/// Lần tính giá lưu các dòng hóa đơn đã chuyển lúc tính trong <see cref="CostingRun.ResultJson"/> (<c>invoiceLines</c> của từng vật tư); hóa đơn ghi sổ sau khi tính giá chuyển bằng
/// chứng từ riêng của lần tính đó (nguồn HAK.COSTING, khóa "lần tính:hd:hóa đơn"). Hủy lần tính thì đảo mọi chứng từ của nó; đảo hóa đơn thì đảo chứng từ chuyển của hóa đơn,
/// hoặc trả phần lần tính đã chuyển về bộ phận của dòng xuất ("lần tính:dao:hóa đơn"). Mỗi phần chỉ chuyển một lần nên không bộ phận nào nhận hai lần.
/// </summary>
public sealed partial class StockService
{
    /// <summary>Một dòng hóa đơn bán thường đã ghi sổ của một dòng xuất: số lượng tính giá vốn như lúc ghi sổ hóa đơn.</summary>
    internal sealed record InvoicedPart(Guid LineId, Guid? CenterId, decimal Quantity, string InvoiceNo);

    /// <summary>Dòng hóa đơn bán thường đã ghi sổ của các dòng xuất, theo id dòng sổ kho.</summary>
    internal async Task<Dictionary<Guid, List<InvoicedPart>>> SalesInvoicePartsAsync(Guid companyId, IReadOnlyList<StockMovement> issues)
    {
        if (issues.Count == 0) return [];
        var docs = issues.Select(m => m.DocumentId).Distinct().ToList();
        var rows = new List<(Guid Doc, int Line, InvoicedPart Part)>();
        foreach (var chunk in docs.Chunk(500))
            rows.AddRange((await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                                  where i.CompanyId == companyId && i.Kind == InvoiceKind.Sales && i.Purpose == InvoicePurpose.Normal && i.Status == InvoiceStatus.Posted
                                        && l.StockDocumentId != null && l.StockLineNo != null && chunk.Contains(l.StockDocumentId.Value)
                                  select new { Doc = l.StockDocumentId!.Value, Line = l.StockLineNo!.Value, l.Id, l.CostCenterId, Quantity = l.StockQuantity ?? l.BasisQuantity, i.InvoiceNo }).ToListAsync())
                .Select(x => (x.Doc, x.Line, new InvoicedPart(x.Id, x.CostCenterId, x.Quantity, x.InvoiceNo))));
        var byLine = rows.ToLookup(r => (r.Doc, r.Line), r => r.Part);
        return issues.Where(m => byLine.Contains((m.DocumentId, m.LineNo))).ToDictionary(m => m.Id, m => byLine[(m.DocumentId, m.LineNo)].OrderBy(p => p.LineId).ToList());
    }

    /// <summary>Phần giá vốn của một dòng hóa đơn trong giá trị (dương) của dòng xuất: hóa đơn trọn dòng xuất nhận đủ, còn lại theo tỷ lệ số lượng. Cùng công thức ở mọi nơi chuyển bộ phận.</summary>
    private static decimal InvoicedShare(decimal value, decimal invoicedQuantity, decimal issuedQuantity, int dp)
        => invoicedQuantity >= issuedQuantity ? value : MoneyMath.Round(value * invoicedQuantity / issuedQuantity, dp);

    /// <summary>Cặp Nợ, Có cùng tài khoản đối ứng của dòng xuất, chuyển <paramref name="amount"/> từ bộ phận <paramref name="from"/> sang <paramref name="to"/>.</summary>
    private static List<VoucherLineInput> CenterMove(StockMovement mv, Guid? from, Guid? to, decimal amount, string description)
    {
        if (amount == 0 || from == to || mv.CounterAccountId is not { } counter) return [];
        var side = amount > 0;
        return
        [
            new VoucherLineInput(counter, side ? Side.Debit : Side.Credit, Math.Abs(amount), mv.PartnerId, Description: description, CostCenterId: to),
            new VoucherLineInput(counter, side ? Side.Credit : Side.Debit, Math.Abs(amount), mv.PartnerId, Description: description, CostCenterId: from),
        ];
    }

    /// <summary>Lúc tính giá bình quân cuối tháng: chuyển phần của các dòng hóa đơn đã ghi sổ từ bộ phận của dòng xuất sang bộ phận của dòng hóa đơn (T5).</summary>
    private static IEnumerable<VoucherLineInput> CostingCenterMoves(StockMovement mv, decimal value, IReadOnlyList<InvoicedPart> parts, int dp)
        => parts.Where(p => p.CenterId is not null).SelectMany(p => CenterMove(mv, mv.CostCenterId, p.CenterId, InvoicedShare(value, p.Quantity, -mv.Quantity, dp), $"Giá vốn theo bộ phận của HĐ {p.InvoiceNo}"));

    /// <summary>Các dòng hóa đơn lần tính giá đã chuyển bộ phận lúc tính (đọc từ <see cref="CostingRun.ResultJson"/>); null với lần tính giá lập trước bản sửa T5 (không lưu).</summary>
    private static HashSet<Guid>? CostedInvoiceLines(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var found = false;
        var set = new HashSet<Guid>();
        foreach (var row in doc.RootElement.EnumerateArray())
            if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("invoiceLines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            {
                found = true;
                foreach (var x in lines.EnumerateArray()) set.Add(x.GetGuid());
            }
        return found ? set : null;
    }

    /// <summary>Phần chuyển bộ phận của một dòng hóa đơn bán: các dòng bút toán, và lần tính giá cuối tháng đã cho giá trị đó (null: giá có ngay lúc ghi sổ phiếu xuất).</summary>
    internal sealed record CenterShift(IReadOnlyList<VoucherLineInput> Lines, Guid? CostingRunId);

    /// <summary>
    /// Dòng bút toán chuyển giá vốn đã ghi của một dòng xuất sang bộ phận của dòng hóa đơn bán: Nợ, Có cùng tài khoản đối ứng của dòng xuất, khác bộ phận.
    /// Phần chưa có hóa đơn của dòng xuất luôn nằm ở bộ phận đã ghi trên dòng xuất (cả khi tính giá cuối tháng, T5), nên chuyển từ bộ phận đó.
    /// Dòng xuất chưa có giá (kho bình quân cuối tháng) thì không có gì để chuyển: lúc tính giá sẽ chuyển phần của dòng hóa đơn này.
    /// Giá do lần tính giá cuối tháng cho (<see cref="CenterShift.CostingRunId"/>): phần chuyển ghi thành chứng từ riêng của lần tính đó (<see cref="PostRunCenterShiftAsync"/>), để hủy lần tính thì gỡ cùng.
    /// </summary>
    internal async Task<CenterShift> CogsCenterShiftAsync(Guid companyId, Guid issueDocumentId, int lineNo, decimal invoicedQuantity, Guid? invoiceCenter, string description)
    {
        var none = new CenterShift([], null);
        if (invoiceCenter is null) return none;
        var mv = await db.StockMovements.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == companyId && m.DocumentId == issueDocumentId && m.LineNo == lineNo && m.Quantity < 0 && m.ReversesMovementId == null);
        if (mv is null || mv.CounterAccountId is null || mv.CostCenterId == invoiceCenter) return none;
        var valuation = await db.StockValuations.AsNoTracking().FirstOrDefaultAsync(v => v.MovementId == mv.Id && v.VoidedAt == null);
        if (valuation is null || valuation.Value == 0) return none;
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        return new CenterShift(CenterMove(mv, mv.CostCenterId, invoiceCenter, InvoicedShare(-valuation.Value, invoicedQuantity, -mv.Quantity, dp), description), valuation.CostingRunId);
    }

    /// <summary>Hóa đơn bán ghi sổ sau khi kho bình quân đã tính giá (T5): phần chuyển bộ phận là chứng từ của lần tính giá đó, khóa nguồn "lần tính:hd:hóa đơn".</summary>
    internal Task PostRunCenterShiftAsync(SessionContext ctx, Guid runId, CommercialInvoice inv, List<VoucherLineInput> gl)
        => PostCenterMovesAsync(ctx, inv.PostingDate, $"Giá vốn theo bộ phận của HĐ {inv.InvoiceSeries}/{inv.InvoiceNo}", gl, $"{runId}:hd:{inv.Id}");

    /// <summary>
    /// Đảo hóa đơn bán (T5). Phần chuyển bộ phận ghi riêng theo lần tính giá (hóa đơn ghi sổ sau khi tính giá) thì đảo chứng từ đó.
    /// Dòng hóa đơn đã có trong lần tính giá còn hiệu lực (ghi sổ trước khi tính giá) thì phần đó nằm trong bút toán tính giá: lập chứng từ trả về bộ phận của dòng xuất.
    /// Phần chuyển trong chính bút toán hóa đơn (kho tính giá ngay) đảo cùng hóa đơn.
    /// </summary>
    internal async Task RestoreCogsCentersAsync(SessionContext ctx, CommercialInvoice inv, DateOnly date, string reason)
    {
        if (inv.Kind != InvoiceKind.Sales || inv.Purpose != InvoicePurpose.Normal) return;
        var suffix = $":hd:{inv.Id}";
        foreach (var v in await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.SourceSystem == CostingSource && v.Status == VoucherStatus.Posted && v.SourceId!.EndsWith(suffix)).ToListAsync())
            await engine.ReverseCoreAsync(ctx, v.Id, date > v.PostingDate ? date : v.PostingDate, reason, allowModuleOwned: true);

        var lines = await db.CommercialInvoiceLines.AsNoTracking().Where(l => l.InvoiceId == inv.Id && l.StockDocumentId != null && l.StockLineNo != null && l.CostCenterId != null).ToListAsync();
        if (lines.Count == 0) return;
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId));
        var byRun = new Dictionary<Guid, List<VoucherLineInput>>();
        var runs = new Dictionary<Guid, HashSet<Guid>?>();
        foreach (var l in lines)
        {
            var mv = await db.StockMovements.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.DocumentId == l.StockDocumentId && m.LineNo == l.StockLineNo && m.Quantity < 0 && m.ReversesMovementId == null);
            if (mv is null) continue;
            var valuation = await db.StockValuations.AsNoTracking().FirstOrDefaultAsync(v => v.MovementId == mv.Id && v.VoidedAt == null && v.CostingRunId != null);
            if (valuation is null || valuation.Value == 0) continue;
            var runId = valuation.CostingRunId!.Value;
            if (!runs.TryGetValue(runId, out var costed))
            {
                costed = CostedInvoiceLines(await db.CostingRuns.AsNoTracking().Where(r => r.Id == runId && r.Status == CostingRunStatus.Active).Select(r => r.ResultJson).FirstOrDefaultAsync());
                runs[runId] = costed;
            }
            if (costed?.Contains(l.Id) != true) continue;
            var moves = CenterMove(mv, l.CostCenterId, mv.CostCenterId, InvoicedShare(-valuation.Value, l.StockQuantity ?? l.BasisQuantity, -mv.Quantity, dp),
                $"Trả giá vốn về bộ phận của phiếu xuất khi đảo HĐ {inv.InvoiceNo}");
            if (moves.Count == 0) continue;
            if (!byRun.TryGetValue(runId, out var list)) byRun[runId] = list = [];
            list.AddRange(moves);
        }
        foreach (var (runId, gl) in byRun)
            await PostCenterMovesAsync(ctx, date, $"Trả giá vốn về bộ phận của phiếu xuất khi đảo HĐ {inv.InvoiceSeries}/{inv.InvoiceNo}", gl, $"{runId}:dao:{inv.Id}");
    }

    /// <summary>
    /// Hủy lần tính giá (T5): giá trị của lần tính không còn nên đảo mọi chứng từ chuyển bộ phận dựa trên giá trị đó: phần của hóa đơn ghi sổ sau khi tính giá,
    /// phần trả về khi đảo hóa đơn đã có trong lần tính. Bút toán tính giá (đảo riêng) mang phần chuyển của các hóa đơn ghi sổ trước khi tính giá.
    /// Sau khi hủy, giá vốn của các dòng xuất này không còn ở bộ phận nào; tính lại thì chuyển lại từ đầu theo các hóa đơn đang ghi sổ.
    /// </summary>
    private async Task UndoCostingCenterMovesAsync(SessionContext ctx, CostingRun run, string reason)
    {
        var prefix = $"{run.Id}:";
        foreach (var v in await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.SourceSystem == CostingSource && v.Status == VoucherStatus.Posted && v.SourceId!.StartsWith(prefix))
                     .OrderBy(v => v.PostingDate).ToListAsync())
            await engine.ReverseCoreAsync(ctx, v.Id, run.PeriodEnd > v.PostingDate ? run.PeriodEnd : v.PostingDate, reason, allowModuleOwned: true);
    }

    /// <summary>Chứng từ chuyển bộ phận của giá vốn (cùng tài khoản, khác bộ phận). Bộ phận đều chép từ dòng xuất, dòng hóa đơn đã ghi sổ nên là kế thừa (L2).</summary>
    private async Task PostCenterMovesAsync(SessionContext ctx, DateOnly date, string description, List<VoucherLineInput> gl, string sourceId)
        => await engine.WithInheritedCentersAsync(gl.Select(l => l.CostCenterId), () => engine.PostSystemVoucherAsync(ctx,
            new VoucherInput(VoucherTypes.InventoryCosting, date, date, description, gl, SourceSystem: CostingSource, SourceId: sourceId)));

    /// <summary>
    /// L2: bộ phận kế thừa của phiếu kho lúc ghi sổ, đã ngừng dùng vẫn ghi được: dòng trả hàng theo hóa đơn gốc (bộ phận chép từ dòng hóa đơn hoặc dòng xuất),
    /// phiếu của lệnh sản xuất (bộ phận của lệnh). Bộ phận người lập chọn trên phiếu khác và bộ phận mặc định của kho thì vẫn phải đang dùng.
    /// </summary>
    private async Task<List<Guid?>> InheritedCentersAsync(StockDocument doc)
    {
        var result = doc.Lines.Where(l => l.SourceInvoiceId is not null).Select(l => l.CostCenterId).ToList();
        var orders = await db.ProductionOrderIssues.AsNoTracking().Where(i => i.StockDocumentId == doc.Id).Select(i => i.OrderId).ToListAsync();
        result.AddRange(await db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == doc.CompanyId && (orders.Contains(o.Id) || o.ReceiptDocumentId == doc.Id)).Select(o => o.CostCenterId).ToListAsync());
        return result;
    }
}
