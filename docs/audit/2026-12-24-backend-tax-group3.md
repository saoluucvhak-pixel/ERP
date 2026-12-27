# Nhóm 3: backend, thuế và kế hoạch tiền (24/12/2026)

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Chỉ thử bằng dữ liệu giả. Không migration. Nhóm 1 và 2 của cùng yêu cầu (ô số, hộp hỏi, bảng, lint) làm ở PR 130.

## 1. Chạy sau reverse proxy trong LAN

- `UseForwardedHeaders` chỉ bật khi khai `Hak:ReverseProxy:KnownProxies` hoặc `KnownNetworks`. Không khai thì bỏ qua `X-Forwarded-*`, nên máy trạm không giả được địa chỉ để né giới hạn đăng nhập hoặc ghi sai nhật ký.
- Địa chỉ khai sai dạng thì chương trình dừng lúc khởi động và nói rõ khóa nào sai. Cách khai: `docs/08-VAN-HANH.md`.

## 2. Tệp đính kèm

- Ghi vào thư mục chờ, lưu dòng CSDL, rồi mới chuyển sang vị trí chính thức. Tắt máy giữa chừng thì lần mở sau hoàn tất nốt.
- Bộ dọn chạy nền: tệp chờ không có dòng CSDL quá thời gian chờ thì xóa; tệp ở vị trí chính thức mà không có dòng thì **chuyển sang thư mục cách ly, không xóa**. Tệp có tên không đúng dạng của phần mềm thì không đụng tới.
- Sao lưu hoàn tất các tệp chờ trước khi chép.

## 3. Kế hoạch tiền

- Phần nguyên tệ còn nợ của hóa đơn bán, hóa đơn mua và lịch trả vay quy đổi theo **tỷ giá hiện hành**, không theo giá trị ghi sổ (thay cách làm ở đợt trước).
- Phần mềm không có bảng tỷ giá và không lấy tỷ giá từ mạng. Tỷ giá hiện hành là tỷ giá có ngày mới nhất giữa lần đánh giá lại còn hiệu lực và hóa đơn ngoại tệ đã ghi sổ. Màn Tổng quan hiện tỷ giá, ngày, nguồn và có ô **Tỷ giá thử** cho từng loại tiền; số thử không được lưu.
- Không có tỷ giá nào thì giữ giá trị ghi sổ và nêu ở ghi chú, không tính 0.

## 4. Mẫu báo cáo TT99

| Bộ | Mẫu mới |
|---|---|
| Giữa niên độ, đầy đủ | B02a, B03a (trực tiếp, gián tiếp), bảng vốn chủ sở hữu của B09a, khung lời B09a (đã có B01a) |
| Giữa niên độ, tóm lược | B01b, B02b, B03b (dùng chung B09a) |
| Không đáp ứng hoạt động liên tục | B01, B02, B03 (hai phương pháp), 8 bảng của B09-DNKLT và khung lời |

- Hàm mới `YTD(…)`: lũy kế từ đầu **năm tài chính** chứa ngày cuối kỳ. Chưa mở năm tài chính thì báo lỗi, không ra 0.
- Mã 62 của B03b (tái phân loại tương đương tiền) phần mềm không tự tính.
- B01-DNKLT không có chỉ tiêu cho dự phòng, hao mòn, chênh lệch đánh giá lại và tỷ giá. Các tài khoản đó còn số dư thì quy tắc kiểm tra báo; phần mềm không tự đánh giá lại tài sản.
- Nguồn: Công báo Thông tư 99/2025. Sinh lại bằng `legal/TT99-2025/tools/interim.py`, `klt.py`. Mọi mẫu nạp vào là bản nháp, chờ kế toán trưởng xác minh.

## 5. Phụ lục tờ khai thuế

| Phụ lục | Mẫu | Nguồn số |
|---|---|---|
| 03-1A/TNDN | TT80 | Báo cáo kết quả kinh doanh của năm; chiết khấu, giảm giá, trả lại theo tài khoản ở Hạch toán tự động |
| 03-2/TNDN (HTKK ghi 03-2A) | TT80, TT89 | Sổ theo dõi lỗ |
| 05-1, 05-2, 05-3/BK-QTT-TNCN | TT80, TT89 | Tiền thực trả, hồ sơ người lao động, người phụ thuộc |

- **Thông tư 89/2026 không còn phụ lục 03-1A** trong danh mục hồ sơ quyết toán (đọc bản gốc trang 206 và 274). Hồ sơ năm 2026 theo mẫu mới chỉ có 03-2.
- Mở từ hồ sơ quyết toán. Phụ lục luôn tính lại từ sổ và **so với số đang lưu trên tờ khai**: lệch thì báo. Mỗi lần xuất ghi dấu vân tay vào nhật ký hồ sơ; số đổi sau đó thì phụ lục nhắc. Phụ lục chưa được khóa cứng theo hồ sơ đã nộp.
- Bảng kê theo người cần quyền `sensitive.view`; nhật ký không ghi tên, mã số thuế hay số của ai.
- Phần mềm chưa theo dõi thì để trống và liệt kê ra: số giấy tờ, ngày sinh người phụ thuộc, từ thiện, hưu trí tự nguyện, thu nhập miễn theo Hiệp định, doanh thu xuất khẩu, lãi tiền gửi, lỗ bất động sản.
- Người chưa có hồ sơ cư trú, hợp đồng không bị giấu: phụ lục nêu mã người và để các dòng đối chiếu ở trạng thái chưa đủ số.
- Hai chỗ mẫu không nói rõ, cần chị xem: cột [12] của 05-1 mẫu mới đang **gồm** thu nhập ở tổ chức trước khi điều chuyển (để khớp số thuế quyết toán thay); ô tổng của cột "miễn từ 50.000 đồng trở xuống" để trống.

## 6. Đọc và xuất XML

- Lỗi có từ trước: mã trong phụ lục trùng mã của tờ khai chính ([22], [40]…) nên bị coi là "mã lặp" và **bỏ luôn số của tờ khai chính khi so**. Nay phần phụ lục đọc riêng.
- So từng phụ lục: dòng tổng, từng dòng bảng kê ghép theo mã số thuế hoặc năm lỗ, dòng chỉ có ở một bên. Dòng có tên thẻ lạ thì báo chưa so được, không đoán.
- **Tải bản nháp XML**: tệp để đối chiếu lại bằng chính phần mềm. Thẻ gốc riêng, có lời ghi không dùng để nộp, cổng thuế không nhận. Giữ quy tắc không tự tạo XML để nộp vì chưa có lược đồ chính thức.
- **Chưa kiểm chứng với tệp HTKK thật**: chưa có tệp mẫu. Tên thẻ của dòng bảng kê trong tệp HTKK có thể khác mã cột; khi có tệp phải chạy lại phần này.

## Kiểm thử

| Bộ | Kết quả |
|---|---|
| Domain | 162/162 |
| Tích hợp SQLite | 699/699 |
| Tích hợp PostgreSQL 16 | 699/699 |
| Giao diện (`npm test`) | 174/174, build đạt, lint 0 |
| Trình duyệt (toàn bộ 18 tệp) | 99/99 |

Thử làm hỏng cùng lúc bốn chỗ trong mã (đọc lẫn phụ lục XML, lỗ hết hạn, thu nhập nơi trước, cảnh báo sau khi xuất): cả bốn ca tương ứng đều báo đỏ, sau đó đã trả lại mã.

Ca mới: `ReverseProxyTests.cs`, `AttachmentStorageTests.cs`, `TradeTests.FxCashPlan.cs`, `Tt99InterimTests.cs`, `TaxAppendixTests.cs`, `ReportFormulaTests.cs`, `taxappendix.test.ts`, `tax.e2e.mjs`, `queue.e2e.mjs`.

## Chưa làm

- Kiểm chứng đọc XML bằng tệp HTKK thật: đã làm 27/12/2026, xem `2026-12-27-htkk-xml.md`.
- Các phụ lục khác của 03/TNDN (ưu đãi 03-3, liên kết, phân bổ 03-8…).
- Chưa chạy bộ cài Windows; workflow `installer-test` chạy trên PR.
