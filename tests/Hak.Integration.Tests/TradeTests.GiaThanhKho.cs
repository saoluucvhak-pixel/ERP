using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Sửa lỗi rà soát 30/12/2026, nhóm giá thành và kho: T2 (`docs/audit/2026-12-31-sua-loi-gia-thanh-kho.md`).</summary>
public partial class TradeTests
{
    /// <summary>
    /// T2: lô 10 tấm 1.000, gửi đại lý 4 tấm (Nợ hàng gửi đi bán 400), sau đó cước 100 phân bổ cho lô: 60 vào tồn kho, 40 của hàng đang gửi vào giá vốn, ghi chú "hàng gửi đại lý".
    /// Sổ hàng gửi của bảng 01-BH chỉ tính giá trị phiếu kho, nên tài khoản hàng gửi vẫn khớp, không treo 40.
    /// </summary>
    [Fact]
    public async Task T2_LandedCostAfterConsignmentIssue_GoesToCogs_AndConsignmentGoodsStillMatchTheLedger()
    {
        using var fx = await SetupAsync();
        fx.H.Acc["GOODSOUT"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "GOODSOUT", "Hàng gửi đi bán (thử)")).Id;
        await fx.S.Rules.SetRoleMappingAsync(fx.H.Admin, ConsignmentService.GoodsRole, "GOODSOUT");
        var k = await Warehouse137Async(fx, "K-1", CostingMethod.Fifo);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var sent = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, k, D(3, 2), D(3, 2), "Gửi đại lý",
            [new StockLineInput(fx.Add, 4, null, fx.A("GOODSOUT"))], PartnerId: fx.H.Partner["KH01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, sent.Id);
        var (cost, _) = await FreightAsync(fx, 100, D(3, 3));

        var draft = await Landed(fx).SaveDraftAsync(fx.H.Preparer, new LandedCostInput(D(3, 4), LandedCostBasis.Value, "Cước", [new(cost, 100)], [new(r.Id, 1)]));
        var part = Assert.Single(Assert.Single((await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id)).Targets).Issued);
        Assert.Equal(("COGS", 40m), (part.AccountCode, part.Amount));
        Assert.Equal("hàng gửi đại lý", part.Note);
        var done = await Landed(fx).PostAsync(fx.H.Approver, draft.Id, (await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id)).Fingerprint, draft.RowVersion);

        Assert.Equal((660m, 400m, 40m), (await fx.Bal("INV"), await fx.Bal("GOODSOUT"), await fx.Bal("COGS")));
        Assert.Equal(fx.A("COGS"), (await fx.S.Db.IssueCostAdjustments.AsNoTracking().SingleAsync(a => a.SourceId == done.Id)).AccountId);
        var viewer = fx.H.Auditor with { Permissions = new HashSet<string>([.. fx.H.Auditor.Permissions, Permissions.ReportView]) };
        var goods = await new ConsignmentService(fx.S.Db, fx.S.Engine, fx.Inv, fx.S.Audit, fx.H.Clock).GoodsAsync(viewer, D(3, 31));
        Assert.Equal(((decimal?)400m, 400m, (decimal?)0m), (Assert.Single(goods.Rows).Value, goods.LedgerBalance, goods.Difference));
        await Reconciled137Async(fx);
    }
}
