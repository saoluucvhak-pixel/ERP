# L9: nối phiếu trả nguyên vật liệu vào phiếu xuất của lệnh khi chia chi phí ghi sau — 31/12/2026

Nhánh `claude/l9-noi-phieu-tra` (từ main `cac2b97`). Chị chốt 31/12/2026. Không migration. Nguồn lỗi: `2026-12-31-sua-loi-gia-thanh-kho.md` (mục L9), `BUG_REGISTER.md` (đợt 30/12).

## Lỗi

`StockService.TraceAsync` (theo hàng của một phiếu nhập để chia một khoản chênh giá trị thành phần còn tồn và phần đã xuất) chỉ theo hàng qua phiếu chuyển kho. Phiếu trả nguyên vật liệu của lệnh sản xuất
(`ProductionDocumentKind.MaterialReturn`) là một lô nhập mới không nối với gì, nên lượng "đã xuất" của phiếu nhập gốc không trừ phần lệnh đã trả lại. Chi phí ghi sau khi trả
(phân bổ chi phí mua, chênh giá hóa đơn mua, chiết khấu mua, giá thành thực tế) chia cả cho lệnh theo lượng xuất gộp; hàng đã về kho không nhận phần nào.

## Quy tắc mới (chị chốt 31/12/2026)

Phần lệnh đã trả lại kho được coi là đã về kho: theo hàng đi tiếp sang lô của phiếu trả, như hàng về kho nhận của phiếu chuyển kho. Từ lô đó:

| Hàng trả lại lúc ghi chứng từ nguồn | Phần chênh của nó |
|---|---|
| Còn trong kho | Vào giá trị tồn: `StockValueAdjustments` trên lô của phiếu trả (cùng cơ chế với phần "held" của phiếu chuyển kho) |
| Đã xuất tiếp cho lệnh khác đang chạy, phiếu sửa chữa đang mở | Vào TK nhận hàng của dòng xuất mới (154 của lệnh mới), `IssueCostAdjustments` vào dòng xuất đó |
| Đã bán, xuất khác | Giá vốn (hoặc theo `IssueTargetsAsync` như mọi dòng xuất) |

Chỉ phần lệnh còn dùng ở lại dòng xuất gốc. Đảo chứng từ nguồn (L8) dùng cùng phép theo hàng nên trừ đúng nơi: lô phiếu trả còn hàng thì trừ giá trị lô, phần lô đó đã xuất tiếp sau lần điều chỉnh thì theo nơi nhận của dòng xuất mới.

**Chia phần trả cho dòng xuất** (`StockService.ReturnedFromAsync`): giá phiếu trả là giá bình quân của phần lệnh đang giữ (`ProductionOrderService.CreateReturnAsync`, `ReturnableCoreAsync`: giá trị đã xuất cho lệnh, gồm `IssueCostAdjustments` vào 154 của lệnh, trừ các phiếu trả trước). Nên mỗi phiếu trả lấy của từng dòng xuất cùng lệnh, cùng vật tư, ghi trước nó, theo tỷ lệ lượng dòng đó còn ở lệnh (đã xuất trừ phần các phiếu trả trước đã lấy); dòng cuối nhận phần lẻ để tổng bằng đúng số trả. Phần của một lô nhập trong dòng xuất về kho cùng tỷ lệ (dòng xuất lấy hàng của nhiều lô thì mỗi lô trả lại một phần như nhau).

Chỉ phiếu trả đã ghi sổ, chưa đảo, và dòng xuất của phiếu đã ghi sổ, chưa đảo. Phiếu xuất chờ giá tháng (`pendingFrom`) chưa tính là đã xuất nên không xét phiếu trả của nó (phiếu trả cần giá xuất nên thực tế không có); lô phiếu trả theo tiếp bằng `InStockQuantityAsync`, `ConsumedByAsync` với cùng `pendingFrom`. Dòng xuất không thuộc lệnh, lệnh không có phiếu trả của vật tư đó: kết quả như trước.

## Ví dụ số

1/3 nhập 100 kg 1.000.000; 2/3 xuất 100 kg cho lệnh A; 5/3 lệnh A trả 40 kg (400.000); 10/3 phân bổ cước 100.000 cho phiếu nhập 1/3.

| | Trước | Sau |
|---|---|---|
| 154 lệnh A | Nợ 100.000 (100 kg) | Nợ 60.000 (60 kg) |
| 152 (lô phiếu trả 40 kg) | 0 | Nợ 40.000 |
| Thẻ giá thành A | 700.000 cho 60 kg | 660.000 |
| Phần còn trả được của A | 60 kg 700.000 | 60 kg 660.000 |

Nếu 40 kg trả lại đã xuất cho lệnh B đang chạy trước 10/3: 40.000 vào 154 của B. Nếu đã bán: 40.000 vào 632. Bình quân tức thời mà kho còn 50 kg khác lúc B lấy 40 kg: B chỉ mang 40/90 của lô phiếu trả (17.778), 22.222 ở lại trên lô phiếu trả.

## Mã

- `StockService.TraceAsync`: dòng xuất (không phải chuyển kho) có phần trả lại thì phần đó vào hàng đợi theo hàng với lô của phiếu trả (`Arrive`), phần còn lại vào `Issued` (phần lẻ dưới 0,0001 bỏ).
- `StockService.ReturnedFromAsync` (tệp mới `StockService.MaterialReturns.cs`): lượng mỗi phiếu trả lấy lại từ từng dòng xuất, theo quy tắc trên.
- Không đổi nơi gọi: mọi phép chia tồn/đã xuất đi qua `TraceAsync` (`SplitAsync`/`PriceDifferenceSplitAsync`, `AdjustReceiptValueAsync`, `IssuedFromAsync` → `IssuedSharesAsync`, `IssueDestinationsAsync`, `IssuedAfterAsync`, `LandedCostService.IssuedAsync`/`IssuedAccountsAsync`, `ProductionCostService.StepIssuedAsync`, `ReverseValueAdjustmentsAsync` + `ReversalTargetsAsync` (L8), `IssuingDocumentsAsync`). `IssueTargetsAsync`, `ReversalTargetsAsync` nhận dòng xuất mới (của lệnh B, phiếu bán) như mọi dòng xuất. `ReturnableCoreAsync`, thẻ giá thành, `AssetRepairCosts` chỉ cộng `IssueCostAdjustments` của dòng xuất nên tự đúng.
- Trả vật tư cho phiếu sửa chữa: repo không có luồng trả (phiếu sửa chữa chỉ có `AssetRepairMaterials` xuất); không làm gì thêm.

## Test (SQLite)

| Test | Nội dung |
|---|---|
| `ProductionCostTests.L9_FreightAfterAMaterialReturn_SplitsBetweenTheOrderAndTheReturnedStock` | (a) bình quân tức thời: 60.000 vào 154, 40.000 lô phiếu trả, thẻ giá thành, phần trả được 660.000, hoàn thành lệnh 660.000, 154 về 0 |
| `ProductionCostTests.L9_Fifo_ReturnedGoodsIssuedToAnotherRunningOrder_CarryTheirFreightThere` | (b), (e) FIFO: hàng trả xuất cho lệnh B trước cước → 40.000 vào B |
| `ProductionCostTests.L9_MovingAverage_ReturnedGoodsMixWithNewStock_SplitByAverageConsumption` | (e) bình quân tức thời có hàng khác trộn: 60.000 / 17.778 / 22.222 |
| `ProductionCostTests.L9_MonthlyAverage_FreightAfterAMaterialReturn_SplitsBetweenTheOrderAndTheReturnedStock` | (e) bình quân cuối tháng: xuất 3, tính giá tháng 3, trả 5/4, cước 10/4 |
| `ProductionCostTests.L9_ReturnedGoodsSold_TakeTheirFreightToCogs` | (c) hàng trả lại rồi bán → 40.000 vào 632 |
| `ProductionCostTests.L9_ReversingTheFreight_TakesItBackFromTheOrderTheReturnedStockAndTheNextOrder` | (d) đảo cước sau khi 30/40 kg trả lại đã xuất cho lệnh B: A −60.000, B −30.000 (Có 154), lô phiếu trả −10.000 |
| `ProductionCostTests.L9_OrdersWithoutReturns_KeepTheirShare` | (f) lệnh không trả giữ đúng phần như trước (50.000), lệnh có trả 30.000 + 20.000 tồn |
| `ProductionCostTests.L9_OrderWithoutReturn_TakesTheWholeFreightAsBefore` | (f) FIFO, không có phiếu trả: cả 100.000 vào 154 |
| `TradeTests.L9_PurchasePriceDifference_AfterAMaterialReturn_GoesPartlyToTheReturnedStock` | chênh giá hóa đơn mua: cảnh báo trước ghi sổ 40.000 tồn / 60.000 đã xuất, ghi sổ, đảo hóa đơn về đúng số cũ |

Mọi test kết thúc bằng đối chiếu kho (`ReconcileAsync`, chênh 0) và `LedgerInvariants.AssertAsync`. Bảy test đầu hỏng trên mã cũ (đã thử). Không test cũ nào phải sửa. Chưa chạy trên PostgreSQL (máy này không có `HAK_TEST_PG`); cần chạy trước khi gộp.

## Cần biết khi dùng

- Số đã ghi trước bản sửa (cước, chênh giá đã chia cả cho lệnh dù lệnh đã trả một phần) không tự chữa; đảo rồi ghi lại chứng từ nguồn nếu còn đảo được, hoặc lập chứng từ điều chỉnh.
- Chưa làm (có trước L9, không thuộc phạm vi): chứng từ nguồn ghi **trước** khi lệnh trả vật tư (phần chênh đã vào 154 của lệnh, giá phiếu trả mang theo một phần) rồi đảo **sau** khi trả: đảo vẫn trừ cả phần đó ở 154 của lệnh, lô phiếu trả giữ phần đã mang về. Tổng vẫn khớp sổ cái, chỉ lệch giữa lệnh và tồn kho. Muốn sửa phải theo cả dòng `IssueCostAdjustments` qua phiếu trả khi đảo; cần chị duyệt. **Đã sửa 01/01/2027 (anh chọn cách 1): `2027-01-01-erp16-dao-cuoc-sau-tra-vat-tu.md`.**
- Vật tư tính giá đích danh: phần trả chia theo lượng của dòng xuất, không theo từng lô (giá phiếu trả cũng tính bình quân, không theo lô). Một dòng xuất lấy hàng của nhiều phiếu nhập mà chỉ trả lại lô của một phiếu thì phép chia không theo đúng lô vật lý.
- Phiếu trả lập nháp rồi lệnh lại xuất thêm trước khi ghi sổ phiếu trả: giá phiếu trả tính theo các dòng xuất lúc lập, phép chia theo các dòng xuất ghi trước phiếu trả lúc ghi sổ; hai bên có thể lệch nhỏ.
