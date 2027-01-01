# Rà soát đợt 14 (01/01/2027), phần tiếp · mục đang chọn dùng màu nhấn

Chị chốt ngày 01/01/2027: sửa tương phản mục menu đang chọn và nút lọc đang chọn của kiểu mặc định sáng trong PR riêng. Nền: main fa91807 (đã có PR 232, cặp màu nút chính `--primary`).

## Thay đổi

- themes.css, kiểu mặc định sáng: `--sidebar-active` #1a9a4a → #15803d (cùng màu nút chính), chữ trắng.
- Các thành phần "đang chọn" có chữ trên nền màu nhấn dùng cặp màu nút chính nếu kiểu khai (`--primary`, `--primary-text`), không thì theo màu nhấn như cũ: nút lọc đang chọn (`.sf-chip.on`), bước hiện tại trên thanh trạng thái (`.statusbar .step.current`), nút chế độ đang chọn trong hộp Giao diện (`.skin-modes`).
- Kiểu mặc định tối và mọi kiểu khác không đổi (không khai `--primary` hoặc khai đúng màu cũ). Bản in không đổi (màu nằm trong `@media screen` và biến chỉ khai ở themes.css).
- theme.test.ts: thêm kiểm tra mục menu đang chọn của các kiểu nền đặc đạt 4,5 : 1 (đỏ với màu cũ 3,64).

## Đo lại (Chromium, mọi kiểu sáng/tối; thanh bên kiểu kính lấy màu sáng nhất của dải màu nền)

| Thành phần | Trước (fa91807) | Sau |
|---|---|---|
| Mục menu đang chọn | mặc định sáng 3,64, còn lại ≥ 5,02 | thấp nhất 5,02 |
| Nút lọc đang chọn | mặc định sáng 3,64 | thấp nhất 4,95 |
| Bước hiện tại trên thanh trạng thái | mặc định sáng 3,64 | thấp nhất 4,95 |
| Nút chế độ đang chọn | mặc định sáng 3,64 | thấp nhất 4,95 |
| 147 mẫu của rà soát | 147/147 | 147/147 |

## Còn lại, chưa đổi

Chữ màu nhấn trên nền trắng của kiểu mặc định sáng (thẻ tab đang chọn, liên kết, số ở thẻ tổng quan) vẫn là #1a9a4a trên trắng (3,64 : 1). Đổi phần này là đổi màu nhấn của kiểu mặc định, cần chị chốt riêng.

## Kiểm thử

web 575/575 (16 ca mới), build đạt, lint 1 cảnh báo có sẵn; E2E `r14-dangchon` 2/2 (1280, 1440 px, zoom 125 %; kiểu tối giữ màu cũ), r14-maunut, theme, widths đạt (11/11).

## Quay lui

Đảo commit; không có migration, không đổi dữ liệu.
