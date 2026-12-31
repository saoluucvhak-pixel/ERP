# Ô lô, số sê-ri ở các màn lập phiếu kho thay người dùng (31/12/2026)

Nhánh `claude/o-seri-lo-cac-man`, từ main `ee4404c` (sau PR 224). Không có migration. Bổ sung hai chỗ thiếu ở mục "Cần biết khi dùng" của `2026-12-31-sua-loi-bo-phan-lo-seri.md` (T11, T12).
Vật tư thường (không bật theo dõi lô, số sê-ri) không đổi gì: không có ô lô, nội dung gửi lên không có `lots`, máy chủ không đọc sổ lô.

## Cách làm đã chọn

Ghi lô, số sê-ri **lúc lập phiếu ở màn gốc**, máy chủ ghi vào dòng phiếu kho nháp (`StockLineInput.Lots` → `LotsJson`), cùng cách các API trả hàng, nhập thành phẩm của PR 224 đã nhận `lots`.
Không làm thêm đường "sửa lô trên phiếu nháp ở màn Kho": phiếu do chức năng khác lập vẫn không sửa riêng ở màn Kho như cũ (`EnsureEditableAsync`), nên mọi lô, số sê-ri đi một đường, và các phiếu trả vẫn được kiểm lô theo chứng từ gốc lúc lập.
Phiếu nháp lập trước bản này mà thiếu số sê-ri: hủy phiếu nháp (màn Kho, hoặc hủy phiếu giao hàng), lập lại ở màn gốc kèm số sê-ri.

## Màn hình

Ô dùng chung `web/src/LotField.tsx` (cùng cách gõ `parseLots` của màn Kho: lô "mã: số lượng: ngày sản xuất: hạn dùng" cách nhau dấu chấm phẩy; số sê-ri cách nhau dấu phẩy), đọc ô bằng `lineLots` (`lots.ts`): gõ sai báo lỗi kèm tên dòng, không coi là trống; đã ghi thì tổng phải bằng số lượng dòng. Chỉ hiện với vật tư `tracksLot`/`tracksSerial`.

| Màn | Ô | Gửi lên |
|---|---|---|
| Sản xuất › lệnh › Nhu cầu nguyên vật liệu | cột "Lô, số sê-ri xuất" cho từng vật tư còn phải xuất, nút "Gợi ý lô" (hạn gần nhất, `/stock/lots/suggest`) | `POST /production/orders/{id}/issues` thêm `lots: [{ itemId, lots }]` |
| Sản xuất › Trả nguyên vật liệu thừa | cột "Lô, số sê-ri trả", hiện các lô còn trả được, nút "Điền lô" | `lines[].lots` (đã có) |
| Sản xuất › Nhập thành phẩm một đợt, Hoàn thành lệnh | ô lô, sê-ri thành phẩm (hoàn thành: chỉ phần nhập thêm; đã nhập đủ qua các đợt thì không gửi) | `lots` (đã có) |
| Sản xuất › Phế liệu thu hồi | ô lô, sê-ri của phế liệu | `lines[].lots` (đã có) |
| Doanh thu › Lập phiếu giao hàng | cột "Lô, số sê-ri" từng dòng, nút "Gợi ý lô" theo kho của lệnh | `lines[].lots` mới trên `DeliveryLineInput` |
| Tài sản › Bảo trì › Xuất vật tư (phiếu sửa chữa) | ô lô, sê-ri cho từng vật tư chờ xuất, nút "Gợi ý lô" theo kho đã chọn | `lots: [{ materialId, lots }]` mới trên `RepairIssueRequest` |
| Hóa đơn › Điều chỉnh › Trả hàng (bán và mua) | ô "Lô trả"/"Số sê-ri trả", hiện các lô còn trả được, nút "Điền lô" | `lots` (đã có) |

Vật tư theo số sê-ri ở phiếu xuất: ô bắt buộc ngay trên web (máy chủ vẫn cho lưu nháp, chặn lúc ghi sổ như T12). Vật tư theo lô để trống: lúc ghi sổ tự chọn lô hạn gần nhất như cũ. Phiếu trả để trống: máy chủ lấy khi chỉ có một cách hiểu, không thì báo các lô còn trả được.

## API, máy chủ

- `ProductionOrderService.CreateIssueAsync(..., IReadOnlyList<ItemLotsInput>? lots)`: lô theo vật tư, mỗi vật tư một lần, chỉ vật tư có trên phiếu, vật tư có hai dòng thì báo gộp (`LotsByItem`). Tổng, sê-ri do `StockService.ValidateLots` kiểm như phiếu lập tay.
- `SalesDispatchService`: `DeliveryLineInput(DispatchLineNo, Quantity, Lots = null)`.
- `AssetRepairService.IssueMaterialsAsync(..., lots: IReadOnlyList<RepairMaterialLotsInput>?)`: theo Id dòng vật tư; dòng không còn chờ xuất thì báo.
- Gợi ý lô còn trả được (đọc nhẹ, dùng quyền và công ty của đường đã có, không thêm endpoint): `ReturnLineOption` (`GET /invoices/{id}/return-options`) thêm `TracksLot`, `TracksSerial`, `Lots`; `ReturnableRow` (`GET /production/orders/{id}/returnable`) thêm `Lots`; `ProductionOrderRow` thêm `WarehouseId` (cho nút gợi ý lô xuất). Cùng cách tính với lúc lập phiếu trả: `StockService.ReturnableLotsAsync`/`LeftLotsAsync` tách từ `SourceLotsAsync` (không đổi kết quả của `SourceLotsAsync`).

## Test

- `TradeTests.ProductionIssue_WithSerialsOnTheOrderStep_Posts_AndReturnableListsTheSerials`
- `TradeTests.Delivery_WithSerials_Posts_AndWithoutSerialsIsBlockedAtPosting`
- `TradeTests.ReturnOptions_ListTheLotsStillReturnable_AndAChosenLotGoesOnTheReturn`
- `AssetLifecycleTests.RepairIssue_WithSerialsPerMaterial_Posts`
- (tệp `tests/Hak.Integration.Tests/OSeriLoCacManTests.cs`, chạy SQLite; trên PostgreSQL theo `HAK_TEST_PG` như mọi test tích hợp)
- Web: `lots.test.ts` (`lineLots`, `fillLots`, `lotOptionsText`, `lotPlaceholder`, `typedQuantity`).

## Còn lại

- Trả nhà cung cấp: phần còn trả được của một lô lấy nhỏ hơn giữa (lô gốc trừ các phiếu trả nháp, đã ghi) và tồn của lô ở kho; tồn kho chưa trừ phiếu xuất trả còn nháp, nên hai phiếu trả nháp cùng lô có thể vượt tồn và phiếu sau bị chặn lúc ghi sổ (cách tính có từ PR 224, không đổi ở đây).
- Phiếu sửa chữa: ô lô hiện cho vật tư "chờ xuất"; vật tư đã xuất mà phiếu xuất bị hủy, đảo (máy chủ cho xuất lại) chưa hiện ô trên web, xuất lại không kèm sê-ri thì phiếu xuất bị chặn khi ghi sổ.
