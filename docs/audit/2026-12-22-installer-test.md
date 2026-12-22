# Thử bộ cài Windows — 22/12/2026

Chạy thật trên máy Windows của GitHub Actions (`windows-latest`), dữ liệu giả, bằng workflow `installer-test`. Không chạy trên máy đang dùng, không dùng dữ liệu thật.

## Lỗi tìm được và đã sửa

| Lỗi (tái hiện trên Windows) | Hậu quả | Sửa |
|---|---|---|
| Cài đè vẫn hỏi thư mục dữ liệu, còn khuyên chọn ổ khác; chọn nơi khác thì chỉ đổi đường dẫn, không chép dữ liệu | HAK mở ra trống, đòi tạo quản trị đầu tiên. Dữ liệu cũ vẫn nguyên ở thư mục cũ | `HAK.iss`: đã có `hak.db` thì bỏ qua trang này và ghi thư mục đang dùng ở trang Ready. Đổi nơi lưu bằng `Doi thu muc du lieu.cmd` |
| Thư mục dữ liệu có dấu tiếng Việt bị ghi thành `?` trong `data-location.txt` | HAK không khởi động | Bộ cài ghi UTF-8; các tệp `.cmd` đọc bằng bảng mã 65001 |
| Tệp giao diện cũ (tên kèm mã băm) nằm lại sau mỗi lần cài đè | Thư mục chương trình phình dần | `[InstallDelete]` xóa `wwwroot` trước khi chép |

Sửa thêm theo đọc mã, không tái hiện trên bản cũ:

- `Doi thu muc du lieu.cmd` chép đè lên sổ sách có sẵn ở nơi mới (nguy hiểm nhất khi quay về thư mục cũ sau lỗi thứ nhất), và chép được cả khi HAK đang ghi. Nay nơi mới đã có sổ sách thì không chép, chỉ hỏi có chuyển sang dùng không; HAK đang chạy thì từ chối.
- Gỡ ở chế độ ngầm (`/VERYSILENT`) không còn mở hộp thoại chờ bấm OK.

## Đã thử trên Windows

- **Cài mới:** bấm qua từng trang, chọn `C:\Dữ liệu HAK\Sổ sách`, Finish thì HAK mở; mã băm từng tệp, biểu tượng Start Menu, giao diện trong Edge; nhập liệu, ghi sổ, ảnh đính kèm, sao lưu; bản thử nghiệm chạy song song; cài lại khi HAK đang mở; đổi thư mục dữ liệu; khôi phục mật khẩu quản trị; gỡ (giao diện và ngầm) rồi cài lại; tài khoản Windows thường tên `Kế toán Thúy`.
- **Cài đè** lên bản 20/10/2026 (`f2ab3be`) và bản 22/12/2026 (`5c337a5`), HAK đang mở: bộ cài tự đóng HAK; mọi dòng của mọi bảng (trừ phiên đăng nhập và bảng migration), ảnh, `secret.key`, tệp sao lưu giữ nguyên; đăng nhập bằng mật khẩu cũ; ghi sổ tiếp được.

## Chưa thử

- Máy của kế toán, Windows 10/11 bản thường (máy GitHub là Windows Server), cảnh báo SmartScreen khi tải bộ cài chưa ký, phần mềm diệt virus.
- Dữ liệu thật và dữ liệu lớn; chế độ PostgreSQL qua bộ cài.
- Bản sao lưu `.hakbk` lập bằng bản 20/10 chưa kiểm tra được bằng bản mới (lỗi 500, thiếu bảng `audit_chain_anchors`); sửa ở PR sao lưu tự động. Bước này đang để mức cảnh báo (`-Known` trong `installer-test.ps1`): gộp PR đó xong thì bỏ `-Known`.
