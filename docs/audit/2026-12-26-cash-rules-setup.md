# Khai định khoản phiếu thu, chi và vai trò tài khoản, 26/12/2026

## Hiện tượng

Công ty mới gặp hai lỗi mà không có hướng xử lý trên màn hình:

- Thu, chi tiền: `RULE_MISSING … CR/CUSTOMER_RECEIPT`. Phần mềm không có màn nào để khai quy tắc định khoản thu, chi; chỉ dữ liệu thử của đợt kiểm thử nạp sẵn các quy tắc này nên trước đây không ca nào phát hiện.
- Bán hàng → Thu tiền: `RULE_ROLE_UNMAPPED … AR_TRADE`. Chưa chọn tài khoản phải thu ở tab Vai trò tài khoản. Màn này đã có, nhưng câu báo chỉ nêu mã và không chỉ chỗ khai.

## Đã sửa

- Thiết lập → Hạch toán tự động: phần "Phiếu thu, phiếu chi, báo nợ, báo có" liệt kê sáu nghiệp vụ kèm bên Nợ, bên Có và một nút khai. Quy tắc lấy tài khoản theo vai trò công ty đã gán và tài khoản chọn trên phiếu, không ghi số hiệu. Mỗi quy tắc vẫn qua bộ thử trước khi có hiệu lực. Nghiệp vụ đã có quy tắc thì giữ nguyên; thiếu vai trò hoặc thiếu tài khoản tiền thì nêu tên phần thiếu.
- Hiệu lực từ ngày đầu năm tài chính đầu tiên của công ty.
- Thiết lập → Vai trò tài khoản: nút "Gợi ý theo số hiệu tài khoản" điền sẵn ô chọn theo bảng ở `legal/TT99-2025`, `legal/TT133-2016`. Không tự lưu. Tài khoản tổng hợp có nhiều chi tiết thì để trống. Có nút lưu một lần các vai trò đã chọn.
- Hai loại lỗi trên hiện tên tiếng Việt của vai trò và nút "Mở chỗ khai"; người không có quyền thiết lập thấy dòng báo cần nhờ người có quyền.

Quyền giữ như cũ: khai cần `config.manage`. Không migration.

## Kiểm thử

`CashRuleDefaultsTests` (3 ca), `rolehints.test.ts` (3 ca), `v143.e2e.mjs`: công ty mới đi từ lỗi tới lúc lập được phiếu thu.

## Rà các phần cần thiết lập khác (cùng ngày)

So 638 đường dẫn API với giao diện, và so những gì `dev-seed.mjs` nạp sẵn với các màn khai.

| Phần | Kết quả |
|---|---|
| Quy đổi MT sang BDMT | Không có màn khai, hàng đo độ khô không ghi được kết quả đo. Đã thêm ở Thiết lập → Kho & vật tư (`DrynessMethods.tsx`), điền sẵn 2 và 3 số lẻ |
| Kho chưa chọn cách tính giá; ngày chưa có năm tài chính | Có màn khai nhưng câu báo không dẫn tới. Đã thêm nút "Mở chỗ khai" |
| Các quy tắc, vai trò, kết chuyển, chế độ, khóa trao đổi | Đã có màn khai |

Còn mở, chưa làm:

- Danh mục loại tiền cố định VND, USD, EUR, CNY, JPY; chưa có màn thêm loại khác.
- Giữ thêm hàng cho đơn bán đã xác nhận khi hàng về sau (`POST /orders/{id}/reserve`): máy chủ có, giao diện chưa có nút.
- Ghi nhận hóa đơn đã phát hành ngoài hệ thống (`register-external`): giao diện chưa có nút. Chỉ cần khi nối nhà cung cấp hóa đơn điện tử, mà phần nối này chưa có.

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`.
