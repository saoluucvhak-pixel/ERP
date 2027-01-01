# Rà soát đợt 14 (01/01/2027) · lãi lỗ theo hợp đồng

Mốc so sánh: main 8d28612. Chỉ sửa giao diện (ContractProfit.tsx, contractprofitcalc.ts); máy chủ `ContractProfitService` giữ nguyên.

## Lỗi P1 và cách sửa

| Ca | Trước | Sau |
|---|---|---|
| Xem theo doanh thu, rồi đổi từ ngày sang 01/01/2025 và tiêu thức sang thủ công | vẫn hiện doanh thu 3.500.000 của HD001 từ lần tính cũ, không có nhãn kỳ | số của lần tính cũ ẩn; nhãn "Số đang ẩn là của lần tính …. Đã đổi từ ngày, tiêu thức chia: bấm Tính lại"; danh sách hợp đồng và ô trọng số vẫn còn |
| Bấm tính hai lần, lần đầu về chậm | lần về sau cùng đè lên | chỉ nhận lần bấm sau cùng (`ResultGate`) |
| Truy vấn lỗi | báo lỗi | báo lỗi, kết quả đang hiện giữ nguyên cùng nhãn bộ lọc của nó |

Kết quả lưu cùng bộ lọc đã tính (`profitQuery`: ngày, mã tài khoản đã chuẩn hóa, tiêu thức, trọng số khi chia thủ công). `changedSince` so bộ lọc trên màn với bộ lọc của kết quả; đổi thứ tự tài khoản hay khoảng trắng của trọng số không tính là đổi. Chuyển công ty thì màn dựng lại từ đầu (App.tsx `key={company.id …}`), lời gọi của công ty cũ bị bỏ.

## Đối chiếu trong kết quả

Dưới bảng có ba dòng tách riêng: "Cộng các hợp đồng" (doanh thu, giá vốn, lãi gộp, chi phí trực tiếp, chi phí chung đã chia, lãi lỗ), "Chưa gắn hợp đồng (không chia chi phí chung)" và "Chi phí chung chưa chia". Chi phí chung trên các dòng khác số máy chủ báo đã chia thì hiện cảnh báo lệch.

## Kiểm thử

- Đơn vị: `contractprofitcalc.test.ts` thêm 1 ca. Toàn bộ web 531/531, build đạt, lint 1 cảnh báo có sẵn.
- E2E thật `r14-hopdong` (1 ca, tài khoản riêng của lần chạy): chi phí trực tiếp 300.000 và 100.000 đúng hợp đồng; chi phí chung 800.000 không gồm dòng đã gắn hợp đồng; đã chia + chưa chia = tổng; đổi bộ lọc thì ẩn số và giữ ô trọng số; lần tính chậm bị bỏ, số theo trọng số 1 : 1 khớp máy chủ; truy vấn lỗi không xóa kết quả. chain, v136 9/9.
- Kịch bản probe.mjs của rà soát: trước sửa dòng HD001 còn 3.500.000; sau sửa các cột số trống, cột trọng số có.

## Quay lui

Đảo commit; không có migration, không đổi dữ liệu.
