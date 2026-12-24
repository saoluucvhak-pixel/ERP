# Kiểu giao diện kính mờ và bảng màu — 24/12/2026

Yêu cầu: thêm nhiều kiểu giao diện, tham khảo kiểu kính mờ trong các repo của chị.

## Lấy từ đâu

| Phần | Nguồn |
|---|---|
| Bảng màu Kính Sương, Lục, Đêm và bảy bảng màu phẳng; ảnh Rừng keo, Thung lũng | `HAK_KHO_OFFLINE` (`src/renderer/index.html`) |
| Ảnh Rừng thông, cách phủ sương dưới vùng làm việc | `HAK_LUONG_OFFLINE` (`ui/glass-themes.css`, `ui/images/glass-forest.webp`) |

Ảnh Rừng thông được pha ba tông theo đúng công thức của `HAK_KHO_OFFLINE/scripts/xu-ly-anh-nen.py`. Chín ảnh nén webp, tổng khoảng 490 kB, chỉ tải ảnh đang dùng.

## Đã làm

- `web/src/themes.css`: bảng màu theo `data-skin`, `data-theme`, `data-photo`. `web/src/theme.ts`: đọc, lưu (`localStorage` khóa `hak.look`), áp dụng. `web/src/Appearance.tsx`: hộp chọn có hình xem trước.
- Kính thật chỉ ở thanh bên, hàng tab, thẻ, khung đăng nhập và lớp sau hộp thoại. Bảng, ô nhập, thông báo để nền đặc.
- Kiểu mặc định giữ màu cũ. Người đang dùng không thấy gì đổi cho tới khi tự chọn.

## Khác với hai phần mềm nguồn

- Chữ phụ của Kính Sương, Kính Lục, Luxury, Xanh ngọc và màu nhấn Vàng champagne sáng được làm đậm hơn: bản gốc dưới 4,5:1 hoặc quá sát khi đặt trên ảnh.
- Lớp phủ dưới vùng làm việc 86% (sáng), 60% (tối), đo trên từng điểm của chín ảnh: chữ phụ và chữ liên kết đều từ 4,5:1.

## Lỗi cũ sửa kèm

- Chế độ tối: dòng chỉ tiêu đang chọn ở Báo cáo theo mẫu và khung kế hoạch bảo trì dùng biến màu chưa khai báo nên nền sáng dưới chữ sáng.
- Chế độ tối: ô chọn ngày, danh sách xổ, thanh cuộn vẫn vẽ kiểu sáng. Số việc chờ chữ trắng trên nền đỏ nhạt khó đọc.
- In khi máy để chế độ tối: chữ phụ in ra bằng màu của nền tối.

## Còn mở

- Màu nhấn xanh của kiểu mặc định (`#1a9a4a`, chữ trắng) chỉ đạt khoảng 3,7:1. Giữ nguyên vì là màu đang dùng.
- Biểu đồ dùng chung một bộ màu cho mọi kiểu.
