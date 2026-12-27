# Truy cập từ xa: mã xác thực lần hai, HTTPS, mở ra internet bằng IP tĩnh — 27/12/2026

Chị chọn hướng **IP tĩnh, mở ra internet**. Trước đợt này phần mềm chỉ nghe ở máy cài; muốn mở ra ngoài phải tự dựng proxy và chứng chỉ, và mật khẩu là lớp bảo vệ duy nhất.

## Đã làm
- **Mã xác thực lần hai** (TOTP, RFC 6238, dùng được với Google Authenticator, Microsoft Authenticator): từng người tự bật ở nút Mã xác thực của tôi, chân thanh bên; 10 mã dự phòng dùng một lần; mỗi mã 6 số cũng chỉ dùng một lần; nhập sai tính vào bộ đếm khóa như sai mật khẩu. Quản trị bắt buộc được cho mọi người và gỡ mã khi có người mất điện thoại. Khóa mã hóa bằng khóa chủ, mã dự phòng chỉ lưu mã băm.
- **HTTPS trong phần mềm**, không cần proxy: tệp chứng chỉ công ty tự mua (.pfx hoặc .crt kèm .key), hoặc Let's Encrypt tự xin và tự gia hạn. Tên miền và địa chỉ IP tĩnh đều được. Thay chứng chỉ không phải mở lại phần mềm. Chứng chỉ và khóa cất dạng mã hóa.
- **Quản trị → Truy cập từ xa**: chỉ máy này, mạng nội bộ, hoặc internet. Màn hiện điều kiện nào chưa đạt, kiểm tra cổng và tên miền trước khi lưu, ghi việc cần làm trên tường lửa và router. Mọi thay đổi ghi nhật ký kiểm toán.
- Bộ cài có thêm lựa chọn tự chạy khi đăng nhập Windows (mặc định không chọn).

## Phần mềm tự chặn
- Mở ra internet mà chưa bật đăng nhập, chưa bắt buộc mã xác thực, chưa có HTTPS, hoặc địa chỉ là IP nội bộ hay IP dùng chung của nhà mạng.
- Đang mở ra internet thì không bỏ được yêu cầu mã xác thực; người chưa có mã phải bật mã rồi mới làm việc được.
- Từ internet không gọi được phần khởi tạo và nối dữ liệu.
- Cổng HTTP chỉ trả lời nơi cấp chứng chỉ và chuyển sang HTTPS, không nhận dữ liệu.
- Tệp thiết lập hỏng, cổng bận: phần mềm vẫn chạy trên máy này, không mở ra ngoài, và nêu lý do.

## Kiểm chứng
`TwoFactorTests` (có bộ số mẫu của RFC 6238), `RemoteAccessTests` (chạy phần mềm ở tiến trình riêng, vào bằng HTTPS thật, xin chứng chỉ từ nơi cấp dựng trong test), `access.e2e.mjs`. Thử tay với Pebble, máy chủ thử của Let's Encrypt, cho cả tên miền và địa chỉ IP: xin và cài được chứng chỉ. Lỗi bắt được nhờ chạy thật: danh sách `AllowedHosts` chỉ có tên nội bộ nên vào bằng tên miền bị từ chối; nay tự thêm đúng địa chỉ đã khai.

## Chưa làm, chưa kiểm
- Chưa thử với IP tĩnh, router và Let's Encrypt thật; chưa thử trên Windows ngoài CI.
- Tự chạy theo lần đăng nhập Windows, chưa phải dịch vụ Windows: máy khởi động lại mà chưa ai đăng nhập thì chưa vào được từ xa.
- Người chưa bật mã, khi vào lần đầu từ internet, tự bật mã bằng mật khẩu của mình. Nên bật mã cho mọi người trước khi mở ra internet; màn liệt kê ai chưa bật.
