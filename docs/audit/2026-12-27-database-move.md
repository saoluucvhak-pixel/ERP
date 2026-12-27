# Chọn và chuyển nơi lưu dữ liệu (SQLite ↔ PostgreSQL) — 27/12/2026

Trước đợt này phần mềm chạy được trên cả hai loại, nhưng đã nhập liệu ở SQLite thì không có đường chuyển sang PostgreSQL, và loại dữ liệu phải khai bằng biến môi trường.

## Đã làm
- Quản trị → **Nơi lưu dữ liệu**: xem đang dùng loại nào, thử kết nối, chuyển trọn dữ liệu sang loại còn lại (cả hai chiều). Chỉ quản trị hệ thống dùng được.
- Lựa chọn ghi ở `database.json` trong thư mục dữ liệu, mật khẩu PostgreSQL mã hóa bằng khóa chủ. Máy đã khai `Hak:Provider` hoặc `Hak:DatabasePath` thì theo khai báo đó, màn chỉ hiện.
- Chuyển theo mô hình dữ liệu chung (`DatabaseMove`): khóa ghi dữ liệu cũ; chép vào nơi trống; đọc lại so số dòng và dấu nội dung từng bảng; dựng lại khóa ngoại, trigger bất biến; so chuỗi nhật ký kiểm toán. Tất cả nằm trong một giao dịch, sai một chỗ thì hoàn tác, chưa đổi gì.
- Chuyển xong phần mềm tự tắt; mở lại là dùng dữ liệu mới. Dữ liệu cũ giữ nguyên.

- **Nối tới dữ liệu chung**: máy vừa cài chọn ở lần mở đầu, nhập thông tin PostgreSQL và tệp `secret.key` của máy đang dùng. Chỉ nhận từ chính máy đó, khi chưa có người dùng; khóa sai, khác phiên bản hoặc cơ sở dữ liệu chưa có sổ sách thì từ chối. Khóa cũ của máy đổi tên và giữ lại.
- **Thư mục tệp đính kèm dùng chung**: đổi ở cùng chỗ; chép, so mã băm từng tệp, thư mục cũ giữ nguyên. Trước đây ảnh nằm riêng ở từng máy nên máy khác không mở được.

## Từ chối chuyển khi
nơi nhận đã có dữ liệu hoặc là của phần mềm khác; đang mở trực tiếp không mật khẩu (phải bật đăng nhập trước khi sang PostgreSQL); có dữ liệu không vừa kiểu cột (báo đúng bảng, cột); người bấm không phải quản trị hệ thống.

## Kiểm chứng
`DatabaseMoveTests`, `DatabaseSwitchTests` (đủ hai chiều với PostgreSQL 16 thật), `GoLiveYearTests` (dữ liệu trọn năm: kho, BDMT, ngoại tệ, tài sản, thuế, lương; số dư từng tài khoản và B01-DN bằng nhau sau khi chuyển đi, chuyển về), `web/e2e/database.e2e.mjs`.

## Chưa làm
- Chưa đo thời gian chuyển với dữ liệu lớn và chưa chạy trên dữ liệu thật.
- Đổi mật khẩu PostgreSQL sau khi đã nối: chưa có màn sửa; phải khai bằng biến môi trường (docs/08 mục 4).
