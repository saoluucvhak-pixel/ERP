# Sửa lỗi rà soát 30/12/2026, nhóm giá thành và kho — 31/12/2026

Nguồn: bản rà soát trên main `f5d3ef0` (mục 2: C1, C2, T1–T4, L7–L9). Không migration. Chưa chạy build, test (máy sửa không có .NET SDK): cần chạy toàn bộ test trên SQLite và PostgreSQL trước khi gộp.

| Mã | Sau khi sửa | Test |
|---|---|---|
| C1 | `ProductionCostService.ReverseAsync` gọi `stock.RequireNoLockedWipAsync(run.Id)` trước khi đảo (cùng quy tắc HK-01): chênh lệch của bán thành phẩm đã vào dở dang lệnh công đoạn sau nay đã hoàn thành thì chặn hủy lần tính giá thành, nêu số lệnh. | `ProductionCostTests.C1_ReversingTheEarlierStep_AfterTheNextStepsOrderCompleted_IsBlocked` |
| C2 | `StockService.ReverseDocumentAsync` gọi `RequireNoIssueAdjustmentsAsync`: phiếu xuất còn dòng `IssueCostAdjustments` hiệu lực (có `AccountId`, tổng theo chứng từ nguồn và tài khoản khác 0) thì không đảo được; thông báo nêu chứng từ nguồn (bảng phân bổ, hóa đơn, lần tính giá thành, lệnh, chứng từ chiết khấu) phải đảo trước. | `ProductionCostTests.C2_ReversingAnIssue_ThatLaterReceivedLandedCost_IsBlockedUntilTheSourceIsReversed` |
| T1 | Kỳ giá thành đã chốt xét cả ngày chứng từ nguồn: `c.PeriodEnd >= ngày xuất || c.PeriodEnd >= ngày chứng từ` ở `StockService.IssueTargetsAsync` (hóa đơn, chiết khấu mua, phân bổ chi phí mua) và `ProductionCostService.StepIssuedAsync` (giá thành phân bước). `LandedCostService.DestinationsAsync` nay gọi chung `IssueTargetsAsync` (bỏ bản chép quy tắc), giữ không áp ngoại lệ tài sản như trước. `RequireNoLockedWipAsync` đã xét theo `AdjustmentDate` = ngày chứng từ nguồn = ngày của bút toán Nợ 154 sẽ bị đảo, nên giữ nguyên (thêm ngày xuất ở nhánh này sẽ chặn dư: bút toán đảo không chạm kỳ đã chốt). | `ProductionCostTests.T1_LandedCostDatedInACostedPeriod_ForGoodsIssuedLater_GoesToCogs` |
| T2 | Phần sau xuất của hàng gửi đại lý (đối ứng TK vai trò `CONSIGNMENT_GOODS`) vào giá vốn, ghi chú "hàng gửi đại lý". | `TradeTests.T2_LandedCostAfterConsignmentIssue_GoesToCogs_AndConsignmentGoodsStillMatchTheLedger` |
| T3 | `ReconciliationCenterService.ProductionAsync`: chi phí vật tư của lệnh hoàn thành chỉ cộng phiếu xuất, phiếu trả vật tư (bỏ phế liệu thu hồi); cả lệnh đang chạy và lệnh hoàn thành cộng `ProductionOrderService.IssueAdjustmentsAsync` (đến ngày cuối khoảng xem) vào dòng xuất. | `ProductionCostTests.T3_Reconcile_OrderWithScrapRecovery_IsClean`, `ProductionCostTests.T3_Reconcile_OrderThatReceivedLandedCost_CountsItAsMaterial` |
| T4 | Phiếu sửa chữa đã đóng (`RepairStatus.Closed`) không nhận phần sau xuất: vào giá vốn, ghi chú "phiếu sửa chữa … đã đóng" (như lệnh đã hoàn thành). Đảo chứng từ nguồn đã ghi vào chi phí của phiếu nay đã đóng thì chặn ở `RequireNoLockedWipAsync`, nêu số phiếu (như lệnh đã hoàn thành). | `AssetLifecycleTests.T4_LandedCostAfterTheRepairIsClosed_GoesToCogs_AndReversingAnEarlierOneIsBlocked` |
| L7 | Thông báo chặn ở `RequireNoLockedWipAsync` bỏ "Mở lại lệnh rồi đảo", nói rõ lệnh (phiếu sửa chữa) đã hoàn thành không mở lại được, lập chứng từ điều chỉnh thay vì đảo. Sửa cùng các chú thích nói "mở lại lệnh" (`LandedCostService.ReverseAsync`, `InvoiceService.ReverseAsync`). Không viết chức năng mở lại. | Trong test C1 (`DoesNotContain("Mở lại")`) |
| L8 | Đã sửa 31/12/2026 theo "cách 1" chị chốt: phần đã theo hàng xuất sau lần điều chỉnh chia theo nơi nhận (`StockService.ReversalTargetsAsync`, `RepriceShiftLinesAsync`). Xem `2026-12-31-l8-dao-theo-noi-nhan.md`. | `*.L8_*` (11 test) |
| L9 | Không sửa. Xem dưới. | — |

## Lựa chọn ở T2 và lý do

Chọn đưa về giá vốn, không đưa vào sổ hàng gửi (`ConsignmentService.PoolsAsync`):
- Sổ hàng gửi tính giá trị từ phiếu kho và các bảng 01-BH đã ghi giá vốn; giá vốn của mỗi bảng lấy bình quân trên phần còn lại và đã khóa bằng `ConsignmentCost`. Cộng thêm điều chỉnh vào Pool thì phần thuộc hàng đại lý đã bán ở bảng đã ghi sổ không còn chỗ nhận, và các bảng sau tính trên số khác lúc lập (`CheckVoucherAsync`, `LaterCostAsync` phải xét thêm ngày điều chỉnh).
- Giá vốn là cách đã dùng cho mọi nơi nhận không nhận thêm được (hàng trả nhà cung cấp, lệnh đã chốt, kỳ đã chốt), không đổi bút toán nào của 01-BH, nên 157 luôn khớp sổ hàng gửi.
- Đổi lại: phần chi phí của hàng còn nằm ở đại lý vào giá vốn sớm hơn kỳ bán. Muốn theo hàng vào 157 thì cần chị quyết và làm thêm phần Pool nói trên.

## Lý do không sửa L8, L9 (L8 đã sửa sau, xem dưới)

- L8 (đúng là lỗi; **đã sửa 31/12/2026**, chị chốt "cách 1": lệnh đang chạy, phiếu sửa chữa đang mở ghi Có TK đối ứng của dòng xuất kèm `IssueCostAdjustments` âm; lệnh đã hoàn thành, phiếu đã đóng, kỳ giá thành đã chốt thì chặn đảo; đã bán, xuất khác, hàng gửi đại lý về giá vốn như quy tắc 21/10; chi tiết `2026-12-31-l8-dao-theo-noi-nhan.md`). Ghi chú lúc chưa sửa: `ReverseValueAdjustmentsAsync` trả phần đã theo hàng xuất sau lần điều chỉnh dưới dạng `RepriceShift`, và mọi chứng từ nguồn (hóa đơn mua, phân bổ chi phí mua, chiết khấu mua, giá thành) đều chuyển phần này từ tồn kho sang **giá vốn**, kể cả khi hàng xuất vào dở dang của lệnh. Sửa đúng phải chia `RepriceShift` theo nơi nhận (`IssueTargetsAsync`), ghi `IssueCostAdjustments` âm để thẻ giá thành trừ theo, và chặn khi lệnh đã hoàn thành; việc này đổi quy tắc "tính lại đơn giá khi đảo" đã chốt 21/10/2026 ở bốn nơi gọi (`InvoiceService.PostRepriceShiftAsync`, `LandedCostService.ReverseAsync`, `DiscountAgreementService.OnSettlementReversedAsync`, `ProductionCostService.ReverseAsync`). Thay đổi lớn, cần chị duyệt cách hạch toán trước.
- L9 (có thật nhưng nhỏ): `TraceAsync` chỉ theo hàng qua phiếu chuyển kho; phiếu trả vật tư của lệnh là một lô nhập mới nên lượng đã xuất của phiếu nhập gốc không trừ phần đã trả lại. Cước phân bổ sau khi trả vật tư chia cho lệnh theo lượng xuất gộp, phần trả lại (đang nằm kho) không nhận cước. Sửa phải nối phiếu trả với dòng xuất gốc trong `TraceAsync`, hàm lõi dùng cho mọi phép chia tồn/đã xuất; không gọn, cần làm riêng có test cho cả ba cách tính giá.

## Cần biết khi dùng

- Đảo phiếu xuất (mọi loại, kể cả xuất bán) sau khi đã có chi phí ghi sau khi xuất trỏ vào phiếu nay bị chặn; đảo chứng từ nguồn trước. Nguồn không đảo được (giá thành thực tế của lệnh đã hoàn thành) thì lập chứng từ điều chỉnh thay vì đảo phiếu. Dòng ghi trước Phase74 (không có tài khoản) không chặn.
- Phân bổ chi phí mua, chênh giá hóa đơn mua, chiết khấu mua lập với ngày nằm trong kỳ giá thành đã chốt: phần của hàng xuất vào dở dang sau kỳ đó nay vào giá vốn (trước đây vào 154 của kỳ đã chốt).
- Hàng gửi đại lý, phiếu sửa chữa đã đóng: phần sau xuất vào giá vốn, bảng xem trước ghi rõ lý do.
- Màn Đối chiếu phần Sản xuất: lệnh có phế liệu thu hồi, có cước phân bổ không còn báo lệch giả.
- Các tệp không sửa theo đề bài: `StockService.CostCenters.cs`, `StockService.MonthlyCosting.cs`, `StockService.Lots.cs`, `InvoiceService.Adjustments.cs`, `ProductionOrderService.cs` (chỉ gọi `ProductionOrderService.IssueAdjustmentsAsync` sẵn có).
