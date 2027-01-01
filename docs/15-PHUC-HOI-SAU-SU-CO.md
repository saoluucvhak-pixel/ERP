# 15 — Phục hồi sau sự cố (mất máy, hỏng ổ, dữ liệu sai) — 01/01/2027

Tài liệu cho người quản trị hệ thống. Đọc cùng mục 5 của `08-VAN-HANH.md`. Quy trình này không tự đổi CSDL đang chạy: mọi bước phục hồi đều ra vùng riêng; chuyển sang dùng bản phục hồi là việc người quản trị làm sau khi đã đối chiếu.

## 0. Chuẩn bị từ trước (làm ngay khi đưa vào dùng)

Lập và cất riêng một **phiếu hồ sơ hệ thống** (giấy hoặc kho mật khẩu của công ty, không gửi qua ticket, email, tin nhắn):

| Mục | Ghi gì |
|---|---|
| Phiên bản HAK | Số phiên bản ở Quản trị (hoặc tên bộ cài) |
| Chế độ lưu | SQLite (một máy) hoặc PostgreSQL (LAN), phiên bản PostgreSQL |
| Vị trí CSDL | `Hak:DatabasePath` hoặc tên CSDL PostgreSQL, máy chủ |
| Kho ảnh, tệp đính kèm | Đường dẫn thật đang dùng (Quản trị → Sao lưu → *Nơi đang lưu dữ liệu*), có khai `Hak:AttachmentsPath` không |
| Thư mục sao lưu, nơi chép | `Hak:BackupPath`, thư mục chép thêm, ổ nào, ai giữ ổ |
| Lịch sao lưu | Giờ, số ngày giữ, máy nào chạy lịch |
| **Mật khẩu gói `.hakbk`** | Người giữ, nơi cất. Dùng để mở gói sao lưu |
| **Khóa chủ `secret.key`** | Người giữ, nơi cất bản chép. Dùng cho chuỗi nhật ký có khóa và bí mật ứng dụng (khóa trao đổi, mật khẩu kết nối đã lưu) |

Hai thứ cuối **khác nhau và cất riêng**: mất mật khẩu gói thì không mở được bản sao lưu; mất khóa chủ thì vẫn mở được sổ nhưng phải cấp lại các bí mật ứng dụng (Lương → Khóa trao đổi, mật khẩu kết nối, tích hợp).

Giữ nguyên tắc 3-2-1: 3 bản, 2 loại nơi lưu, 1 bản ngoài văn phòng. Ghim (Quản trị → Sao lưu → *Ghim*) bản trước khóa sổ và trước nâng cấp; giữ thêm một bản chép ở nơi có phiên bản hoặc chống ghi đè. Mỗi máy, mỗi bộ dữ liệu một thư mục sao lưu riêng; không để thư mục sao lưu trong kho ảnh. Nhiều máy dùng chung CSDL thì xác nhận máy chạy lịch đọc được toàn bộ kho ảnh dùng chung (cảnh báo "tệp thiếu" nghĩa là chưa).

**Diễn tập hằng tháng và trước nâng cấp lớn** (mục 6). Ghi thời gian phục hồi thực tế (RTO) và khoảng dữ liệu có thể mất (RPO: với lịch mỗi ngày là gần một ngày phát sinh, lâu hơn nếu bản gần nhất lỗi).

## 1. Khi có sự cố: dừng và giữ nguyên hiện trạng

1. Báo mọi người ngừng nhập. Tắt tác vụ nền gửi ra ngoài (hóa đơn điện tử, ngân hàng, email, đồng bộ) nếu có thể.
2. **Không** xóa, chép đè, sửa tay tệp `hak.db`, `-wal`, `-shm`, thư mục ảnh, thư mục sao lưu. Với SQLite đang mở, không chép riêng tệp `.db`; dùng *Sao lưu ngay* nếu phần mềm còn chạy để giữ hiện trạng.
3. Ghi lại: giờ phát hiện, hiện tượng, chứng từ cuối cùng còn thấy.

## 2. Chọn bản để phục hồi

- Quản trị → Sao lưu: chọn bản theo mốc chứng từ cần cứu, ưu tiên bản có tình trạng **Đạt đủ** và đã chép ra ngoài đã kiểm.
- Máy gốc mất: trên máy mới cài cùng phiên bản HAK (mục 3), khai thư mục chép thêm trỏ tới ổ ngoài, vào *Lấy gói từ bản chép ngoài* → *Lấy về*. Gói được chép về thư mục sao lưu, không ghi đè bản cùng tên khác nội dung.
- Sau sự cố ổ phụ: kiểm tra bản lấy từ ổ phụ trên máy cách ly trước khi tin.

## 3. Phục hồi sang máy sạch (đường dẫn tùy chỉnh)

1. Cài HAK cùng phiên bản hoặc mới hơn, cùng chế độ lưu. PostgreSQL: cài PostgreSQL và bộ công cụ `pg_dump`, `pg_restore` cùng hoặc mới hơn máy chủ; tài khoản cần quyền `CREATEDB`.
2. Đặt thư mục dữ liệu (`Hak__DataRoot` hoặc từng đường dẫn `Hak:DatabasePath`, `Hak:AttachmentsPath`, `Hak:BackupPath`, `Hak:SecretKeyFile`). Chép `secret.key` cũ vào đúng `Hak:SecretKeyFile` **trước** khi mở phần mềm.
3. Mở phần mềm ở **môi trường thử** (không phải Production) để phục hồi lần đầu, tách khỏi kết nối phát hành hóa đơn, ngân hàng, email.
4. Quản trị → Sao lưu → chọn bản → **Chuẩn bị phục hồi**: phần mềm kiểm chế độ lưu của gói, công cụ PostgreSQL, khóa chủ, chỗ trống (gói giải mã, dữ liệu giải ra, bản phục hồi). Có dòng đỏ thì xử lý trước.
5. **Kiểm tra rồi phục hồi**: phần mềm giải ra vùng riêng `restored-<giờ>-<tên>.db` (PostgreSQL: CSDL `<tên>_restored_<giờ>`) và `restored-…-attachments`, chỉ gồm tệp khớp sổ. Không trộn tệp cũ.
6. **Phục hồi dở** (CSDL đã ra, ảnh chưa chuyển được, ví dụ ổ đầy, thư mục đích bị chiếm): màn hình báo *Phục hồi dở*; khắc phục nơi đích rồi bấm **Tiếp tục**, hoặc **Quay lui** để xóa đúng các tệp, thư mục, CSDL do lần phục hồi đó tạo. Dữ liệu đang chạy và bản `.hakbk` không bị đụng.
7. Hồ sơ đính kèm chưa đủ mà cần sổ ngay: **Chỉ cứu riêng CSDL** (nhập lý do, có nhật ký). Bản cứu nằm ở `rescue-*`, không đưa vào sử dụng khi chưa bổ sung hồ sơ. Không có cách bỏ qua lỗi toàn vẹn CSDL.

## 4. Đối chiếu trước khi chuyển (bắt buộc)

So với báo cáo chốt độc lập (bản in, tệp Excel đã gửi thuế, ngân hàng), **từng công ty, từng kỳ**:

- Số dư đầu kỳ, tổng phát sinh Nợ/Có, chứng từ cuối cùng; số kỳ đã khóa.
- Sổ cái khớp sổ chi tiết công nợ 131/331 theo đối tượng.
- Tồn kho số lượng và giá trị; nguyên giá, hao mòn 211/214.
- Chuỗi nhật ký: màn kết quả kiểm tra đã báo nguyên vẹn cho từng công ty.
- Tệp đính kèm: màn kết quả báo số tệp khớp từng công ty; mở mẫu hóa đơn, hợp đồng, phiếu sửa chữa tài sản qua màn nghiệp vụ trên bản phục hồi.

Thiếu, sai hoặc chưa xác minh thì **dừng chuyển**. Lập danh sách chứng từ phát sinh sau mốc sao lưu cần nhập bù, kiểm trùng khi nhập.

## 5. Chuyển sang bản phục hồi và quay lui

1. Sau phê duyệt, khóa ghi: mọi người thoát phần mềm trên **mọi máy**.
2. SQLite: dừng phần mềm, đặt `Hak:DatabasePath` tới tệp `restored-…db`, `Hak:AttachmentsPath` tới thư mục `restored-…-attachments` (hoặc chép thư mục này thành kho ảnh mới, không chép trộn vào kho cũ). PostgreSQL: ở từng máy vào Nơi lưu dữ liệu, nhập tên CSDL `_restored_`; đổi cùng lúc kho ảnh dùng chung.
3. Mở ở chế độ chỉ đọc (chưa cho nhập), kiểm tra số liệu như mục 4, rồi mới mở ghi.
4. Kiểm lại lịch sao lưu, nơi chép, chạy một vòng *Chạy thử ngay* và *Kiểm tra*.
5. **Quay lui** khi có lỗi: đặt lại cặp CSDL và kho ảnh ban đầu trên mọi máy (chưa xóa gì nên còn nguyên). Nếu đã ghi mới trên bản phục hồi, đối chiếu phát sinh đó trước khi quay lui để nhập bù ở bản gốc.
6. Giữ bản gốc và bản phục hồi ít nhất tới khi đã khóa sổ kỳ kế tiếp.

## 6. Diễn tập

Mỗi tháng: chọn một bản lịch, làm mục 2 đến 4 trên máy thử với đường dẫn tùy chỉnh, không chuyển. Lần phục hồi đạt đủ được ghi là *diễn tập phục hồi gần nhất* ở Quản trị → Sao lưu. Ghi lại: thời gian từ lúc bắt đầu đến khi đối chiếu xong (RTO), giờ tạo của bản so với thời điểm diễn tập (RPO), các lỗi gặp và cách xử lý. Xác nhận hệ thống gốc nguyên vẹn sau diễn tập (số chứng từ, số dư không đổi).

## 7. Giới hạn hiện có

- Quyền: mọi thao tác sao lưu, kiểm tra, phục hồi, cứu, ghim, lấy gói, tiếp tục, quay lui chỉ dành cho quản trị hệ thống, kiểm ở máy chủ. Mô hình quyền hiện chưa tách quyền cứu dữ liệu với quyền đưa vào sử dụng; phần mềm cũng không tự đưa bản phục hồi vào sử dụng.
- Chưa có phục hồi theo thời điểm (PITR) cho PostgreSQL; cần tần suất cao hơn mỗi ngày thì tăng lịch và đánh giá riêng.
- Chỗ trống trên máy chủ PostgreSQL không đo được từ máy chạy ERP.
