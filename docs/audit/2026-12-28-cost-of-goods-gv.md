# Giá vốn GV01 đến GV05 — 28/12/2026

Nguồn: hồ sơ `ERP-Gia-von.md` (kiểm tra trên main ff7c67c), báo cáo khảo sát mục 32 đến 36. Chị duyệt quyết định 19 đến 22 ngày 27/12/2026 ("Duyệt cả bốn") và chọn thêm bảng mới cho GV01 ngày 28/12/2026. Mọi số trong test là dữ liệu giả.

Không đổi: phương pháp tính giá xuất kho (FIFO, bình quân di động, bình quân tháng), bút toán của chứng từ phân bổ chi phí mua, hóa đơn mua, chiết khấu mua, số dư, chứng từ đã ghi sổ, phân quyền. Dữ liệu cũ không được điều chỉnh hồi tố.

## Đã sửa

| Mục | Trước | Sau |
|---|---|---|
| GV02 trả hàng nhiều lần | Bán 3 đơn vị giá vốn 10.000, nhận lại 1+1+1: kho nhận 9.999, giá vốn dư 1 (10.001 thì nhận 10.002, dư −1) | Mỗi lần trả lấy giá trị lũy kế làm tròn trừ phần đã nhận lại (phiếu trả nháp và đã ghi sổ, chưa hủy, chưa đảo, qua mọi hóa đơn của cùng dòng xuất); trả hết nhận đúng giá gốc. Đổi số lượng phiếu trả nháp không tự tính chính nó vào phần đã trả. |
| GV03 một phiếu xuất nhiều hóa đơn | — | Đã sửa trên main ở PR 188 (lỗi 13). Đợt này chỉ thêm test giữ phần của từng hóa đơn khi lọc ngày. |
| GV04 đối chiếu giữa tháng | Sau lần tính bình quân tháng ngày 31/03, đối chiếu ngày 15/03 báo Chênh lệch −900.000 | `InventoryReconcileRow.UnpostedCostingValue`: phần giá trị kho đã trừ theo lần tính còn hiệu lực mà bút toán (ngày cuối kỳ) ghi sau ngày xem. Trung tâm đối chiếu hiện phần đó là chuyển kỳ, phần còn lại vẫn là Chênh lệch (bút toán tay 50.000 vẫn báo 50.000). |
| GV05 bảng kiểm khóa kỳ | Cộng số lượng chờ tính giá của mọi vật tư thành một số, đếm 0 hoặc 1, đặt vào cột tiền | Đếm số phiếu, số dòng; số lượng ghi theo vật tư và đơn vị ở phần chi tiết; cột tiền để trống; vẫn chặn khóa. Màn Kho hiện số dòng chờ tính giá thay cho tổng số lượng. |
| GV01 điều chỉnh giá vốn sau khi bán | Cước 1.000 phân bổ sau khi đã bán 4/10: TK giá vốn 4.400 nhưng S35 và phân tích tiêu thụ 4.000 | Bảng mới `issue_cost_adjustments` (migration `Phase70IssueCostAdjustments`, hai CSDL, chỉ ghi thêm): mỗi lần ghi chênh lệch giá trị phiếu nhập (`StockService.AdjustReceiptValueAsync`: phân bổ chi phí mua, chênh giá hóa đơn mua, chiết khấu mua) ghi phần của hàng đã xuất theo từng dòng phiếu xuất, chia theo lượng. Đảo chứng từ nguồn ghi dòng âm. Phân tích tiêu thụ và S35 cộng phần này theo ngày chứng từ điều chỉnh, gắn vào hóa đơn bán thường của dòng xuất theo lượng hóa đơn; phần lượng chưa lập hóa đơn không tính. S35 ghi chú số điều chỉnh dưới sổ (`SalesBook.CostAdjustment`). |

## Giới hạn còn lại

- Chỉ các lần điều chỉnh ghi sau khi có migration Phase70 mới có dòng trong bảng; lần cũ vẫn chỉ có trong sổ cái.
- Khi đảo chứng từ nguồn mà hàng còn tồn lúc phân bổ đã xuất sau đó, phần "tính lại đơn giá" chuyển từ tồn kho sang giá vốn chưa ghi vào bảng (đã nằm trong giá xuất của phiếu xuất sau).
- Bảng phân bổ chi phí mua chia phần hàng đã xuất theo tài khoản nhận; bảng mới chia theo từng dòng xuất theo lượng. Khi hàng đi nhiều nơi (giá vốn, dở dang, chi phí) hai cách chia có thể lệch 1 đơn vị tiền.

## Đã chạy

- Test mới `tests/Hak.Integration.Tests/TradeTests.CostFixGv.cs`: 19 ca. Trên main 3130c3a (trước PR 188 và đợt này), 8 ca GV02 đến GV05 hỏng (trả 1+1+1, nháp, GV03 lọc ngày, GV04, GV05); GV01 trên mã cũ cho 4.000 như hồ sơ `CostFreight6`.
- Domain, tích hợp SQLite đủ bộ, web (test, lint, tsc, build). PostgreSQL và E2E chạy trên CI của PR.
