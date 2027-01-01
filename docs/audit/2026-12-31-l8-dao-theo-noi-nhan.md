# L8: đảo chứng từ điều chỉnh giá trị phiếu nhập theo nơi nhận của hàng đã xuất — 31/12/2026

Nhánh `claude/l8-dao-theo-noi-nhan` (từ main `33c701b`). Chị chốt 31/12/2026, "cách 1". Không migration. Nguồn lỗi: `2026-12-31-sua-loi-gia-thanh-kho.md` (mục L8), `BUG_REGISTER.md` (đợt 30/12).

## Lỗi

Đảo một chứng từ đã điều chỉnh giá trị phiếu nhập (hóa đơn mua, phân bổ chi phí mua, chiết khấu thương mại mua, lần tính giá thành) khi hàng đã nhận điều chỉnh lúc còn trong kho rồi mới xuất:
phần giá trị đã theo hàng xuất sau lần điều chỉnh (`RepriceShift` của `StockService.ReverseValueAdjustmentsAsync`) luôn chuyển từ tồn kho sang giá vốn (632), kể cả khi hàng đó đã xuất vào dở dang (154) của lệnh sản xuất hay chi phí của phiếu sửa chữa. Kết quả: 154 của lệnh giữ phần chi phí đã đảo, 632 bị ghi giảm sai, thẻ giá thành lệnh cao hơn thực tế.

## Quy tắc mới (chị chốt 31/12/2026)

Phần đã theo hàng xuất sau lần điều chỉnh chia cho từng dòng xuất theo lượng đã lấy (cùng phép theo hàng `TraceAsync` lúc ghi sổ, qua cả chuyển kho), rồi theo nơi nhận của dòng xuất:

| Nơi nhận của dòng xuất | Khi đảo chứng từ nguồn |
|---|---|
| Lệnh sản xuất đang chạy | Có TK đối ứng của dòng xuất (154 của lệnh); `IssueCostAdjustments` âm cho đúng dòng xuất, thẻ giá thành trừ theo |
| Phiếu sửa chữa đang mở | Có đúng TK đối ứng của dòng xuất (chi phí sửa chữa); `IssueCostAdjustments` âm, chi phí của phiếu trừ theo |
| Lệnh đã hoàn thành hoặc đóng | Chặn đảo, nêu số lệnh, bảo lập chứng từ điều chỉnh (không có chức năng mở lại lệnh) |
| Phiếu sửa chữa đã đóng | Chặn đảo, nêu số phiếu, bảo lập chứng từ điều chỉnh |
| Kỳ giá thành đã chốt (lần tính còn hiệu lực phủ ngày xuất hoặc ngày đảo) | Chặn đảo, bảo hủy lần tính giá thành rồi đảo, hoặc lập chứng từ điều chỉnh |
| Đã bán, xuất khác, hàng gửi đại lý (157), hàng đã thành tài sản, trả nhà cung cấp, xuất không gắn lệnh hay phiếu sửa chữa | Như quy tắc 21/10/2026: sang giá vốn (chiết khấu mua: tài khoản ghi nhận chiết khấu của lần quyết toán); không ghi `IssueCostAdjustments` |

Phần không theo được tới dòng xuất nào (điều chỉnh ghi khi lô đã hết hàng) vẫn sang giá vốn. Chặn kiểm trước mọi thao tác ghi. Vật tư chưa xuất cho lệnh, phiếu sửa chữa giữ nguyên hành vi.

Đảo phiếu xuất sau khi chứng từ nguồn đã đảo theo quy tắc này bị chặn (`RequireNoIssueAdjustmentsAsync`, dòng âm còn hiệu lực): đảo phiếu sẽ trả hàng về kho theo giá xuất gồm cả phần đã đảo trong khi dở dang của lệnh đã giảm phần đó. Thông báo ghi "(đã đảo)" sau tên chứng từ nguồn và bảo lập chứng từ điều chỉnh.

## Ví dụ số

Nhập 100 kg 1.000.000; phân bổ cước 100.000 khi cả 100 kg còn trong kho (tồn 1.100.000); xuất cả 100 kg cho lệnh đang chạy (154 của lệnh nhận 1.100.000). Đảo bảng phân bổ:

| Bút toán | Trước | Sau |
|---|---|---|
| Đảo bảng phân bổ | Nợ 331 / Có 152 100.000 | như cũ |
| Phần đã theo hàng xuất | Nợ 152 / Có 632 100.000 | Nợ 152 / Có 154 (lệnh) 100.000 |
| Thẻ giá thành lệnh | 1.100.000 | 1.000.000 (`IssueCostAdjustments` −100.000 vào phiếu xuất) |

Nếu lệnh đã hoàn thành: đảo bị chặn. Nếu 100 kg đã bán: Nợ 152 / Có 632 100.000 như cũ.

## Mã

- `StockService.ReverseValueAdjustmentsAsync(ctx, source, date, reason, what)`: thêm tham số `what` (tên chứng từ cho thông báo chặn). Chia phần đã xuất theo dòng xuất, gọi `ReversalTargetsAsync`, chặn bằng `ReversalLocked`, rồi mới ghi dòng âm của lần ghi sổ, dòng `IssueCostAdjustments` âm cho nơi nhận còn mở, và điều chỉnh giá trị lô. `RepriceShift` có thêm `AccountId`, `PartnerId`, `Note` (null = giá vốn như cũ).
- `StockService.ReversalTargetsAsync` (`StockService.IssueTargets.cs`): dùng lại `IssueTargetsAsync` (ngày đảo làm ngày chứng từ), chỉ áp cho phiếu xuất của lệnh (`ProductionOrderIssues`) và phiếu sửa chữa (`AssetRepairMaterials`); `IssueTarget.Lock` (`IssueLock`) do `IssueTargetsAsync` đặt ở các nhánh lệnh đã hoàn thành, phiếu đã đóng, kỳ giá thành đã chốt.
- `StockService.RepriceShiftLinesAsync(shifts, defaultAccount, what)`: dòng bút toán dùng chung cho bốn nơi gọi (Nợ tồn kho / Có nơi nhận hoặc TK mặc định; số âm ngược chiều).
- Nơi gọi: `InvoiceService.PostRepriceShiftAsync` (mặc định COGS), `LandedCostService.ReverseAsync` (COGS), `DiscountAgreementService.OnSettlementReversedAsync` (TK ghi nhận chiết khấu), `ProductionCostService.ReverseAsync` (COGS; bán thành phẩm đã xuất cho lệnh công đoạn sau đang chạy ghi Có 154 của lệnh đó).
- Màn Đối chiếu sản xuất (`ReconciliationCenterService.ProductionAsync`), thẻ giá thành, phần trả lại được, cảnh báo dở dang (`ProductionOrderService.IssueAdjustmentsAsync`), chi phí phiếu sửa chữa (`AssetRepairCosts`) đã cộng `IssueCostAdjustments` theo dấu, nên dòng âm được trừ đúng; không phải sửa.

## Test (SQLite)

| Test | Nội dung |
|---|---|
| `ProductionCostTests.L8_ReversingLandedCost_OfGoodsLaterIssuedToARunningOrder_CreditsTheOrdersWip` | (a) phân bổ: Có 154 11 triệu, 632 = 0, thẻ giá thành, trả lại, cảnh báo dở dang, Đối chiếu sản xuất 66 triệu, hoàn thành lệnh 66 triệu; đảo phiếu xuất sau đó bị chặn, nêu "(đã đảo)" |
| `ProductionCostTests.L8_ReversingLandedCost_AfterTheReceivingOrderCompleted_IsBlocked` | (b) phân bổ: chặn, nêu số lệnh, không ghi gì |
| `ProductionCostTests.L8_ReversingLandedCost_WhenTheIssueIsInACostedPeriod_IsBlocked` | kỳ giá thành đã chốt: chặn |
| `ProductionCostTests.L8_ReversingLandedCost_OfGoodsLaterSold_StillGoesToCogs` | (c) phân bổ: về 632 như cũ |
| `TradeTests.L8_ReversingAPurchaseInvoice_OfGoodsLaterIssuedToARunningOrder_CreditsTheOrdersWip` | (a) hóa đơn mua |
| `TradeTests.L8_ReversingAPurchaseInvoice_AfterTheReceivingOrderCompleted_IsBlocked` | (b) hóa đơn mua |
| `TradeTests.L8_ReversingAPurchaseInvoice_OfGoodsLaterSold_StillGoesToCogs` | (c) hóa đơn mua |
| `TradeTests.L8_ReversingAPurchaseRebate_OfGoodsLaterIssuedToARunningOrder_RestoresTheOrdersWip` | chiết khấu mua, lệnh đang chạy: Nợ lại 154 40.000, TK chiết khấu không đổi |
| `AssetLifecycleTests.L8_ReversingLandedCost_OfAPartLaterIssuedToAnOpenRepair_CreditsTheRepairAccount` | (d) phân bổ, phiếu sửa chữa đang mở |
| `AssetLifecycleTests.L8_ReversingLandedCost_AfterTheReceivingRepairClosed_IsBlocked` | phiếu sửa chữa đã đóng: chặn |
| `AssetLifecycleTests.L8_ReversingAPurchaseInvoice_OfAPartLaterIssuedToAnOpenRepair_CreditsTheRepairAccount` | (d) hóa đơn mua, phiếu sửa chữa đang mở |

Mọi test trên kết thúc bằng `LedgerInvariants.AssertAsync`. Chưa chạy trên PostgreSQL (máy này không có `HAK_TEST_PG`); cần chạy trước khi gộp.

## Cần biết khi dùng

- Đảo hóa đơn mua, bảng phân bổ, chứng từ chiết khấu mua, hủy tính giá thành nay có thể bị chặn ở trường hợp trước đây đảo được: vật tư nhận điều chỉnh lúc còn trong kho, sau đó xuất cho lệnh nay đã hoàn thành, phiếu sửa chữa nay đã đóng, hoặc kỳ giá thành đã chốt. Lập chứng từ điều chỉnh thay vì đảo.
- Số đã đảo trước bản sửa (phần vào lệnh đã ghi Có 632) không tự chữa: cần bút toán điều chỉnh tay Nợ 632 / Có 154 của lệnh nếu lệnh còn chạy.
- Chưa làm, cần chị quyết: phiếu xuất thẳng vào TK dở dang của đối tượng tính giá thành mà không gắn lệnh sản xuất (giá thành theo kỳ, không qua lệnh) — lúc lập chứng từ nguồn phần sau xuất vẫn vào 154 theo TK đối ứng (`IssueTargetsAsync`), nhưng khi đảo vẫn về giá vốn như cũ (đề bài giữ nguyên hành vi với vật tư không xuất cho lệnh, phiếu sửa chữa). Muốn đối xứng thì mở `ReversalTargetsAsync` cho TK dở dang của `CostObject` (kèm kiểm kỳ giá thành đã chốt).
- L9 (phiếu trả vật tư của lệnh nối với dòng xuất gốc trong `TraceAsync`) đã sửa 31/12/2026 (`2026-12-31-l9-noi-phieu-tra.md`); phép chia khi đảo ở đây dùng cùng `TraceAsync` nên theo luôn.
