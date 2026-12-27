# Gia cố bảo mật, độ tin cậy và CI — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi cách hạch toán.

## Đã làm

1. **Số thập phân giống nhau ở SQLite và PostgreSQL.**
   - Mỗi cột có một giới hạn chung (`HakDbContext.DecimalLimits`): tỷ giá 6 số lẻ, mọi số khác 4 số lẻ. Số vượt giới hạn bị từ chối ngay lúc ghi, ở cả hai loại, kèm tên ô.
   - Trước đây một số cột thuế suất, tỷ giá, đơn giá ở SQLite nhận bao nhiêu số lẻ cũng được, nên về sau không chuyển sang PostgreSQL được; còn PostgreSQL tự làm tròn mà không báo.
   - Hóa đơn điện tử nhập vào có thuế suất, tỷ giá quá dài thì chỉ hóa đơn đó bị loại, có ghi lý do.
2. **Chứng chỉ HTTPS.** Chứng chỉ của máy chủ được tìm theo khóa, không theo thứ tự nơi cấp trả về. Chứng chỉ cũ được giải phóng 2 phút sau khi thay và khi tắt phần mềm, để Windows xóa tệp khóa tạm.
3. **Mạng.**
   - Nội dung gửi lên tối đa 2 MB; tệp đính kèm 8 MB; nhập Excel, gói chứng từ, gói lương, hóa đơn điện tử, sao kê, XML tờ khai 30 MB. Quá mức thì trả 413 kèm câu tiếng Việt.
   - Giới hạn số lần đăng nhập gom địa chỉ IPv6 trên internet theo dải /64. IPv6 trong mạng nội bộ giữ từng địa chỉ.
   - Các nút Thử kết nối cơ sở dữ liệu và Kiểm tra truy cập từ xa dùng chung giới hạn đó.
   - Vào từ internet thì không thử, không đổi được nơi lưu dữ liệu. Lỗi kết nối không còn kèm câu lỗi gốc của PostgreSQL.
   - Tắt mã xác thực thì đóng mọi phiên khác của tài khoản, giữ phiên đang dùng.
4. **Số việc đang chờ.** Chỉ tải khi vào công ty, khi mở lại Tổng quan hoặc Quản lý chu trình, và sau khi ghi xong. Kết quả về muộn của công ty cũ bị bỏ. Thanh bên và màn Quản lý chu trình dùng chung một lần tải.
5. **Nhắc tải lại khi có bản mới.** Mọi trả lời của máy chủ kèm dấu bản đang chạy (`X-App-Build`). Trang đang mở là bản cũ thì hiện thanh nhắc có nút Tải lại. Trang chủ và `sw.js` luôn hỏi lại máy chủ; tệp giao diện của bản cũ trả 404.
6. **Bản dựng không còn cảnh báo.** Bỏ tham số thừa của `EInvoiceNoticeService` và sửa 6 cảnh báo khác. 11 cảnh báo ghép SQL trong mã test được tắt riêng cho dự án test, vì tên bảng viết trong chính test; mã sản phẩm vẫn bị kiểm.
7. **CI.** Đẩy lên nhánh làm việc không chạy CI hai lượt nữa. Dependabot nâng các gói Microsoft và Npgsql cùng một lần.

## Khác với yêu cầu ban đầu

- Lãi suất, hệ số, tỷ lệ thuế TNCN không gây kẹt khi chuyển dữ liệu: SQLite vốn chỉ lưu được 4 số lẻ cho các cột đó. Vì vậy không đổi cột PostgreSQL và không cần migration.
- Nạp chứng chỉ và khôi phục sao lưu giữ mức 2 MB: tệp chứng chỉ chỉ vài chục kB, còn khôi phục chỉ gửi tên tệp.

## Kết quả kiểm tra

- `dotnet build -c Release`: 0 lỗi, 0 cảnh báo.
- Domain 199/199; tích hợp 997/997 trên SQLite và 997/997 trên PostgreSQL 16. Chạy trước khi hòa PR 159; bản sau khi hòa xem CI.
- Giao diện 394/394 sau khi hòa PR 159, lint 0, mọi gói dưới 500 kB (lớn nhất 218 kB).
- E2E tại máy trước khi hòa PR 159: 206 ca đạt; `regroup` và `v153` đỏ do kịch bản thử, sửa rồi chạy lại đạt. Bản sau khi hòa xem mục `e2e` của CI.

## Chưa kiểm chứng

- Việc Windows xóa tệp khóa tạm sau khi giải phóng chứng chỉ: máy thử là Linux.
- Thanh nhắc tải lại với bản cài thật được cài đè. Các trang đang mở từ bản trước đợt này chưa có thanh nhắc, phải tải lại tay một lần.
- PostgreSQL thử trên bản 16; bản dùng chính là 18.6.
