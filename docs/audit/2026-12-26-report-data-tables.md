# Bảng dữ liệu báo cáo và bỏ chữ Công báo — 26/12/2026

Theo yêu cầu của chị: bỏ chữ Công báo khỏi mọi báo cáo; thêm màn xem số liệu báo cáo dạng bảng có bộ lọc thông minh.

## Bỏ chữ Công báo

- Căn cứ và ghi chú của mẫu báo cáo hiện ra không còn phần "(Công báo …)": danh sách mẫu, thư viện mẫu, xác minh, so bản mới, soạn mẫu, kết quả chạy, bản in và Excel. Áp dụng cả mẫu công ty đã nạp và bộ đã chốt.
- Số hiệu thông tư, ký hiệu mẫu, phụ lục giữ nguyên.
- Chỉ bỏ lúc hiện ra (`plainSource`, `web/src/legalform.ts`). Tệp mẫu trong `legal/` và mẫu đã lưu không đổi, nên mã băm của bộ đã chốt và thông báo "mẫu cũ" không bị ảnh hưởng.

## Phân hệ Bảng dữ liệu

| Màn | Nguồn (`/api`) | Bấm dòng mở |
|---|---|---|
| Dữ liệu bút toán | `/reports/general-journal` | Chứng từ |
| Số dư, phát sinh tài khoản | `/reports/trial-balance` | Sổ chi tiết |
| Dữ liệu công nợ | `/reports/partner-balances` của từng tài khoản phải thu, phải trả | Sổ chi tiết |
| Dữ liệu tuổi nợ | `/reports/aging-all` | |
| Dữ liệu tồn kho | `/reports/inventory-summary` | |
| Dữ liệu hóa đơn GTGT | `/vat/listing` hai chiều | |
| Dữ liệu tài sản | `/assets/book` | |
| Dữ liệu báo cáo tài chính | `/report-runs` của mẫu B01, B02, B03 bản mới nhất | Báo cáo theo mẫu |

- Mỗi màn có: tìm không dấu và theo số tiền (">500tr"), chọn theo cột, lọc nhanh có số đếm, khoảng ngày, bộ lọc đã lưu, sắp xếp theo cột, cộng theo nhóm, xuất Excel và in đúng phần đã lọc (ghi rõ điều kiện lọc trên bản in và tệp).
- Không thêm API, quyền, migration. Mọi màn cần quyền xem báo cáo. Đây là bảng tra cứu, không ghi ký hiệu mẫu sổ.
- Số lượng tồn kho không cộng vì khác đơn vị tính. Chỉ tiêu báo cáo tài chính không cộng vì gồm lẫn nhau. Mẫu nhiều cột không vào bảng này, xem ở Báo cáo theo mẫu.
- Thêm màn mới: khai một mục ở `web/src/datasets.ts`, thêm khóa màn ở `App.tsx`, `screenaccess.ts`, `appmodules.ts`, `Home.tsx`.

Chưa thử trên dữ liệu thật; tốc độ với công ty có hàng trăm nghìn dòng bút toán chưa đo ở trình duyệt.
