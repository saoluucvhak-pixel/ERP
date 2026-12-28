# Hồi quy toàn bộ: đợt 8 — 28/12/2026

Chị duyệt đợt 4 đến 8 ngày 28/12/2026. Đợt 8 chạy lại toàn bộ kiểm thử trên bản ghép đủ các đợt, để chắc các đợt không làm hỏng nhau. Không có thay đổi mã trong đợt này.

## Bản được kiểm

- `main` tại 42bcf2e (đã có đợt 4, PR 187, và đợt 5, PR 188), ghép thêm đợt 6 (PR 189, 52bc9c9) và đợt 7 (PR 190, a772727).
- Ghép chỉ xung đột ở hai tệp ghi chép `STATUS.md`, `CLAUDE.md` (giữ đủ mục). Không xung đột mã.
- Chạy trên máy cloud, CSDL nháp do test tự tạo; không dùng dữ liệu thật.

## Kết quả

| Phần | Kết quả |
|---|---|
| Build cả giải pháp (Release) | đạt, 0 cảnh báo |
| Domain tests | 237/237 |
| Tích hợp, SQLite (toàn bộ) | 1154/1154, 48 phút 47 giây |
| Tích hợp, PostgreSQL 16 (toàn bộ) | 1154/1154, 1 giờ 2 phút |
| Web: unit tests | 490/490 |
| Web: lint (oxlint), tsc -b, build | sạch, đạt |
| E2E (trình duyệt) | chạy trên CI của từng PR: PR 187, 188, 189, 190 đều đạt; máy cloud không có trình duyệt nên chưa chạy e2e trên bản ghép |

## Theo từng đợt

- Đợt 4 (tìm nhanh Ctrl+K): đã gộp, PR 187. E2E hỏng một ca vì lời báo khi không khớp đổi; đã sửa test.
- Đợt 5 (công thức báo cáo, phần lẻ giá vốn, làm tròn tỷ lệ): đã gộp, PR 188. Sổ 632 không đổi.
- Đợt 6 (tổng toàn bộ kết quả lọc): PR 189, CI đạt cả 7 phần. E2E hỏng hai ca vì dòng Cộng nằm trong thân bảng; đã chuyển xuống chân bảng.
- Đợt 7 (hiệu năng tìm): PR 190, CI đạt cả 7 phần. Không chỉ mục, không migration.

## Còn mở, cần chị quyết

- Gộp PR 189 và PR 190.
- Tìm theo số tiền 0,7 đến 0,8 giây ở 100.000 chứng từ: muốn nhanh hơn cần cột tổng lưu sẵn (migration), chỉ làm khi chị duyệt riêng.
- Danh sách hóa đơn, đơn hàng, lệnh thanh toán chưa có nút Excel, In cả danh sách (ghi trong `2026-12-28-totals-6.md`).
