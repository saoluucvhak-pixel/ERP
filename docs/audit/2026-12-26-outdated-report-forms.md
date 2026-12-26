# Báo mẫu báo cáo cũ, lấy bản mới làm bản nháp — 26/12/2026

Trước đây công ty đã nạp mẫu đi kèm thì giữ mãi bản đó. Phần mềm sửa mẫu ở bản sau mà không ai biết để cập nhật (ví dụ mẫu B09 mục V.27a sửa ngày 26/12/2026).

## Đã làm

- Màn Báo cáo theo mẫu so phiên bản mới nhất của công ty với bản đi kèm phần mềm:
  - **Có bản mới**: công ty còn giữ nguyên một bản phần mềm từng phát hành.
  - **Khác bản đi kèm**: công ty đã tự sửa mẫu. Chỉ hiện ở tab Mẫu báo cáo, không nhắc mỗi lần chạy.
  - Bản mới đã lấy về nhưng chưa xác minh: màn chạy nhắc là số đang lập theo phiên bản cũ.
- Nút **Xem chỗ khác nhau**: liệt kê từng chỉ tiêu, công thức theo từng cột, tên, căn cứ, dòng kiểm tra.
- Nút **Lấy bản mới làm bản nháp** (quyền `catalog.manage`): tạo phiên bản mới ở trạng thái nháp. Mẫu đã xác minh vẫn được dùng cho tới khi bản nháp được xác minh. Báo cáo đã chốt không đổi.
- Công ty đang có bản nháp sửa dở thì không lấy được bản mới, vì lưu nháp sẽ ghi đè phần đang sửa. Phải xác minh hoặc xóa bản nháp đó trước.
- Mẫu đổi sau lúc xem so sánh thì máy chủ từ chối, phải xem lại.

API: `GET /api/report-library/updates`, `GET` và `POST /api/report-library/updates/{code}`. Không migration, không quyền mới.

## Danh sách bản đã phát hành

`legal/mau-da-phat-hanh.txt` ghi dấu nội dung (SHA-256) của mọi bản mẫu từng có trên nhánh main. Sửa một mẫu trong `legal/` thì thêm dòng của bản mới và giữ các dòng cũ; test `EveryShippedForm_IsInTheListOfReleasedVersions` hỏng nếu quên và in ra dòng cần thêm.

## Giới hạn

- Danh sách lập từ lịch sử nhánh main, không từ các bộ cài đã giao. Mẫu lấy từ một bản thử ngoài main sẽ hiện là "Khác bản đi kèm".
- Mẫu do công ty tự đặt mã riêng không được so.
- Chưa thử trên dữ liệu thật của công ty: `AWAITING_REAL_DATA_VALIDATION`.
