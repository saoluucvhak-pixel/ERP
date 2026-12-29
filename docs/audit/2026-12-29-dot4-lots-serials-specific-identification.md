# Đợt 4: theo dõi lô, số sê-ri, giá thực tế đích danh (migration Phase76) — 29/12/2026

Anh chọn ngày 29/12/2026: xuất lô đã hết hạn chỉ cảnh báo, phiếu vẫn ghi sổ được.

## Thiết lập
- `Item.TracksLot`, `Item.TracksSerial` (chọn một), `Item.CostingMethod` chỉ nhận `CostingMethod.SpecificIdentification` cho vật tư theo dõi. API `PUT /api/items/{id}/tracking`, quyền `catalog.manage`.
  Chỉ đổi được khi vật tư chưa có nghiệp vụ kho và không nằm trên phiếu nháp, để sổ lô đủ từ đầu.
- Kho không chọn được thực tế đích danh (`SetCostingPolicyAsync` từ chối): phương pháp này khai trên vật tư.

## Phiếu kho
- `StockLineInput.Lots` (danh sách `LotPick`: mã, số lượng, ngày sản xuất, hạn dùng), lưu ở `StockDocumentLine.LotsJson` khi còn nháp.
- Phiếu nhập vật tư theo dõi phải có lô, tổng bằng số lượng dòng; số sê-ri mỗi số một đơn vị, số lượng nguyên, không trùng trong phiếu. Lô đã có thì phải cùng ngày sản xuất, hạn dùng.
  Số sê-ri đang còn trong kho thì không nhập lại; số đã xuất thì nhập lại được (khách trả lại).
- Phiếu xuất, chuyển kho: ghi lô hoặc để trống thì lúc ghi sổ tự chọn theo hạn dùng gần nhất, lô không hạn sau cùng, cùng hạn thì lô nhập trước (FEFO). Tồn từng lô ở kho không âm.
- Lô hết hạn: `LotWarningsAsync` (API `POST /api/stock/lots/warnings`) trả cảnh báo; màn phiếu kho hiện sau khi lưu. Không chặn.
- Đảo phiếu ghi dòng sổ lô ngược cho từng dòng gốc.

## Sổ lô và giá đích danh
- `StockLot` (mã duy nhất trong vật tư, ngày cố định) và `StockLotEntry` (lượng có dấu, giá trị khi đích danh) theo từng dòng sổ kho; chỉ thêm, có trigger cả hai bên.
- Vật tư đích danh: mỗi lô ở mỗi kho là một dòng giá riêng; xuất theo giá trị đang tồn của chính lô đó. Phiếu nhập chia giá trị cho các lô theo lượng. Chuyển kho mang giá theo lô.
- Chi phí mua phân bổ, chênh giá hóa đơn của vật tư đích danh: phần còn tồn của phiếu nhập tính theo từng lô của phiếu (`InStockQuantityAsync`, `ConsumedByAsync` có nhánh đích danh), nên `TraceAsync`, chia phần đã xuất vào giá vốn, `IssueCostAdjustment` dùng chung như cũ. Phần vào tồn chia cho lô theo lượng còn tồn của phiếu trong từng lô.
- Vật tư đích danh ở kho bình quân cuối tháng có giá ngay khi ghi sổ nên lần tính giá tháng bỏ qua; kiểm tra lớp FIFO bỏ qua vật tư đích danh. Giải thích giá xuất hiện từng lô đã lấy.
- Vật tư theo dõi lô mà không đích danh: giá vẫn theo phương pháp của kho, sổ lô chỉ có lượng.

## Kiểm kê
- `InventoryCountLineInput.Lots`: số đếm từng lô, cộng bằng số đếm dòng. Lập phiếu điều chỉnh theo chênh lệch từng lô so với sổ lô tại ngày kiểm kê (cả khi tổng mặt hàng khớp mà nhầm lô): lô thiếu vào phiếu xuất, lô thừa (kể cả lô mới với ngày ghi khi đếm) vào phiếu nhập theo đơn giá sổ.

## Báo cáo
- `GET /api/stock/lots`: tồn theo lô, hạn dùng, số ngày còn lại, lọc đã hoặc sắp hết hạn theo số ngày người xem chọn. Giá trị lô chỉ hiện với vật tư đích danh và người có quyền xem chứng từ.
- `GET /api/stock/lots/suggest`: gợi ý lô xuất. `GET /api/stock/serials`, `GET /api/stock/serials/{id}/history`: tình trạng (còn trong kho, đã xuất, lắp đặt, đã nhận trả lại; bỏ cặp phiếu đã đảo) và toàn bộ lịch sử.
- Màn Kho có tab "Lô, số sê-ri"; danh mục vật tư có cột theo dõi lô, số sê-ri và giá đích danh; phiếu kho, biên bản kiểm kê có ô lô.

## Migration Phase76
- SQLite và PostgreSQL: cột `items.tracks_lot`, `tracks_serial`, `costing_method`; `stock_document_lines.lots_json`; `inventory_count_lines.lots_json`; bảng `stock_lots`, `stock_lot_entries` với trigger chỉ thêm. Down SQLite bỏ cột bằng `ALTER TABLE ... DROP COLUMN`.

## Kiểm thử
`InventoryLotTests`: lô (bắt buộc khi nhập, tổng, ngày, FEFO, không âm, đảo, cảnh báo hết hạn, sắp hết hạn), vật tư thường không đổi, đích danh qua chuyển kho và chi phí mua phân bổ, số sê-ri (duy nhất, tình trạng, lịch sử, đảo, trigger), kiểm kê theo lô. Web: `lots.test.ts`.
