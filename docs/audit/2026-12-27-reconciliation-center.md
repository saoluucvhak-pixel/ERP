# Màn Đối chiếu dữ liệu liên phân hệ — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Chỉ đọc: không ghi, không sửa, không bù trừ. Không migration, không quyền mới (dùng `report.view`).

## Có gì

Tổng hợp & Tài chính → **Đối chiếu dữ liệu**. Chọn kỳ kế toán hoặc khoảng ngày, bấm Chạy đối chiếu toàn bộ. Mỗi mục có một kết quả: Khớp, Chờ xử lý/chuyển kỳ hợp lệ, Cảnh báo, Chênh lệch. Mở mục để xem từng chứng từ, đối tượng; nút **Đi tới xử lý** mở thẳng chỗ đó. Xuất Excel gồm trang Tổng hợp và trang Chi tiết đủ mọi dòng. Màn Kỳ kế toán và Tổng quan có nút mở sang.

| Mục | Mã | So cái gì |
|---|---|---|
| 1 | LEDGER | Nợ = Có, sổ cái với cân đối phát sinh, chứng từ duyệt chưa ghi sổ, dòng thiếu đối tượng |
| 2 | INVENTORY | Sổ kho với sổ cái, phiếu xuất chưa có giá, lớp FIFO |
| 3 | SUBLEDGER | Công nợ chi tiết với 131, 331; số dư ngược chiều |
| 4 | ASSETS | Nguyên giá, hao mòn, phân bổ trên thẻ với sổ cái |
| 5 | LOANS | Khế ước vay với sổ cái, gồm đánh giá lại tỷ giá |
| 6 | CASH | Biên bản kiểm kê quỹ còn lệch, dòng sao kê chưa khớp |
| 7, 8 | PURCHASE, SALES | Đơn hàng, phiếu kho, hóa đơn: thiếu một bên, lệch số lượng, lệch tiền |
| 9 | EINVOICE | Hóa đơn bán với hóa đơn điện tử |
| 10 | PRODUCTION | Lệnh sản xuất, phiếu kho, giá thành, dở dang; 621, 622, 627 chưa kết chuyển |
| 11 | TAX | Hóa đơn, bảng kê GTGT, tờ khai 01/GTGT, 133 và 3331 |
| 12 | PAYROLL | Bảng lương, chứng từ lương, số phải trả với hàng chờ trả lương |
| 13 | STATEMENTS | B01 cân đối, tiền B03 với B01 và sổ cái, lợi nhuận B02 với B01, B09; 4212 đầu năm |

API: `GET /api/reconciliation` (mỗi mục tối đa 100 dòng đầu), `GET /api/reconciliation/item?code=` (đủ dòng).

Phạm vi chọn một trong ba: kỳ (`periodId`), khoảng ngày (`from`, `to`), hoặc tại một ngày (`asOf`). Tại một ngày: số dư đến hết ngày đó, chứng từ phát sinh tính từ đầu kỳ chứa ngày đó; chưa mở kỳ thì từ đầu tháng.

Cột "Chứng từ lệch" (`wrongCount`) đếm chứng từ hoặc đối tượng có dòng Chênh lệch, một hóa đơn lệch cả giá và lượng chỉ tính một. "Tổng số dòng" gồm cả dòng chờ xử lý và cảnh báo.

## Chỗ phải tự chọn

- Hàng về chưa có hóa đơn: quá 30 ngày thì từ chờ xử lý thành cảnh báo; số ngày đổi được trên màn.
- "Chỉ xem mục lệch" gồm cả Cảnh báo.
- Hóa đơn bán hàng hóa chưa gắn phiếu xuất mà chỉ nhận ra qua tài khoản doanh thu thì là Cảnh báo, không kết luận lệch.
- Kỳ chưa kết chuyển, chưa tính giá thành: Chờ xử lý.
- Mục lương chỉ nêu tổng, không nêu tên người.
- Mục nào không chạy được (thiếu mẫu, thiếu vai trò tài khoản) thì là Cảnh báo "Chưa kiểm tra được", không báo khớp.

## Quy tắc cho lần sửa sau

- Mục mới thêm ở `ReconciliationCenterService`, gọi lại hàm đối chiếu của phân hệ, không tính số bằng công thức thứ hai.
- Mỗi dòng lệch phải có `ReconcileTarget` mở được; `web/src/reconcile.test.ts` kiểm màn đích có thật.
- Thêm mục phải có ca gây lệch, đúng số tiền, và ca sạch không báo gì (`Reconcile_*`, chạy cả hai loại CSDL).
- Gộp `main` 27/12/2026: phân hệ "Bảng dữ liệu" giữ riêng, Sổ Cái nằm trong nhóm "Sổ kế toán".

## Kiểm thử

Domain 197/197; tích hợp 922/922 trên SQLite và 922/922 trên PostgreSQL 16 (16 ca `Reconcile_*`); frontend 350/350; lint 0; E2E 186/186 sau khi gộp `main` có ô tìm Ctrl+K (lần gộp này không đổi mã máy chủ); gói tải đầu 118 kB (màn này thêm 0,6 kB, phần còn lại từ `main`), gói lớn nhất 218 kB.

Đo trên 10.000 chứng từ (SQLite, máy cloud): một tháng 0,27 giây, cả năm 0,43 giây. Dữ liệu đo không có kho, hóa đơn, sản xuất, nên chưa phải số đo cho sổ đầy đủ.

Bổ sung cùng ngày (đối chiếu tại một ngày, cột Chứng từ lệch, từ khóa ô tìm): 17 ca `Reconcile_*` đạt trên SQLite và PostgreSQL 16, `v153.e2e.mjs` 5/5, frontend 354/354, lint 0, gói tải đầu 121 kB. Bộ đầy đủ của lần bổ sung do GitHub chạy.

## Chưa kiểm chứng

Sổ thật của công ty; hóa đơn điện tử thật; sổ có nhiều năm và nhiều phân hệ cùng lúc.
