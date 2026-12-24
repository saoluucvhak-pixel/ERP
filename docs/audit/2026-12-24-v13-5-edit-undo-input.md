# Phần thêm của prompt V13.5: sửa sai, nhập nhanh, lọc, số mẫu (24/12/2026)

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Chỉ thử bằng dữ liệu giả. Không migration, không đổi định khoản, công thức hay quyền của vai trò.

## 1. Sửa sai theo trạng thái

| Chứng từ | Nháp | Đã gửi hoặc đã xác nhận | Đã ghi sổ |
|---|---|---|---|
| Chứng từ kế toán | Sửa, Sao chép, Hủy | Chờ duyệt: người lập bấm **Thu hồi**; người duyệt bấm Trả lại. Đã duyệt: nhờ người duyệt trả lại | Đảo hoặc chứng từ điều chỉnh |
| Đơn mua, đơn bán | Sửa, Nhân bản, Hủy | **Thu hồi để sửa**; đơn đã đóng thì **Mở lại để sửa**. Không giảm dưới lượng đã giao | Không ghi sổ |
| Phiếu nhập, xuất, chuyển kho | Sửa, Nhân bản, Hủy | Không có bước chờ duyệt | Đảo, đúng thứ tự phụ thuộc |
| Hóa đơn mua, bán | Sửa, Hủy. Nhân bản chỉ khi không gắn phiếu nguồn | Đang phát hành hoặc chưa rõ kết quả: chặn, phải đối soát | Điều chỉnh, thay thế, trả hàng, đảo |
| Vật tư, kho | Đổi tên | | Đã có phát sinh: **Ngừng dùng**, **Dùng lại**; mã và lịch sử giữ nguyên |

- Sửa giữ nguyên ID và số chứng từ, gửi kèm phiên bản đã xem. Người khác lưu trước thì báo xung đột, không ghi đè.
- Người sửa nháp trở thành người lập, nên không tự duyệt được bản mình vừa sửa khi công ty bật tách người lập và duyệt.
- Lượng giữ chỗ tính theo số mới, không cộng thêm lên số cũ.
- Bản nhân bản luôn là nháp mới, không mang số hóa đơn, chữ ký, liên kết hay phân bổ.
- Không có nút xóa vật lý và không có thùng rác. Nháp đã hủy không khôi phục được; dùng Sao chép hoặc lập lại.

**Khi ghi nhầm:** xem trạng thái ở dòng chứng từ, rồi làm theo cột tương ứng. Muốn tra chứng từ đã tạo, gõ số hoặc vài từ của diễn giải ở ô tìm, không cần dấu.

## 2. Lệnh hàng loạt ở màn Chứng từ

Trước khi Gửi duyệt, Duyệt, Ghi sổ nhiều chứng từ, phần mềm hiện số đã chọn, số sẽ làm, tổng tiền, khoảng ngày và số bị loại theo trạng thái. Từng chứng từ xử lý riêng, có bảng kết quả. Có nút **Chọn cả N kết quả lọc**, sau đó bỏ dấu từng chứng từ. Đổi bộ lọc thì lựa chọn cũ bị bỏ.

## 3. Nhập nhanh

| Phím | Việc | Màn |
|---|---|---|
| Enter, Shift+Enter | Ô kế tiếp, ô trước. Không gửi, không ghi sổ | Chứng từ, thu chi, đơn hàng, phiếu kho, hóa đơn |
| Ctrl+S | Lưu nháp | Chứng từ |
| Insert | Thêm dòng | Chứng từ |
| Esc | Đóng, hỏi lại nếu chưa lưu | Chứng từ |

- **Lưu và thêm mới** ở chứng từ: giữ loại và ngày, phần còn lại trống.
- **Dán từ Excel** ở chứng từ, đơn hàng, phiếu kho: xem trước, chỉ rõ ô sai, chỉ thêm khi mọi dòng đúng, hoàn tác được. Không nhận công thức.
- **Nhắc nghi trùng** khi lưu chứng từ kế toán: cùng tài khoản, đối tượng, số tiền, ngày cách nhau tối đa 3 ngày. Vẫn lưu được.

## 4. Bộ lọc

- Khoảng ngày: hôm nay, tuần này, tháng này, tháng trước, quý này, quý trước, năm nay, năm trước, niên độ này (khi lệch năm dương lịch), cùng kỳ năm trước.
- Lưu bộ lọc theo tên, riêng từng người, công ty và màn, trên máy đang dùng. Khoảng ngày chọn bằng nút nhanh tự đi theo ngày mở.
- Tìm chứng từ không phân biệt dấu, nhiều từ, trên toàn bộ kết quả.
- Tuổi nợ tách **chưa có hạn**, chưa đến hạn, **đến hạn hôm nay**, 1–30, 31–60, 61–90, trên 90 ngày. Trước đây khoản không có hạn bị tính quá hạn từ ngày ghi sổ, nên số quá hạn có thể giảm so với báo cáo cũ.

## 5. Số mẫu

Số kỳ vọng tính tay theo bảng của prompt.

| Ca | Kết quả |
|---|---|
| SO01 | Tổng giữ đủ 100. Phần lệch thuộc dòng có tỷ lệ lớn nhất, bằng nhau thì dòng đầu, không phải dòng cuối như giả định của prompt |
| SO02 | Phần mềm ra 333, 334, 333 vì làm tròn số lũy kế; prompt giả định 333, 333, 334. Hết kỳ đều đủ 1.000. Giữ cách đang dùng |
| SO03–SO06 | Khớp |
| Bảng giá xuất kho mục 21.2 | FIFO 1.320 và 1.280, di động 1.500 và 1.100, cả kỳ 1.560 và 1.040: khớp ở sổ kho và sổ cái. Đích danh: phần mềm chưa hỗ trợ |
| CP01, CP02 | Chưa có chức năng phân bổ chi phí mua. Xem mục 7 |
| CP03, CP04 | Khớp: 720, 300, 420 rồi 840, 350, 490; chạy lại không cộng hai lần |
| CP05 | Dùng các test trả hàng có sẵn, không thêm ca mới |
| CK24 | Đã có ở đợt V13.3 (F01-DNN chỉ bắt buộc khi gửi cơ quan thuế) |
| CK25 | Khớp: tại 31/03 còn 7, nay còn lập được 5 |
| CK26–CK28 | Từng phần đã có test riêng (nguồn, dấu vết xem trước, quay về đúng màn). Chưa chạy trọn chuỗi như mô tả |

## 6. Ma trận UX

| Mã | Tình trạng |
|---|---|
| UX01, UX05, UX06, UX07, UX08, UX17 | Có test máy chủ |
| UX09, UX10, UX11 | Có test giao diện; UX11 thử số dòng nhỏ, chưa thử 100 dòng kèm mất mạng |
| UX12 | Test phím khi ghép dấu tiếng Việt ở mức hàm, chưa thử với bộ gõ thật |
| UX14 | Có nút chọn cả kết quả lọc; test trình duyệt chọn 4 bỏ 1, chưa thử đúng 125 kết quả |
| UX18 | Nhắc nghi trùng có test; sao kê khác mã ngân hàng có test từ trước |
| UX19, UX20 | Dấu vân tay khi khóa kỳ có từ trước; CP04 có test. Chưa chạy trọn chuỗi đến chuyển năm |
| UX02, UX03 | Chưa có ca riêng |
| UX04 | Không áp dụng: không có khôi phục nháp đã hủy |
| UX13 | Tìm không dấu có; lọc OR nhiều nhóm chưa có |
| UX15, UX16 | Chưa có bộ lọc chia sẻ và chế độ đếm theo dòng |

## 7. Chưa làm

| Việc | Ảnh hưởng | Cách làm tạm |
|---|---|---|
| Phân bổ chi phí mua (cước, bốc xếp) vào giá hàng, kể cả hàng đã bán hoặc đã chuyển kho | Giá hàng thiếu chi phí mua nếu ghi thẳng chi phí | Tính sẵn vào giá trị dòng của phiếu nhập trước khi ghi sổ |
| Sửa nháp của hóa đơn thay thế, điều chỉnh, trả hàng | Phải làm lại khi nhập sai | Hủy nháp rồi lập lại |
| Dán từ Excel ở hóa đơn, thu chi | Nhập tay | Hóa đơn lấy dòng từ phiếu kho |
| Nhắc nghi trùng ở phiếu thu chi và khi nhập tệp | Chỉ chặn trùng khóa nguồn | Tìm theo diễn giải trước khi lập |
| Lọc OR, bộ lọc dùng chung, đổi thứ tự hoặc ẩn cột | Bất tiện | Lưu nhiều bộ lọc cá nhân |
| Đo tốc độ trên PostgreSQL, mạng LAN, nhiều người và thời gian hiển thị | Chưa có số | |

## 8. Tốc độ

SQLite, máy cloud 4 CPU, dữ liệu sinh ngẫu nhiên, 500 đối tượng, một công ty, một năm. Mỗi phép đo chạy ba lần, lấy số giữa; chưa phải p95. Đo ở tầng dịch vụ, chưa gồm mạng và trình duyệt.

| Phép đo | 1.000 chứng từ | 10.000 | 100.000 |
|---|---:|---:|---:|
| Danh sách chứng từ, trang đầu (50 dòng) | 3 ms | 6 ms | 54 ms |
| Danh sách chứng từ, trang cuối (50 dòng) | 3 ms | 19 ms | 240 ms |
| Tìm chứng từ không dấu trong cả năm | 6 ms | 41 ms | 382 ms |
| Nhắc chứng từ nghi trùng trước khi lưu | 1 ms | 3 ms | 23 ms |
| Bảng cân đối số phát sinh cả năm | 41 ms | 165 ms | 1.571 ms |
| Sổ chi tiết TK phải thu cả năm | 13 ms | 224 ms | 1.470 ms |
| Khoản mở phải thu 1 đối tượng | 1 ms | 5 ms | 36 ms |
| Sao lưu mã hóa | 0,6 s | 2,0 s | 18,8 s |
| Lập, gửi, duyệt, ghi sổ một chứng từ, p95 | 30,3 ms | 17,3 ms | 16,3 ms |

Cỡ 100.000 đo lúc máy đang chạy cả bộ kiểm thử, nên số thật có thể thấp hơn. Tìm không dấu đọc số và diễn giải của mọi chứng từ trong khoảng ngày đang lọc, nên tăng theo số chứng từ. Bảng cân đối cả năm ở 100.000 chứng từ mất khoảng 1,6 giây.

## 9. Kiểm thử

| Bộ | Kết quả |
|---|---|
| Domain | 157/157 |
| Tích hợp SQLite | Chạy đủ 669 ca: 667 đạt. Hai ca lỗi (tìm chứng từ khớp cả số năm; đường dẫn API lồng chuỗi) đã sửa, chạy lại đạt, thêm một ca |
| Tích hợp PostgreSQL 16 | Xem kết quả CI của PR |
| Giao diện | 165/165, build đạt, lint 40 cảnh báo như trước đợt này |
| Trình duyệt | 92/92, gồm 7 ca mới ở `web/e2e/v135.e2e.mjs` |

Chưa đối chiếu với sổ thật.
