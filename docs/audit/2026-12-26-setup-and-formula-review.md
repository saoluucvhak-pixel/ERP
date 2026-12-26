# Thiết lập công ty và soạn công thức báo cáo — 26/12/2026

Mục tiêu: kế toán trưởng thiết lập ban đầu và rà công thức ít sai sót hơn. Không migration, không quyền mới, không đổi định khoản, khóa kỳ hay phân quyền.

## Đã làm

**Soạn mẫu báo cáo**
- Nút **Kiểm tra công thức** ngay trong màn soạn. Máy chủ xét đúng nội dung sẽ lưu, báo mọi dòng và quy tắc sai cùng lúc; lỗi hiện dưới đúng ô công thức. Không ghi gì vào cơ sở dữ liệu.
- Chọn thêm một kỳ (từng tháng hoặc cả năm tài chính) để xem giá trị tính ra, lỗi đối ứng và quy tắc không khớp. Kết quả mất ngay khi sửa mẫu hoặc đổi kỳ.
- Trợ giúp có thêm `YTD(…)`, `VT_D`, `VT_C` và giải nghĩa mọi nhãn mà bộ mẫu TT99, TT133 đang dùng.
- Rời màn hoặc bấm Hủy khi đang soạn dở thì hỏi trước. Dòng chỉ có công thức, chưa có mã và tên, nay được gửi đi và báo lỗi; trước đây bị bỏ lặng lẽ khi lưu.

**Bộ quy tắc kết chuyển**
- **Nhân bản** mọi bộ, kể cả bộ đang hiệu lực: điền sẵn các bước vào biểu mẫu, lưu thành phiên bản nháp mới. Tài khoản đích không còn dùng được thì để trống và nêu tên.
- **Sửa**, **Xóa** chỉ với bản nháp. Bộ đang hiệu lực hoặc đã thay thế bị chặn cả ở dịch vụ lẫn tầng ghi dữ liệu.
- Sửa, xóa, kích hoạt đều gửi dấu của bản đang xem. Người khác vừa sửa thì máy chủ từ chối, phải tải lại. Nhật ký ghi nội dung trước và sau.

**Thiết lập**
- Tab **Thiết lập ban đầu**: tám việc theo thứ tự, mỗi việc ghi Đã xong hoặc Chưa xong, còn thiếu gì, và nút đi tới chỗ xử lý. Kỳ kê khai GTGT chọn ngay tại dòng. Tình trạng do máy chủ xét từ dữ liệu, không có ô tự đánh dấu.
- Hệ thống tài khoản có hai bộ lọc **Có xét nhãn BC**, **Chưa gắn nhãn BC**. Danh sách nhãn cần xét đọc từ chính công thức của mẫu, nên mẫu đổi thì danh sách đổi theo.

**Quy tắc hạch toán mẫu** (Thiết lập → Hạch toán tự động, mục thu gọn ngay dưới phần khai định khoản thu, chi): xem bút toán của từng nghiệp vụ thu, chi và chạy bộ tình huống mẫu, thấy từng tình huống đạt hay không. Chỉ xem và thử, không có màn tạo quy tắc.

## API

| API | Quyền |
|---|---|
| `POST /api/report-definitions/try` | `catalog.manage`; có chọn kỳ thì thêm `report.view` |
| `PUT /api/closing/rule-sets/{id}`, `POST …/{id}/discard` | `config.manage` |
| `POST /api/closing/rule-sets/{id}/activate` | như cũ, nhận thêm dấu bản đang xem |
| `GET /api/settings/setup-checklist` | `voucher.view` |
| `GET /api/report-library/account-tags` | `voucher.view` hoặc `report.view` |

## Giới hạn

- Vai trò Kế toán trưởng mặc định không có `config.manage`, nên không sửa, xóa, kích hoạt bộ kết chuyển, không đổi kỳ kê khai và không chạy được bộ test quy tắc, trừ khi được cấp thêm. Màn hình khóa nút và ghi lý do. Quyền giữ nguyên theo yêu cầu.
- Chặn sửa bộ kết chuyển đã kích hoạt nằm ở phần mềm, không phải trigger của cơ sở dữ liệu, vì trigger mới cần migration.
- "Chưa gắn nhãn" là danh sách để rà, không phải lỗi: khoản ngắn hạn, khoản thuộc hoạt động kinh doanh thường để trống. Tài khoản tiền không đưa vào danh sách chưa gắn.
- Việc "Kho", "Số dư đầu kỳ" sẽ hiện Chưa xong ở công ty không có kho hoặc mới thành lập; danh sách không chặn thao tác nào.
- Chưa thử trên dữ liệu thật của công ty: `AWAITING_REAL_DATA_VALIDATION`.

## Kiểm thử

| Bộ | Kết quả |
|---|---|
| Domain | 174/174 |
| Tích hợp, SQLite | 875/875 (10 ca mới ở `SetupReviewTests`) |
| Tích hợp, PostgreSQL 16 | 875/875 |
| Frontend `npm test` | 271/271 (8 ca mới ở `setupreview.test.ts`) |
| `npm run lint` | 0 lỗi, 0 cảnh báo |
| `npm run build` | đạt, gói lớn nhất 218 kB, gói chính 95 kB |
| E2E | 140 ca: 139 đạt ở lần chạy đủ bộ, 1 ca hỏng (xem dưới) |

Bảng trên chạy trên nền main `2cd4ec9`. Sau đó hòa với main `43a21de` (khai định khoản thu, chi) và chạy lại: SQLite 881/881, PostgreSQL 16 881/881, frontend 284/284, lint 0; toàn bộ E2E đạt ở kiểm tra tự động trên GitHub.

Ca E2E hỏng (nay là `v146`, bộ kết chuyển) là lỗi thật của màn: lời "Đã kích hoạt" hiện trước khi bảng tải lại, nên trong chốc lát bộ đã kích hoạt vẫn còn nút Sửa, Xóa. Đã đổi thứ tự (tải lại rồi mới báo). Sau khi sửa chạy lại ca này bốn lần, `v137` và `widths` một lần, đều đạt; không chạy lại toàn bộ E2E vì chỉ đổi thứ tự hai lệnh ở màn này.

Ca E2E của phần này là `v146.e2e.mjs`; `v144` trên `main` là bộ ca sổ kế toán.

## Bổ sung 27/12/2026: tách Danh mục và Hệ thống

Mục "Danh mục, hệ thống" trên thanh bên tách thành hai phân hệ.

| Phân hệ | Các tab |
|---|---|
| Danh mục | Hệ thống tài khoản; Danh mục đối tượng; Kho, vật tư; Tài khoản ngân hàng; Nhóm danh mục; Nhập từ Excel/CSV |
| Hệ thống | Thiết lập (tám tab còn lại, mở sẵn Thiết lập ban đầu); Quản trị |

Nội dung từng màn, API và quyền giữ nguyên. Các nút, lối tắt và câu hướng dẫn trỏ tới chỗ cũ đã sửa theo. Màn "Việc cần làm" cũng chia hai nhóm.

Ca E2E lọc nhãn lộ một lỗi có sẵn: thông báo đã lưu hiện trước khi bảng tải lại, nên bảng còn số cũ trong chốc lát. Đã sửa ở màn tài khoản và màn kho, vật tư.
