# Đổi kết nối PostgreSQL trên giao diện, chạy như dịch vụ Windows — 27/12/2026

Khép hai mục "Chưa làm" của `2026-12-27-database-move.md` và `2026-12-27-remote-access.md`. Không đổi hạch toán, khóa kỳ, phân quyền; không migration.

## Đổi kết nối PostgreSQL
- Quản trị → Nơi lưu dữ liệu → **Đổi mật khẩu, thông tin kết nối**: thử, lưu, phần mềm khởi động lại. Chỉ quản trị hệ thống. Máy khai `Hak:Provider` hoặc `Hak:DatabasePath` thì bị chặn.
- Nhận đúng dữ liệu bằng hai điều kiện: chuỗi nhật ký kiểm toán ký đúng khóa chủ của máy, và bản ghi đầu chuỗi trùng với dữ liệu đang mở. Cơ sở dữ liệu trống, của phần mềm khác, của bản cài khác (kể cả dùng lại cùng khóa) đều bị từ chối.
- Bản chép cũ hơn của cùng dữ liệu (khôi phục từ sao lưu) nhận được nhưng phải xác nhận riêng, và ghi nhật ký ở cả hai bên.
- Mật khẩu để trống là giữ mật khẩu đang lưu, chỉ khi máy chủ, cổng, tài khoản không đổi, để mật khẩu cũ không bị gửi tới máy khác.
- Mật khẩu đổi trên máy chủ trước mà phần mềm không mở được nữa thì không vào được màn Quản trị: thêm `HAK.exe --database-connection` (`Doi ket noi PostgreSQL.cmd`), và lỗi lúc khởi động nói rõ phải chạy tệp này.

## Dịch vụ Windows
- Dịch vụ `HakErp`, tài khoản riêng ít quyền `NT SERVICE\HakErp`. Thư mục dữ liệu ghi thẳng vào lệnh chạy, vì `%LOCALAPPDATA%` của tài khoản dịch vụ khác của người cài.
- `secret.key` và `direct-access.key` trước đây chỉ tài khoản tạo tệp đọc được: nay thêm tài khoản dịch vụ; thay khóa thì giữ những ai đang đọc được khóa cũ. Gỡ dịch vụ rồi mở bằng biểu tượng vẫn đọc đủ.
- Nâng cấp cơ sở dữ liệu nay chạy sau khi đã báo Windows là dịch vụ đang khởi động; làm trước đó mà quá 30 giây thì Windows coi là hỏng.
- Lưu thiết lập cần khởi động lại: dịch vụ dừng với mã khác 0 để Windows tự mở lại; giao diện báo đợi và có nút tải lại trang.
- Bộ cài: ba cách khởi động (biểu tượng, khi đăng nhập, dịch vụ); cài đè tự dừng và mở lại dịch vụ; gỡ chương trình gỡ cả dịch vụ. Người cài được cấp quyền dừng, mở dịch vụ nên các lần sau không hỏi lại quyền quản trị.
- Từ chối cài khi dữ liệu nằm trên ổ mạng, còn thiết lập bằng biến môi trường của riêng người dùng, hoặc phần mềm đang mở bằng cửa sổ.
- Quản trị → Truy cập từ xa hiện cách chạy; mở ra internet mà chưa là dịch vụ thì nhắc.

## Kiểm chứng
`DatabaseConnectionTests` (phần từ chối trên SQLite; đổi mật khẩu, nơi sai, bản cũ, lệnh tại máy trên PostgreSQL 16), `WindowsServiceTests`, `postgres.test.ts`, `remote.test.ts`, `database.e2e.mjs`, `access.e2e.mjs`. Workflow `installer-test` thêm kịch bản **Dịch vụ Windows** chạy trên Windows của GitHub Actions: cài mới, cài đè, nhập liệu và ghi sổ khi chạy như dịch vụ, tắt đột ngột rồi tự mở lại, chứng chỉ HTTPS đã mã hóa, PostgreSQL lên chậm hơn dịch vụ, gỡ dịch vụ rồi mở lại bằng biểu tượng. Lần chạy đầu đạt 13/14 bước; bước còn lại đếm tiến trình quá sớm, đã sửa phép thử. Kết quả lần sau xem ở PR.

## Chưa kiểm — `AWAITING_REAL_DATA_VALIDATION`
- Khởi động lại máy thật và hộp hỏi quyền quản trị: máy của GitHub không khởi động lại được giữa chừng và chạy sẵn bằng quyền quản trị.
- IP tĩnh, router, Let's Encrypt thật; thư mục chia sẻ mạng dùng tài khoản máy.
- Mỗi máy trạm phải tự đổi mật khẩu PostgreSQL; chưa có cách đổi một lần cho mọi máy.
