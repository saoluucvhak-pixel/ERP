# 08 — Hướng dẫn vận hành (cài đặt, LAN, sao lưu, nâng cấp) — v0.1

> Bộ cài MSI/EXE bằng Tauri (GĐ8) chưa có — cần bộ C++ của Visual Studio Build Tools, phải cài bằng quyền quản trị. Trong lúc chờ, dùng **gói chạy độc lập** (mục 1a).
> Nội dung pháp lý (hệ thống TK, biểu mẫu TT 99/2025) **[CẦN XÁC MINH]** — xem docs/07.

## 1. Mô hình triển khai

| Mô hình | Lưu trữ | Khi nào dùng |
|---|---|---|
| Một máy | SQLite (một tệp `.db`) | 1 người dùng / 1 máy |
| Mạng nội bộ (LAN) | PostgreSQL trên máy chủ; mỗi máy trạm chạy API riêng ở `127.0.0.1` kết nối tới máy chủ CSDL | Nhiều người cùng làm |

Ở chế độ LAN, các lệnh ghi được xếp lượt bằng khóa `pg_advisory_xact_lock` (đọc vẫn song song); xung đột deadlock/serialization tự chạy lại tối đa 5 lần.

## 1a. Gói chạy độc lập (không cần cài .NET / Node)

Tạo gói (máy phát triển): `.\tools\package\package.ps1` → thư mục `artifacts\HAK` gồm:
- `HAK.exe` — API kèm .NET, một tệp, khoảng 120 MB;
- `wwwroot` — giao diện; API phục vụ cùng địa chỉ, có header bảo mật CSP, nosniff, chống nhúng khung;
- `Chay HAK.cmd` — môi trường Production, cổng 5080;
- `Chay HAK - thu nghiem.cmd` — môi trường Test, cổng 5081, CSDL riêng;
- `Khoi phuc mat khau quan tri.cmd`;
- `Cai dich vu Windows.cmd`, `Go dich vu Windows.cmd` — chạy như dịch vụ (mục 4a);
- `Doi ket noi PostgreSQL.cmd` — sửa kết nối khi phần mềm không mở được (mục 4);
- `DOC-TRUOC.txt`;
- `SHA256SUMS.txt`.

Chép cả thư mục sang máy dùng rồi chạy tệp `.cmd`. Các tệp `.cmd` phải là ASCII (chữ không dấu) và xuống dòng CRLF — cmd.exe đọc lệch tệp UTF-8 / LF (lỗi gặp thật 17/10/2026; `.gitattributes` khóa `*.cmd eol=crlf`).

Dữ liệu nằm ở `%LOCALAPPDATA%\HAK\<môi trường>\`, không nằm trong thư mục chương trình. Vì vậy thay bản mới chỉ cần thay thư mục; nhớ sao lưu trước, xem mục 6.

Đã thử: gói chạy ở môi trường Test với CSDL tạm. Màn hình lần chạy đầu hiển thị đúng. Chuyển trang và gọi API đúng (đường `/api` không tồn tại trả 404), trình duyệt không báo lỗi CSP.

Gói **chưa ký số** — Windows SmartScreen có thể cảnh báo. Ký mã bằng chứng thư của doanh nghiệp thuộc GĐ8.

## 2. Cấu hình

Đặt trong `appsettings.json` cạnh `Hak.Api.exe`, hoặc bằng biến môi trường (dấu `:` thay bằng `__`, ví dụ `Hak__Provider`).

| Khóa | Giá trị | Mặc định |
|---|---|---|
| `Hak:Environment` | `Development` / `Test` / `Production` | `Production` (máy phát triển phải ghi rõ `--Hak:Environment=Development`) |
| `Hak:Provider` | `Sqlite` / `PostgreSQL` | `Sqlite` |
| `Hak:DatabasePath` | Đường dẫn tệp SQLite | `%LOCALAPPDATA%\HAK\<môi trường>\hak.db` |
| `ConnectionStrings:Hak` | Chuỗi kết nối PostgreSQL — **chỉ đặt bằng biến môi trường `ConnectionStrings__Hak`**, không ghi vào tệp trong kho mã | — |
| `Hak:BackupPath` | Thư mục bản sao lưu | `%LOCALAPPDATA%\HAK\<môi trường>\backups` |
| `AllowedHosts` | Tên máy được phép trong header Host, ngăn cách bằng `;` | `localhost;127.0.0.1;[::1]` (nếu cho máy khác truy cập API/giao diện, thêm tên máy: `AllowedHosts=localhost;may-chu`) |
| `Hak:LoginRateLimitPerMinute` | Số lần gọi đăng nhập / tạo quản trị đầu tiên tối đa mỗi phút trên một IP (quá thì trả 429); `0` = tắt | `30` |
| `Hak:SecretKey` | Khóa chủ (base64 của 32 byte) mã hóa khóa trao đổi lương/chứng từ trong CSDL; nên đặt bằng biến môi trường `Hak__SecretKey` | Không đặt → tự tạo tệp `secret.key` (`Hak:SecretKeyFile`, mặc định `%LOCALAPPDATA%\HAK\<môi trường>\secret.key`). Môi trường `Test` không mã hóa |
| `--urls` | Địa chỉ API | Nên giữ `http://127.0.0.1:<cổng>` (chỉ máy này truy cập) |

Mọi phản hồi kèm header bảo mật (CSP, X-Frame-Options, nosniff, Referrer-Policy); ở Production có thêm HSTS khi truy cập qua HTTPS.

Production + PostgreSQL: chương trình **từ chối khởi động** nếu `SslMode=Disable`.

## 3. Lần chạy đầu (trình tự bắt buộc)

1. Khởi động API. CSDL được tạo/nâng cấp tự động (migration) và nạp dữ liệu tham chiếu (vai trò, quyền, loại tiền).
2. Mở giao diện: khi CSDL chưa có người dùng, màn hình đăng nhập chuyển sang **Lần chạy đầu** → tạo quản trị hệ thống (mật khẩu ≥ 10 ký tự). Chỉ làm được một lần.
   Màn này có hai cách mở ERP (bản một máy, từ 23/12/2026):
   - **Mở trực tiếp**: chỉ dùng trên chính máy đó, mở bằng biểu tượng ERP. Biểu tượng chạy `HAK.exe --direct-ticket` để lấy vé dùng một lần, gắn với tài khoản Windows đã khởi tạo; gõ địa chỉ vào trình duyệt hoặc vào từ máy khác thì không vào được. Không có mật khẩu chung nào.
   - **Tài khoản đăng nhập**: mỗi người một mật khẩu. Bắt buộc khi dùng qua mạng nội bộ hoặc PostgreSQL.
   Đổi qua lại ở **Quản trị → Tài khoản & đăng nhập**, có kiểm tra và ghi nhật ký, không ảnh hưởng sổ sách. Trước khi bỏ mở trực tiếp phải đặt được mật khẩu quản trị.
3. **Quản trị → Chế độ kế toán**: khai báo phiên bản (mã, hiệu lực, ít nhất một căn cứ pháp lý). Phiên bản mới luôn **CHƯA xác minh**; chỉ bấm *Xác minh* sau khi đã đối chiếu văn bản gốc và ghi rõ người ký.
4. **Quản trị → Công ty**: tạo công ty (đồng tiền hạch toán, chế độ kế toán).
5. **Quản trị → Người dùng**: tạo người dùng, cấp vai trò theo công ty. Nguyên tắc: người lập chứng từ khác người duyệt/ghi sổ.
   Mật khẩu quản trị đặt chỉ là mật khẩu tạm: người mới, hoặc người vừa được đặt lại mật khẩu, phải đổi ở lần đăng nhập kế tiếp rồi mới vào được ERP. Người đang dùng từ trước không bị bắt đổi.
   Công ty một người: khi tạo công ty chọn "Tôi dùng một mình" để một người vừa lập vừa duyệt. Khi thêm người thứ hai, phần mềm hỏi có bật lại việc tách người lập và người duyệt không.
   Vai trò tự tạo chỉ có quyền **Kho** hoặc **Bảo trì** nay mở được đúng màn của mình: thủ kho thấy vật tư, kho, phiếu và số lượng tồn; tổ bảo trì thấy tài sản, yêu cầu, lịch. Các vai trò này không thấy sổ, công nợ, lương, giá bán, hạn mức. Vai trò mặc định không được thêm quyền gì.
6. Đăng nhập vào công ty → **Thiết lập & Quản trị → Thiết lập**. Mục *Thiết lập ban đầu* liệt kê tám việc theo thứ tự, việc nào chưa xong thì có nút đi tới chỗ xử lý:
   - Năm tài chính (tạo kỳ tháng);
   - Hệ thống tài khoản — nhập hàng loạt ở **Danh mục → Nhập từ Excel/CSV** (tải tệp mẫu, *Kiểm tra*, rồi *Nhập*); sau đó **mở TK chi tiết trước khi hạch toán** ở **Danh mục → Hệ thống tài khoản** (dạng cây): nút **+ TK con** trên TK cần chi tiết (vd 331 → 3311 phải trả người bán, 3318 hàng về chưa có hóa đơn; 112 → 1121 theo từng ngân hàng). TK cha tự chuyển thành TK tổng hợp; khi TK cha đã có bút toán hoặc đã gắn vai trò thì không chuyển được — phần mềm báo lý do;
   - Vai trò tài khoản (ánh xạ mọi vai trò bắt buộc; thiếu thì phân hệ từ chối ghi sổ `RULE_ROLE_UNMAPPED`);
   - Hạch toán tự động: khai định khoản phiếu thu, phiếu chi, báo nợ, báo có (chưa khai thì không lập được phiếu);
   - Đối tượng, kho, vật tư, phương pháp tính giá theo kho.
7. Số dư đầu kỳ: tab *Nhập từ Excel/CSV* → *Số dư đầu kỳ* → tạo chứng từ OPB (Nháp) → **Chứng từ**: gửi duyệt → duyệt → ghi sổ. Công nợ nhập chi tiết từng hóa đơn còn nợ (có hạn thanh toán) để theo dõi thanh toán sau này. Nhập sai thì đảo OPB **đúng ngày của nó** rồi nhập lại: báo cáo chỉ còn số mới ở cột đầu kỳ. Khi thẻ TSCĐ/CCDC đã ghi tăng từ OPB thì không đảo được nữa, dùng chứng từ điều chỉnh.
   Tồn kho đầu kỳ: nhập danh mục vật tư, rồi chọn loại *Tồn kho đầu kỳ* với một **TK trung gian**. Mỗi kho được tạo một phiếu nhập NHÁP, ghi Nợ TK kho / Có TK trung gian. Trong chứng từ OPB, ghi **Nợ TK trung gian** thay cho các TK hàng tồn kho, để TK trung gian về 0. Kho phải đã có phương pháp tính giá trước khi ghi sổ phiếu. Sau khi ghi sổ, dùng đối chiếu kho – sổ cái để kiểm tra.
   TSCĐ/CCDC đầu kỳ: làm sau khi chứng từ OPB đã ghi sổ. Chọn loại *TSCĐ / CCDC đầu kỳ* và nhập số chứng từ OPB.
   - Nguyên giá từng thẻ được lấy từ dòng Nợ TK tài sản trên OPB.
   - Hao mòn lũy kế và số tháng còn lại khai trên tệp; khấu hao tiếp từ ngày số dư, không trích bù kỳ cũ.
   - Với CCDC, nhập giá trị còn lại vào cột Nguyên giá.
   - Thẻ ở trạng thái nháp; người thứ hai ghi tăng.
8. Đối chiếu: Bảng cân đối số phát sinh tại ngày số dư phải khớp số liệu phần mềm cũ trước khi bắt đầu ghi nghiệp vụ mới.

## 3a. Chế độ kế toán theo năm và chuyển chế độ

Mỗi năm tài chính theo một chế độ. Xem ở **Thiết lập → Chế độ kế toán**. Phần mềm không tự đổi chế độ.

**Công ty mới theo TT133:** Quản trị → Chế độ kế toán → *Điền sẵn TT 133/2016* → Khai báo; tạo công ty với chế độ này; mở năm tài chính; Danh mục → Nhập từ Excel/CSV → *Lấy danh mục đề xuất của chế độ* → Kiểm tra → Nhập; Báo cáo theo mẫu → Mẫu báo cáo → *Nạp bộ mẫu đi kèm*. Mẫu nạp vào là bản nháp, đối chiếu văn bản gốc rồi mới xác minh.

**Chuyển chế độ (ví dụ TT133 sang TT99):**
1. Khóa hết các kỳ của năm cũ, mở năm mới, chưa ghi sổ nghiệp vụ nào của năm mới.
2. Lập hồ sơ: chọn năm, chế độ mới, ghi căn cứ, số thông báo gửi cơ quan thuế, giải trình. Bấm *Lấy bảng tài khoản*, xem từng dòng gợi ý. Tài khoản tách làm nhiều thì bấm *Tách…*, số dư Có gõ số âm.
3. *Mô phỏng*. Mục "Phải xử lý" và "Chờ phân loại" phải hết mới áp dụng được. Lưu nháp.
4. **Sao lưu** (mục 5). Người có quyền khóa kỳ, khác người lập, mở hồ sơ, xem bảng chuyển đổi rồi *Áp dụng*. Không có nút hoàn tác; muốn quay lại phải khôi phục bản sao lưu.
5. Sau khi chuyển: lập bộ quy tắc kết chuyển mới, xem lại vai trò tài khoản và tài khoản mặc định, nạp bộ mẫu của chế độ mới, so bảng cân đối đầu năm mới với cuối năm cũ.

## 3b. Đầu năm mới: chuyển lãi, lỗ năm trước (4212 sang 4211)

Màn **Kỳ kế toán** tự hiện khung *Chuyển lãi/lỗ năm trước* khi năm mới đã bắt đầu và còn số dư phải chuyển.
1. Khóa hết các kỳ của năm trước. Còn kỳ mở thì khung chỉ nhắc, chưa có nút.
2. Bấm *Xem trước và lập chứng từ*, kiểm số, bấm *Tạo chứng từ nháp*. Chứng từ ghi ngày đầu năm mới.
3. Gửi duyệt, duyệt, ghi sổ ở màn Chứng từ như mọi chứng từ khác.

- Năm đầu dùng phần mềm: số lấy từ chứng từ số dư đầu kỳ (OPB), vì không có năm trước để khóa.
- Đã lập tay bút toán giữa 4212 và 4211 thì phần mềm coi là đã chuyển. Số khác số dư đầu năm thì báo lệch.
- Mở lại năm trước và làm đổi lãi, lỗ: bản nháp không ghi sổ được nữa; bản đã ghi sổ thì khung báo lệch, đảo rồi lập lại.
- Công ty dùng số hiệu khác 4212, 4211: khai vai trò `YEAR_RESULT_CURRENT`, `YEAR_RESULT_PRIOR` ở Thiết lập.
- Năm có chuyển chế độ kế toán: áp dụng hồ sơ chuyển chế độ trước, rồi mới chuyển lãi, lỗ (mục 3a đòi năm mới chưa có nghiệp vụ).

## 4. Chế độ LAN với PostgreSQL

Máy chủ CSDL (đã thử với PostgreSQL 18.6):

```sql
CREATE ROLE hak_app LOGIN PASSWORD '<mật khẩu mạnh>';
CREATE DATABASE hak OWNER hak_app ENCODING 'UTF8';
```

- `postgresql.conf`: `listen_addresses = '<IP LAN của máy chủ>'`, `ssl = on` (chứng chỉ máy chủ).
- `pg_hba.conf`: chỉ cho dải mạng nội bộ, bắt buộc SSL và scram:
  `hostssl  hak  hak_app  192.168.1.0/24  scram-sha-256`
- Tường lửa Windows: mở cổng PostgreSQL **chỉ** cho dải LAN.

### Đã nhập liệu ở SQLite, nay chuyển sang PostgreSQL
1. Sao lưu, rồi báo mọi người ngừng nhập.
2. Quản trị → **Nơi lưu dữ liệu**: nhập máy chủ, cổng, tên cơ sở dữ liệu trống, tài khoản, mật khẩu → **Thử kết nối** → **Chuyển sang PostgreSQL**. Đang mở trực tiếp không mật khẩu thì phải bật đăng nhập trước.
3. Phần mềm so khớp từng bảng rồi tự tắt. Mở lại, đối chiếu bảng cân đối số phát sinh, rồi chạy thử sao lưu (PostgreSQL cần `pg_dump`, xem mục 5).
4. Dữ liệu SQLite cũ giữ nguyên trong thư mục dữ liệu; chỉ xóa khi đã đối chiếu xong.

Chuyển về SQLite làm ở cùng chỗ; các máy khác phải tắt phần mềm trước. Lựa chọn nằm ở `database.json` trong thư mục dữ liệu, đi cùng `secret.key`; mất `secret.key` thì không mở được mật khẩu PostgreSQL trong tệp này. Máy đã đặt `Hak__Provider` hoặc `Hak__DatabasePath` thì theo biến đó.

### Đổi mật khẩu, địa chỉ của PostgreSQL đang dùng
1. Đổi trên máy chủ PostgreSQL trước: `ALTER ROLE hak_app PASSWORD '<mật khẩu mới>';`
2. Làm ngay sau đó: Quản trị → **Nơi lưu dữ liệu** → **Đổi mật khẩu, thông tin kết nối** → nhập mật khẩu mới → **Thử kết nối** → **Lưu kết nối**. Kết nối đang mở chỉ giữ được vài phút sau khi mật khẩu trên máy chủ đổi.
3. Phần mềm khởi động lại. Các máy khác dùng chung dữ liệu cũng phải đổi ở từng máy.

- **Để quá lâu, phần mềm không mở được nữa:** chạy *WATER ERP - Doi ket noi PostgreSQL* trong Start Menu (`Doi ket noi PostgreSQL.cmd`) tại máy đó.
- Phần mềm chỉ nhận đúng dữ liệu của bản cài này; cơ sở dữ liệu trống hoặc của bản cài khác bị từ chối. Bản khôi phục từ sao lưu (`_restored_`) nhận được nhưng phải xác nhận, vì số liệu nhập sau lần sao lưu đó sẽ không còn thấy.
- Máy khai bằng biến môi trường (`Hak__Provider`, `ConnectionStrings__Hak`) thì sửa ở biến đó, màn này chỉ hiện.

### Thêm máy thứ hai trở đi
1. Ở máy đầu, nếu cần xem ảnh trên mọi máy: tạo một thư mục chia sẻ trống, rồi Quản trị → Nơi lưu dữ liệu → Tệp đính kèm → **Đổi thư mục**.
2. Cài cùng phiên bản trên máy mới. Lần mở đầu chọn **Nối tới dữ liệu chung**, nhập thông tin PostgreSQL, chọn tệp `secret.key` chép từ thư mục dữ liệu của máy đầu và thư mục tệp đính kèm dùng chung.
3. Phần mềm tự tắt; mở lại và đăng nhập bằng tài khoản được cấp. Xóa bản chép `secret.key` trung gian (USB, thư mục tạm).

Khai bằng biến môi trường (thay cho màn hình, dùng khi cài hàng loạt), ở mỗi máy trạm:

```
setx ConnectionStrings__Hak "Host=<máy chủ>;Port=5432;Database=hak;Username=hak_app;Password=<...>;SslMode=VerifyFull"
setx Hak__Provider PostgreSQL
setx Hak__Environment Production
```

API trên máy trạm chỉ nghe `127.0.0.1`. Không mở cổng API ra mạng.

## 4a. Máy chủ của công ty: chạy như dịch vụ Windows

Dùng khi máy khác truy cập vào máy này, nhất là khi mở ra internet: máy khởi động lại mà chưa ai đăng nhập Windows thì phần mềm vẫn chạy.

**Cài:** chọn *Dịch vụ Windows* ở trang chọn việc của bộ cài, hoặc sau này đóng phần mềm rồi mở *WATER ERP - Cai dich vu Windows* trong Start Menu. Windows hỏi quyền quản trị một lần. **Gỡ:** *WATER ERP - Go dich vu Windows*; dữ liệu giữ nguyên, trở lại mở bằng biểu tượng.

- Dịch vụ tên `HakErp`, chạy bằng tài khoản riêng ít quyền `NT SERVICE\HakErp`, không phải tài khoản quản trị. Lúc cài, tài khoản này được cấp quyền trên thư mục dữ liệu và tệp khóa.
- Dùng cùng dữ liệu với biểu tượng. Đường dẫn dữ liệu ghi sẵn trong dịch vụ, nên muốn đổi thư mục dữ liệu thì gỡ dịch vụ, chạy `Doi thu muc du lieu.cmd`, rồi cài lại dịch vụ.
- Bấm biểu tượng khi dịch vụ đang chạy chỉ mở trình duyệt. Dịch vụ đang dừng thì biểu tượng mở lại dịch vụ, không chạy bản thứ hai.
- Phần mềm hỏng giữa chừng, hoặc PostgreSQL chưa lên khi bật máy: Windows tự mở lại sau 5 giây, 15 giây, rồi mỗi phút. Lý do nằm ở Event Viewer → Windows Logs → Application.
- Lưu thiết lập cần khởi động lại (truy cập từ xa, nơi lưu dữ liệu) thì dịch vụ tự khởi động lại, đợi khoảng nửa phút rồi tải lại trang.
- **Thư mục mạng** (`\\MAYCHU\...` cho tệp đính kèm, bản sao lưu): cấp quyền đọc, ghi cho **tài khoản máy** `TENMIEN\TENMAY$` ở máy chia sẻ. Máy không vào miền (workgroup) thường không dùng được cách này; để thư mục đó ngay trên máy chủ. Ổ mạng gắn chữ cái (`Z:`) dịch vụ không thấy.
- Thiết lập bằng `setx` của riêng một người dùng (`Hak__...`, `HAK_BACKUP_PASSPHRASE`) dịch vụ không đọc được: phần cài sẽ báo tên biến và dừng. Đặt lại trong phần mềm ở Quản trị.
- Bộ thử nghiệm (cổng 5081) vẫn mở bằng biểu tượng riêng, không chạy như dịch vụ.

Xem đang chạy cách nào: Quản trị → Truy cập từ xa, dòng *Cách chạy*.

## 5. Sao lưu và khôi phục

### Khóa chủ (secret.key)
Khóa trao đổi (HMAC) trong CSDL được mã hóa AES-256-GCM bằng khóa chủ nằm **ngoài** CSDL và ngoài bản sao lưu `.hakbk`. Khóa chủ cũng ký chuỗi nhật ký kiểm toán: kiểm tra / khôi phục bản sao lưu cần đúng khóa này. Lưu `secret.key` (hoặc giá trị `Hak__SecretKey`) ở nơi an toàn, tách khỏi bản sao lưu CSDL. Mất khóa chủ thì khôi phục CSDL xong phải cấp lại các khóa trao đổi (Lương → Khóa trao đổi). Khi nâng cấp, khóa đang lưu dạng thường tự được mã hóa ở lần khởi động đầu. Chế độ LAN: mỗi máy chạy API cần cùng khóa chủ.

### SQLite (một máy)
- **Quản trị → Sao lưu**: tạo bản `.hakbk` (ảnh chụp trực tuyến, không cần dừng phần mềm), mã hóa AES-256-GCM bằng mật khẩu sao lưu ≥ 12 ký tự. **Mất mật khẩu sao lưu là mất bản sao lưu** — lưu mật khẩu tách biệt (két / quản lý mật khẩu).
- Nguyên tắc 3-2-1: 3 bản, 2 loại thiết bị, 1 bản ngoài văn phòng. Tối thiểu sao lưu cuối mỗi ngày làm việc và trước khi khóa sổ / nâng cấp.
- **Kiểm tra** định kỳ (hằng tháng): giải mã, kiểm SHA-256, `integrity_check`, chuỗi nhật ký kiểm toán của mọi công ty.
- **Khôi phục**: tạo tệp `restored-*.db` bên cạnh bản sao lưu (không ghi đè CSDL đang chạy). Sau đó: dừng phần mềm → đặt `Hak:DatabasePath` tới tệp khôi phục → khởi động → kiểm tra số liệu → giữ tệp cũ ít nhất đến khi xác nhận.

### Sao lưu tự động hằng ngày (SQLite và PostgreSQL) — 22/12/2026
**Bật trên màn hình:** Quản trị → Sao lưu → *Cài đặt sao lưu tự động*: giờ sao lưu, số ngày giữ, thư mục chép thêm, mật khẩu sao lưu (≥ 12 ký tự, nhập hai lần) → **Lưu cài đặt** → **Chạy thử ngay**. Có hiệu lực ngay, không cần mở lại phần mềm. Phần mềm không tự bật được khi chưa có mật khẩu do người dùng đặt.

Mỗi lần chạy: tạo bản `.hakbk` mã hóa → giải mã kiểm tra toàn vẹn (cơ sở dữ liệu, chuỗi nhật ký kiểm toán) → chép sang thư mục thứ hai và so mã băm → dọn bản cũ.
- **Máy tắt lúc đến giờ:** chạy bù khoảng 2 phút sau khi mở phần mềm. HAK phải đang chạy thì mới sao lưu được.
- **Lỗi** thì thử lại sau 30 phút; nếu chỉ lỗi chép (chưa cắm USB, mất mạng) thì chỉ chép lại. Bản không qua kiểm tra không được tính là thành công, không chép ra ngoài, và chỉ giữ bản mới nhất.
- **Dọn bản cũ** chỉ áp dụng cho bản theo lịch của chính máy này quá số ngày giữ. Luôn còn 7 bản lịch mới nhất, 7 bản đạt đủ mới nhất và bản đạt đủ gần nhất ở từng nơi. Bản làm tay, bản đã ghim, bản không rõ nguồn (do phiên bản trước 01/01/2027 tạo) không bao giờ tự xóa. Nguồn làm tay hay theo lịch do hệ thống ghi, không theo ghi chú. Xem trước danh sách dọn ở Quản trị → Sao lưu → *Dọn bản cũ và dung lượng*.
- Quản trị → Sao lưu hiện riêng: bản tạo gần nhất, bản kiểm tra đầy đủ gần nhất (CSDL và từng tệp đính kèm khớp sổ), lần chép ra ngoài đã đọc lại khớp, lần diễn tập phục hồi; cảnh báo khi quá 48 giờ chưa có bản **đã kiểm tra đầy đủ** (bản mới tạo mà chưa kiểm tra không làm hết cảnh báo).
- **Kết quả kiểm tra** tách ba câu hỏi: cơ sở dữ liệu đạt, hồ sơ đính kèm đủ và đúng, sẵn sàng phục hồi. CSDL đạt mà hồ sơ chưa đủ thì vẫn giữ bản để cứu sổ, có cảnh báo, không tính là bản đầy đủ; phục hồi khi đó chỉ được *Cứu riêng CSDL* (nhập lý do, ra vùng `rescue-*`).
- **Sự cố mất máy, phục hồi sang máy sạch, quay lui:** xem `docs/15-PHUC-HOI-SAU-SU-CO.md`.
- **Cất riêng hai thứ:** mật khẩu sao lưu và tệp `secret.key`. HAK không tự chép `secret.key` theo bản sao lưu; mất một trong hai thì không khôi phục được.
- Đổi mật khẩu sao lưu: bản cũ vẫn mở bằng mật khẩu cũ.

Cài đặt lưu ở `auto-backup.json` trong thư mục dữ liệu của máy đó (`Hak:AutoBackup:SettingsFile`), mật khẩu mã hóa bằng khóa chủ. Ai đọc được cả tệp này và `secret.key` thì giải mã được, nên giữ quyền truy cập thư mục dữ liệu. Môi trường `Test` không có khóa chủ nên phải đặt mật khẩu bằng biến môi trường.

Cách cũ vẫn dùng được khi **chưa** lưu cài đặt trên màn hình (`Cai dat sao luu tu dong.cmd` hoặc biến môi trường); đã lưu trên màn hình thì cài đặt đó được ưu tiên:

| Biến | Ý nghĩa | Mặc định |
|---|---|---|
| `Hak__AutoBackup__Enabled` | `true` để bật | tắt |
| `HAK_BACKUP_PASSPHRASE` | Mật khẩu sao lưu (≥ 12 ký tự). **Không ghi vào tệp cấu hình** | — |
| `Hak__AutoBackup__Time` | Giờ sao lưu HH:mm theo giờ máy | `22:00` |
| `Hak__AutoBackup__CopyPath` | Thư mục thứ hai **ngoài máy này** | không |
| `Hak__AutoBackup__KeepDays` | Số ngày giữ bản tự động | 30 |

**Bản sao lưu của phiên bản cũ** kiểm tra và khôi phục được: phần mềm nâng cấp bản chép lên cấu trúc hiện tại, tệp `.hakbk` giữ nguyên.

### Chọn nơi lưu dữ liệu và gỡ chương trình không mất dữ liệu — 26/10/2026
- **Chọn thư mục dữ liệu:** bộ cài `HAK-Setup.exe` có trang "Thư mục lưu dữ liệu" (mặc định `%LOCALAPPDATA%\HAK`; nên chọn ổ khác ổ Windows, ví dụ `D:\HAK-DuLieu`). Lựa chọn lưu ở `%LOCALAPPDATA%\HAK\data-location.txt` (nằm ngoài thư mục chương trình); các tệp `Chay HAK*.cmd` đọc tệp này và đặt `Hak__DataRoot`. Dữ liệu nằm ở `<thư mục>\Production` (sổ chính thức) và `<thư mục>\Test` (thử nghiệm): `hak.db`, `attachments`, `backups`, `secret.key`.
- **Cài đè / cài lại:** máy đã có sổ sách thì bộ cài không hỏi lại thư mục dữ liệu, chỉ ghi rõ thư mục đang dùng ở trang Ready to Install. Bộ cài dựng **trước 22/12/2026** có hỏi: phải để nguyên thư mục đang hiện, chọn nơi khác thì HAK mở ra trống (dữ liệu cũ vẫn còn ở thư mục cũ; tắt HAK, mở `data-location.txt` bằng Notepad, ghi lại đường dẫn thư mục cũ rồi mở HAK; **không** chạy `Doi thu muc du lieu.cmd` của bản cũ để quay về, vì tệp đó chép đè CSDL trống lên sổ sách).
- **Đổi sau này:** tắt HAK, chạy `Doi thu muc du lieu.cmd`, nhập thư mục mới. Nơi mới đã có sổ sách thì phần mềm không chép, chỉ hỏi có dùng sổ sách đó không. Dữ liệu được CHÉP sang nơi mới (robocopy) và GIỮ NGUYÊN ở nơi cũ; kiểm tra xong chị tự xóa thư mục cũ.
- **Gỡ chương trình không xóa dữ liệu:** bộ cài không có bước xóa thư mục dữ liệu; khi gỡ, hộp thoại cho biết dữ liệu còn ở đâu. Cài lại hoặc nâng cấp thì dữ liệu cũ dùng tiếp (cùng `data-location.txt`).
- Cấu hình trực tiếp: `Hak__DataRoot` (cả bốn thứ trên) hoặc từng đường dẫn riêng `Hak:DatabasePath`, `Hak:AttachmentsPath`, `Hak:BackupPath`, `Hak:SecretKeyFile` (ghi đè). Đã thử trên Windows (GitHub Actions, 22/12/2026) với thư mục có dấu tiếng Việt và dấu cách; xem `docs/audit/2026-12-22-installer-test.md`.

### PostgreSQL (LAN)
Sao lưu, kiểm tra, khôi phục và lịch tự động dùng chung màn hình với SQLite. Cần chuẩn bị:

1. Máy chạy sao lưu có `pg_dump` và `pg_restore` **cùng bản hoặc mới hơn** máy chủ. HAK tự tìm trong PATH, `Program Files\PostgreSQL\*\bin`, `%LOCALAPPDATA%\HAK\*\pgsql\bin`; nằm chỗ khác thì đặt `Hak__PostgresToolsPath`.
2. Tài khoản kết nối có quyền tạo CSDL (để dựng bản tạm khi kiểm tra): `ALTER ROLE hak_app CREATEDB;`
3. Máy chủ PostgreSQL còn trống ít nhất bằng dung lượng CSDL đang dùng, vì mỗi lần kiểm tra dựng lại toàn bộ dữ liệu vào `<tên CSDL>_verify_…` rồi xóa.
4. **Chỉ bật lịch trên một máy**, nên là máy chủ. Ảnh đính kèm được sao lưu từ thư mục `attachments` của máy đó; ảnh nằm ở máy trạm khác thì màn hình báo số tệp thiếu. Muốn đủ, đặt `Hak:AttachmentsPath` của mọi máy vào cùng một thư mục mạng.

**Khôi phục** tạo CSDL mới `<tên CSDL>_restored_<giờ>`, không ghi đè CSDL đang dùng: mọi người thoát phần mềm → đổi tên cơ sở dữ liệu ở Quản trị → Nơi lưu dữ liệu → Đổi mật khẩu, thông tin kết nối (máy khai bằng biến môi trường thì đổi `Database=` trong `ConnectionStrings__Hak`), làm ở từng máy → khởi động → kiểm tra số liệu → giữ CSDL cũ đến khi xác nhận. Các CSDL `_restored_` không tự xóa.

## 6. Nâng cấp phiên bản

1. Sao lưu (mục 5) và kiểm tra bản sao lưu.
2. LAN: **dừng phần mềm trên tất cả máy trạm** (máy cũ chạy trên lược đồ mới có thể lỗi).
3. Thay chương trình, khởi động một máy trước: migration chạy tự động, quyền mặc định mới được cấp bổ sung cho vai trò có sẵn (ghi nhật ký `role.sync_defaults`).
4. Kiểm tra đăng nhập, bảng cân đối số phát sinh, rồi mới cập nhật các máy còn lại.

## 7. Bảo mật vận hành

- Sai mật khẩu 5 lần liên tiếp **từ một máy** → máy đó bị chặn đăng nhập tài khoản này 15 phút; chủ tài khoản ở máy khác vẫn đăng nhập được (người dò mật khẩu không khóa được tài khoản của người khác). Sai tổng cộng 20 lần từ nhiều máy → khóa cả tài khoản 15 phút. Nhập sai mật khẩu hiện tại khi **đổi mật khẩu** cũng tính vào số lần sai; đến ngưỡng thì mọi phiên của tài khoản bị đóng. Quản trị đặt lại mật khẩu / mở lại tài khoản gỡ mọi khóa. Phiên đăng nhập tối đa 10 giờ.
- Ngừng dùng người dùng → mọi phiên của người đó bị đóng ngay.
- Sổ cái, sổ kho, phân bổ, khấu hao… **không sửa/xóa được** (trigger CSDL). Sai sót xử lý bằng chứng từ đảo/điều chỉnh. Tuyệt đối không sửa trực tiếp trong CSDL.
- Nhật ký kiểm toán là chuỗi băm **ký bằng khóa chủ** (HMAC): người sửa được tệp CSDL mà không có `secret.key` không viết lại được chuỗi. Bản ghi trước khi nâng cấp giữ cách băm cũ và được "neo" ở lần khởi động đầu. Xem tại **Quản trị → Nhật ký**; bản sao lưu kiểm tra lại toàn chuỗi — **cần đúng `secret.key` của máy đã ghi** (thiếu thì báo không kiểm được, không khôi phục).

### 7a. Sự cố SEC-01: bí mật trong bảng chống gửi trùng — dọn dữ liệu và cấp lại khóa trao đổi
Phiên bản trước bản sửa SEC-01 lưu vào bảng `idempotency_records` (giữ 7 ngày, **đi theo bản sao lưu**): nguyên văn phản hồi khi **cấp khóa trao đổi** (có bí mật HMAC) và băm nội dung các yêu cầu đổi / đặt lại mật khẩu, tạo người dùng, mật khẩu sao lưu.

1. **Nâng cấp** theo mục 6. Ở lần khởi động đầu, phần mềm tự xóa mọi bản ghi như vậy (chạy lại mỗi lần khởi động, không có gì để xóa thì bỏ qua); log báo `Đã xóa N bản ghi chống gửi trùng chứa bí mật; K khóa trao đổi cần cấp lại`, nhật ký kiểm toán hệ thống có `idempotency.purge_secrets`.
2. Khóa trao đổi có bí mật nằm trong các bản ghi đó được ghi nhật ký `exchange_key.exposed` và hiện **"Đang dùng — đã lộ, cần cấp lại"** ở **Lương → Khóa trao đổi dữ liệu**.
3. **Cấp lại từng khóa bị đánh dấu**: bấm **Cấp lại** → nhập mã khóa mới (khác mã cũ, ví dụ `2026-02`) và lý do. Trong một bước, khóa cũ ngừng dùng và khóa mới được cấp; bí mật mới **chỉ hiện một lần** — cấu hình ngay vào hệ thống gửi (phần mềm lương…). Từ lúc này gói ký bằng khóa cũ bị từ chối (`UNKNOWN_SOURCE`), nên hẹn trước với bên gửi. Nhật ký: `exchange_key.rotate` (không bao giờ chứa bí mật).
4. **Nên cấp lại cả khóa không bị đánh dấu** nếu được cấp trước bản sửa: bảng chỉ giữ 7 ngày nên khóa cấp sớm hơn không còn dấu vết để đánh dấu, nhưng có thể đã nằm trong **bản sao lưu** lập trong 7 ngày sau khi cấp.
5. **Bản sao lưu `.hakbk` lập trước khi nâng cấp** vẫn chứa các bản ghi cũ (đã mã hóa bằng mật khẩu sao lưu). Sau bước 3 bí mật cũ vô hiệu; vẫn giữ các tệp này như tài liệu mật và không chia sẻ mật khẩu sao lưu. Người dùng đã đổi / được đặt lại mật khẩu trong thời gian dùng bản cũ: nếu mật khẩu yếu thì nên đổi lại (bảng chỉ lưu băm SHA-256 của nội dung, đoán được mật khẩu ngắn).

## 8. Sự cố thường gặp

| Hiện tượng | Nguyên nhân / cách xử lý |
|---|---|
| API không khởi động: cổng đang dùng | Phiên bản khác đang chạy — tắt `Hak.Api.exe` cũ hoặc đổi `--urls` |
| `Hak:Provider=PostgreSQL cần chuỗi kết nối…` | Chưa đặt biến `ConnectionStrings__Hak` cho đúng tài khoản Windows |
| Không mở được PostgreSQL: máy chủ từ chối tài khoản hoặc mật khẩu | Mật khẩu PostgreSQL đã đổi: chạy `Doi ket noi PostgreSQL.cmd` trên máy đó (mục 4) |
| Dịch vụ HakErp không trả lời | Event Viewer → Windows Logs → Application, nguồn HakErp hoặc .NET Runtime (mục 4a) |
| `CONCURRENCY_CONFLICT` | Người khác vừa sửa cùng dữ liệu — tải lại rồi làm lại |
| `LEDGER_IMMUTABLE` | Cố sửa dữ liệu đã ghi sổ — dùng đảo/điều chỉnh |
| `RULE_ROLE_UNMAPPED` | Thiếu ánh xạ vai trò TK — Thiết lập → Vai trò tài khoản |
| `RULE_MISSING` | Chưa khai định khoản phiếu thu, chi, báo nợ, báo có — Thiết lập → Hạch toán tự động → Khai định khoản |
| Khôi phục sang máy khác mà trước đây mở trực tiếp | Vé mở trực tiếp gắn với tài khoản Windows của máy cũ nên không dùng được. Chạy `HAK.exe --reset-admin-password <tên>` trên máy mới rồi đăng nhập bằng mật khẩu, sau đó chọn lại cách mở ở Quản trị |
| Tài khoản bị khóa | Đăng nhập từ máy khác, chờ 15 phút, hoặc quản trị đặt lại mật khẩu |
| Quên mật khẩu quản trị duy nhất | Trên máy chạy API (cùng cấu hình CSDL), mở cửa sổ dòng lệnh: `Hak.Api.exe --reset-admin-password <tên đăng nhập>` → nhập mật khẩu mới 2 lần (không hiện ký tự). Chỉ áp dụng cho quản trị hệ thống đang hoạt động; tài khoản được mở khóa, mọi phiên bị đóng, ghi nhật ký `user.password_recover_local` (tên máy, tài khoản Windows). Vẫn nên duy trì ít nhất 2 quản trị hệ thống |

## Ngoại tệ: khoản ứng trước và đánh giá lại cuối kỳ

- **Ghi sổ hóa đơn ngoại tệ:** đối tượng còn khoản ứng trước cùng loại tiền thì phần mềm hỏi khoản nào thuộc hóa đơn này. Phần đã ứng ghi theo tỷ giá ngày ứng, phần còn lại theo tỷ giá hóa đơn. Khoản không liên quan thì xóa số.
- **Đánh giá lại cuối kỳ:** khoản ứng trước, khách trả trước mặc định giữ nguyên. Chỉ chọn đánh giá lại khi chắc chắn phải hoàn bằng tiền, và ghi căn cứ.
- Năm theo Thông tư 99 cần khai vai trò `FX_UNREALIZED_GAIN` (515), `FX_UNREALIZED_LOSS` (635); lệnh sản xuất cần `PROD_MATERIAL_DIRECT` (621). Năm theo Thông tư 133 vẫn dùng 413 và 154.

## Các mẫu chứng từ chỉ ghi nhận số liệu

Mười hai mẫu Phụ lục I (thưởng, làm thêm giờ, thuê ngoài, giao khoán, kiểm kê ngoại tệ, vàng tiền tệ, bảng kê mua hàng, vật tư còn lại, đánh giá lại TSCĐ, hàng đại lý, thẻ quầy hàng) có màn riêng ở phân hệ tương ứng; tìm nhanh bằng Ctrl+K rồi gõ tên hoặc số hiệu mẫu.

1. Chọn mẫu, bấm **Lập mới**, gõ số liệu hoặc bấm **Nhập từ Excel** (bấm **Tải tệp mẫu** để có đúng tên cột).
2. **Lưu nháp** để làm tiếp sau, **Lưu và chốt** khi đã đúng. Chốt rồi thì không sửa được; ghi sai thì **Hủy** kèm lý do và lập bản mới.
3. **In** hoặc **Xuất Excel** ở từng dòng. Bản nháp và bản đã hủy có dấu báo trên bản in.
4. Riêng biên bản đánh giá lại TSCĐ: chốt xong thì chọn lý do, xem trước rồi **Lập chứng từ nháp**; thẻ tài sản đổi giá trị khi chứng từ được duyệt và ghi sổ. Lần đầu cần khai ba vai trò tài khoản ở Thiết lập (412, 711, 811). Làm sai thì bấm **Hủy hạch toán** trên dòng của biên bản.
5. Hàng đại lý, ký gửi: khai ba vai trò tài khoản (157, 641, 511). Gửi hàng bằng phiếu xuất kho, đối tượng là đại lý, đối ứng 157. Cuối kỳ chốt bảng 01-BH rồi bấm **Hạch toán** để lập từng bản nháp: doanh thu, giá vốn, hoa hồng (bên giao); tiền phải trả bên giao, hoa hồng được hưởng (bên nhận). Nút **Hàng đang gửi đại lý** cho biết đại lý nào còn giữ bao nhiêu hàng.

Phần chi tiết của bảng lương 01-LĐTL (hệ số, công, sản phẩm, phụ cấp, tạm ứng kỳ I) nhập ở **Tiền lương → Lương**, nút **Chi tiết 01-LĐTL** của từng bảng lương. Người lập mẫu lương cần cả quyền nhập dữ liệu và quyền xem thông tin nhạy cảm.

Các màn này không lập bút toán.

## Giao diện trên từng máy

Nút **Giao diện** ở cuối thanh bên (và góc phải màn đăng nhập) mở hộp chọn: ba kiểu kính mờ (Kính Sương, Kính Lục, Kính Đêm) với ba ảnh nền, tám bảng màu phẳng, và chế độ sáng, tối hoặc theo máy.

- Đổi là áp dụng và lưu ngay trong trình duyệt của máy đó; không cần quyền, không ảnh hưởng máy khác hay dữ liệu.
- Ảnh nền nằm sẵn trong phần mềm, không tải từ mạng. Bản in luôn nền trắng chữ đen.
- Máy yếu cuộn không mượt ở kiểu kính: chọn một bảng màu phẳng, hoặc tắt hiệu ứng trong suốt của Windows (Cài đặt → Cá nhân hóa → Màu → Hiệu ứng trong suốt), khi đó kiểu kính tự dùng nền đặc.

## Ảnh đính kèm và điện thoại
- Ảnh sự cố / nghiệm thu nằm ở thư mục `attachments` cạnh tệp cơ sở dữ liệu (đổi bằng cấu hình `Hak:AttachmentsPath`). Bản sao lưu mã hóa gồm cả thư mục này trên máy chạy sao lưu (mỗi tệp có mã SHA-256 trong cơ sở dữ liệu để kiểm tra).
- Tệp vừa gửi nằm ở `attachments/_staging` cho tới khi dòng trong cơ sở dữ liệu ghi xong, rồi mới chuyển sang thư mục của công ty. Máy tắt giữa chừng thì phần mềm tự hoàn tất khi mở tệp hoặc ở lượt dọn. Lượt dọn chạy 5 phút sau khi khởi động và mỗi 24 giờ (`Hak:Attachments:CleanupHours`, 0 = tắt): xóa tệp gửi dở quá 24 giờ, còn tệp không có trong cơ sở dữ liệu thì chuyển sang `attachments/_orphans` chứ không xóa. Mở nhầm cơ sở dữ liệu cũ rồi mở lại bản đúng thì tệp ở `_orphans` tự về chỗ cũ khi được đọc. Bản sao lưu không gồm hai thư mục này.
- **Bảo mật mạng LAN:** truy cập bằng HTTP thuần qua Wi-Fi/LAN thì mật khẩu và token đi dạng rõ. API ghi cảnh báo khi khởi động nếu nghe HTTP trên địa chỉ không phải loopback; đặt `Hak:RequireTlsForLan=true` (Production) để từ chối khởi động trong trường hợp đó và chạy sau proxy có chứng chỉ TLS (hoặc cấu hình Kestrel HTTPS). Chưa tự sinh chứng chỉ trong bộ cài.
- **Cách nên dùng: Quản trị → Truy cập từ xa.** Phần mềm tự mở HTTPS, không cần proxy.
  1. Từng người bật mã xác thực (nút **Mã xác thực của tôi** ở chân thanh bên), rồi quản trị đánh dấu "Bắt buộc với mọi người dùng".
  2. Có tên miền thì trỏ bản ghi A về IP tĩnh; không có tên miền thì dùng thẳng IP tĩnh.
  3. Trên router chuyển cổng 80 và 443 vào máy chạy phần mềm, đặt địa chỉ máy đó cố định trong mạng. Không chuyển cổng PostgreSQL hay Remote Desktop.
  4. Mở tường lửa Windows cho hai cổng đó; màn hình có sẵn câu lệnh.
  5. Chọn Internet, nhập địa chỉ, bấm Kiểm tra rồi Lưu. Phần mềm tắt; mở lại thì chứng chỉ được cấp trong khoảng một phút.
  - Let's Encrypt luôn kiểm tra qua cổng 80, nên phải giữ cổng này mở để tự gia hạn. Nhà mạng chặn cổng 80 thì dùng chứng chỉ tự mua.
  - Không vào lại được sau khi đổi: đóng phần mềm, xóa tệp `remote-access.json` trong thư mục dữ liệu, mở lại thì chỉ mở trên máy này.
  - Quản trị mất cả điện thoại lẫn mã dự phòng: chạy "Khoi phuc mat khau quan tri" tại máy; mã xác thực được gỡ cùng lúc.
- **Đặt sau reverse proxy (nginx, Caddy, IIS…) trong mạng LAN:** mặc định ERP không đọc tiêu đề `X-Forwarded-*` nào, vì máy nào cũng tự ghi được các tiêu đề này. Muốn nhật ký và giới hạn sai mật khẩu tính theo từng máy khách, và để ERP biết người dùng đang vào bằng HTTPS, phải khai đúng địa chỉ của proxy:
  - `Hak__ReverseProxy__KnownProxies` = địa chỉ IP mà ERP thấy proxy kết nối tới, nhiều địa chỉ cách nhau bằng dấu chấm phẩy. Proxy chạy cùng máy với ERP thì ghi `127.0.0.1;::1`.
  - `Hak__ReverseProxy__KnownNetworks` = dải địa chỉ (ví dụ `192.168.1.0/28`), chỉ dùng khi proxy không có địa chỉ cố định. Không khai cả dải máy trạm, vì khi đó máy trạm tự giả được địa chỉ.
  - `Hak__ReverseProxy__ForwardLimit` = số lớp proxy nối tiếp, mặc định 1.
  - `AllowedHosts` = tên hoặc địa chỉ người dùng gõ trên trình duyệt (ví dụ `erp.noibo;localhost`). Proxy phải giữ nguyên tiêu đề `Host`, và gửi `X-Forwarded-For`, `X-Forwarded-Proto`.
  - Nên cho ERP chỉ nghe ở `127.0.0.1` khi proxy nằm cùng máy, hoặc chặn tường lửa để chỉ proxy vào được cổng của ERP.
  - Khai sai địa chỉ thì ERP dừng khi khởi động và nêu tên cấu hình sai. Đã khai proxy thì chế độ mở trực tiếp (không cần mật khẩu) bị tắt.
  - Ví dụ nginx: `location / { proxy_pass http://127.0.0.1:5080; proxy_set_header Host $host; proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for; proxy_set_header X-Forwarded-Proto $scheme; client_max_body_size 20m; }`
- Điện thoại truy cập bằng địa chỉ IP của máy chủ trong mạng Wi-Fi nội bộ (ví dụ `http://192.168.1.10:5080`); mở cổng đó trên tường lửa Windows cho mạng riêng. Quét QR bằng ứng dụng Camera của điện thoại. Quét ngay trong trang và cài ứng dụng offline cần HTTPS (đặt sau một proxy có chứng chỉ).
