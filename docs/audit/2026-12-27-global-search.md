# Ô tìm chức năng (Ctrl+K) — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION`. Chỉ đổi giao diện: không migration, không đổi API, quyền, định khoản. Nền: `main` tại `9f7968a` (gồm `43a21de` và PR 143, 144, 145), sau đó hòa PR 147.

## 1. Cách dùng

- **Mở:** bấm "Tìm chức năng" ở đầu thanh bên, hoặc `Ctrl+K` (`Cmd+K` trên máy Mac), hoặc `/` khi con trỏ không ở ô nhập.
- **Gõ:** có dấu hay không dấu đều được; nhận chữ viết tắt như `pt`, `pc`, `nkc`, `cdps`, `b01`, `kqkd`, `lctt`, `4212`, `gtgt`.
- **Chọn:** mũi tên lên, xuống rồi `Enter`, hoặc bấm chuột. `Esc` hoặc `Ctrl+K` lần nữa để đóng.
- **Ô trống:** hiện 6 mục mở gần nhất ở công ty đang làm, rồi toàn bộ mục theo bốn nhóm Nhập liệu, Báo cáo, Danh mục, Thiết lập.
- **Đang nhập dở:** hỏi trước khi rời màn. Bấm ở lại thì hộp tìm đóng, nội dung đang nhập giữ nguyên.

## 2. Phần kỹ thuật

| Tệp (`web/src/`) | Việc |
|---|---|
| `searchcatalog.ts` | Chỉ mục, lọc quyền, xếp hạng, danh sách gần đây |
| `GlobalSearch.tsx` | Nút và phím mở; nằm trong gói tải lần đầu |
| `GlobalSearchModal.tsx` | Hộp tìm kiếm; gói riêng, tải sau 1,5 giây hoặc khi mở |
| `reportpick.ts` | Chọn đúng bản mẫu B01, B02, B03, B09 của công ty |
| `sections.ts` | Cuộn tới khối `data-section` trong màn dài |

- **Đi tới đích:** `navStore.go` trả về có chuyển màn hay không và nhận `reopen` để mở lại màn đang đứng. `NavIntent` thêm `section`, `create`, `reportForm`. Các màn nhiều tab trước đây không nhận tab từ ngoài nay nhận qua `intentTab`.
- **Mẫu báo cáo của công ty:** đọc `/report-definitions` khi mở hộp. Không tải được thì còn các mục B01, B02, B03, B09 chung. Công ty chưa nạp mẫu thì màn báo rõ cần nạp ở đâu; có nhiều mẫu cùng họ thì để người dùng chọn.
- **Quyền:** Nhập liệu cần quyền lập, mục khác cần quyền mở màn; lương và TNCN cần thêm `sensitive.view`; sao lưu, người dùng chỉ quản trị hệ thống thấy. Đây là lọc hiển thị, máy chủ vẫn quyết định.

## 3. Điểm cần biết

- Khi đang có hộp thoại khác, `Ctrl+K` chỉ chặn phím của trình duyệt, không mở hộp tìm đè lên.
- Hóa đơn điều chỉnh, quyết toán tạm ứng, báo công, nhập thành phẩm, ghi giảm tài sản phải bắt đầu từ một chứng từ có sẵn. Ô tìm đưa tới danh sách và ghi rõ cần bấm nút nào.
- 01/GTGT, 03/TNDN, 05/TNCN cùng mở màn Hồ sơ khai thuế; người dùng chọn loại tờ khai tại đó.
- Tìm "4212" khi không có số cần chuyển: màn Kỳ kế toán nay ghi lý do thay vì không hiện gì.
- Sửa kèm một lỗi cũ: đang nhập dở ở đơn bán mà mở đơn mua bằng lối tắt có nội dung chỉ định thì trước đây không hỏi.

## 4. Kiểm tra

| Phép kiểm tra | Kết quả |
|---|---|
| `npm test` | 320/320 đạt (trước đợt này 306) |
| `npm run lint` | 0 lỗi, 0 cảnh báo |
| `npm run build` | Đạt. Gói lớn nhất 217,9 kB, dưới ngưỡng 500 kB |
| Gói `index` | 102,9 kB lên 106,3 kB (nén: 32,2 kB lên 33,3 kB) |
| Gói hộp tìm kiếm, tải riêng | 30,0 kB (nén 10,1 kB) |
| Sau khi hòa `main` có PR 147 (Sổ Cái, Bảng dữ liệu) | 332/332 `npm test`, 166/166 E2E, `index` 111,8 kB |
| E2E, chia ba phần chạy song song | 162/162 đạt |

`globalsearch.test.ts` đối chiếu chỉ mục với `QUICK_GROUPS`, `MODULES` (màn, báo cáo), mã quyền ở máy chủ và mọi `data-section`. Thêm màn hay báo cáo mà quên khai thì test báo tên mục còn thiếu. `v150.e2e.mjs` mở từng mục mà kế toán trưởng thấy và kiểm tra có đúng khối, không lỗi trang.

Kiểm tra trên trình duyệt phát hiện hai lỗi, đã sửa: tìm "4212" khi không có số cần chuyển thì không thấy gì; tìm B02 khi chưa nạp mẫu thì màn hiện lại báo cáo B01 xem lần trước.

Chưa làm: chưa chạy lại test máy chủ vì không sửa mã máy chủ; chưa thử trên dữ liệu thật; chưa có người dùng thật gõ thử để bổ sung từ khóa.
