# Hạch toán hàng đại lý, ký gửi (01-BH), hai chiều — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase54Consignment` (SQLite và PostgreSQL), không quyền mới.

Kế toán trưởng chốt 27/12/2026: làm đủ hai chiều giao và nhận; phần mềm chỉ lập **nháp**, người có quyền duyệt rồi mới ghi sổ. Căn cứ: Phụ lục II Thông tư 99/2025/TT-BTC, tài khoản 157, 331, 511, 641.

## Bên có hàng (bên giao)

| Việc | Làm ở đâu | Bút toán |
|---|---|---|
| Gửi hàng cho đại lý | Phiếu xuất kho, đối tượng là đại lý, đối ứng 157 | Nợ 157 / Có 155, 156 theo giá xuất kho |
| Đại lý trả lại hàng | Phiếu nhập kho, cùng đối tượng và đối ứng | Nợ 155, 156 / Có 157 |
| Doanh thu hàng đã bán | Bảng 01-BH, Hạch toán: hóa đơn bán nháp cho đại lý | Nợ 131 / Có 511, 3331 |
| Giá vốn hàng đã bán | Bảng 01-BH, Hạch toán: chứng từ nháp | Nợ 632 / Có 157 |
| Hoa hồng trả đại lý | Bảng 01-BH, Hạch toán: hóa đơn mua nháp của đại lý | Nợ 641, 133 / Có 331 |

## Bên nhận bán

| Việc | Làm ở đâu | Bút toán |
|---|---|---|
| Nhận hàng | Chỉ ghi trên bảng 01-BH | Không có bút toán, không ghi kho |
| Tiền bán hàng phải trả bên giao | Bảng 01-BH, Hạch toán: chứng từ nháp | Nợ 111, 112 hoặc 131 / Có 331 |
| Hoa hồng được hưởng | Bảng 01-BH, Hạch toán: hóa đơn bán nháp cho bên giao | Nợ 131 / Có 511, 3331 |

Trừ hoa hồng vào số tiền còn phải thu, phải trả với cùng đối tượng làm ở màn Bù trừ công nợ sẵn có. Thu tiền, trả tiền làm ở màn thu, chi như công nợ thường.

## Quy tắc

- Giá vốn là **bình quân phần đang gửi** của đúng đại lý và mặt hàng đến ngày hạch toán. Bán hết thì lấy hết giá trị, không sót đồng lẻ.
- Bán nhiều hơn số đang gửi theo phiếu kho, dòng không chọn hàng trong danh mục, hoặc phiếu xuất chưa tính giá bình quân tháng thì không lập được giá vốn, màn nêu rõ lý do.
- Mỗi việc của một bảng chỉ có một chứng từ còn hiệu lực. Hóa đơn hủy, đảo ở màn Hóa đơn; chứng từ giá vốn, thu hộ hủy ở hộp Hạch toán. Hủy giá vốn theo thứ tự ngược.
- Phiếu kho và lần tính giá đã đi vào giá vốn hàng gửi thì không đảo, không hủy được cho đến khi hủy hạch toán của bảng.
- Bảng còn chứng từ, hóa đơn hiệu lực thì không hủy được.
- Nút "Hàng đang gửi đại lý" so tổng giá trị với số dư sổ cái 157 và báo chênh lệch.

Số tiền trên bảng có thể đã gồm hoặc chưa gồm thuế: người lập chọn, phần mềm không đoán. Vai trò tài khoản mới: `CONSIGNMENT_GOODS`, `CONSIGNMENT_COMMISSION`, `CONSIGNMENT_INCOME`.

## Giới hạn

- Khoản "thuế nộp hộ", "chi phí", "khoản khác" ở mục IV của bảng chưa lập tự động; ghi bằng chứng từ riêng.
- Chi phí mua hàng bổ sung hoặc chênh giá hóa đơn mua về sau hàng đã gửi đại lý không tự cộng vào giá trị hàng đang gửi; nếu 157 lệch thì màn báo chênh lệch.
- Báo cáo lãi gộp theo hóa đơn để trống giá vốn của các hóa đơn này, vì giá vốn nằm ở chứng từ riêng.

## Kiểm tra

- `ConsignmentTests` (4 ca): hai chiều, thuế, giá bình quân qua nhiều kỳ, trả lại, hủy theo thứ tự, kho bình quân tháng, nháp cũ, thiếu quyền, thiếu vai trò, bù trừ công nợ, bản ghi bất biến, chép cơ sở dữ liệu, hạ rồi nâng migration.
- `web/e2e/records.e2e.mjs`: gửi hàng, chốt bảng, lập hai bản nháp, ghi sổ, hàng đang gửi về 0.
- Chưa thử với dữ liệu thật của công ty.
