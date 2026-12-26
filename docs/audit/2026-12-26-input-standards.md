# Chuẩn nhập liệu và xử lý số liệu trên các form (26/12/2026)

Mục 2b và 2c, nối tiếp bốn nâng cấp ngày 25/12/2026 (PR 138). Chỉ sửa cách nhập trên giao diện và thêm hai câu hỏi nghi trùng ở máy chủ. Không migration, không đổi bố cục, quyền, định khoản, khóa kỳ hay quy tắc người lập và người duyệt. Mọi số trong tài liệu là số thử.

## 1. Phần dùng chung mới (`web/src/`)

| Tệp | Việc |
|---|---|
| `ItemSelect.tsx`, `itemsearch.ts` | Ô chọn vật tư: gõ mã hoặc tên, không cần dấu. Mũi tên chọn dòng, Enter hoặc Tab nhận, Esc bỏ phần đang gõ |
| `shortcuts.ts` | `useFormShortcuts`: Ctrl+S lưu, Insert thêm dòng, Esc đóng và hỏi nếu còn nội dung chưa lưu |
| `MoneyInput.tsx` | `MoneyInput` tách nhóm nghìn khi rời ô; `PriceInput` cho đơn giá (tiền đồng tách nghìn, ngoại tệ hỏi lại số như 1.500) |
| `linetotals.ts`, `DraftTotalsLine.tsx` | Dòng tạm tính: số lượng theo từng đơn vị tính, tiền hàng, thuế, tổng cộng |
| `unsaved.ts` | Thêm `useOpenGuard` cho form mở và đóng bằng biến trạng thái |
| `common.tsx` | `Modal` nhận `dirty`; `ModalClose` là nút Đóng ở chân hộp, hỏi giống Esc |
| `citfields.ts` | Đọc từng ô của phụ lục thuế TNDN và nói rõ lý do từ chối |

`AccountSelect` và `PartnerSelect` trong mã hiện là danh sách thả xuống thường, không có ô tìm. Đợt này giữ nguyên hai ô đó và làm ô tìm thật cho vật tư.

## 2. Mục 2b

- **Chọn vật tư:** thay ở Đơn hàng, Kho, Hợp đồng, Lệnh sản xuất và định mức, và ô dòng phiếu kho trên hóa đơn (`Trade.tsx`). Làm thêm ở Bảo trì tài sản, Đối tượng tính giá thành, Giữ hàng. Rời ô khi chữ gõ chưa khớp đúng một mục thì ô về trống, không giữ lại vật tư cũ.
- **Phím tắt:** gắn cho Chứng từ, Hóa đơn, Thu chi, Kho, Đơn hàng, Hợp đồng, Lệnh sản xuất. Đang mở hộp thoại thì phím không tác động lên form phía sau.
- **Cảnh báo chưa lưu:** thêm cho đủ mười màn trong yêu cầu, và cho sửa phiếu thu chi (trước đây không hỏi). Nút Đóng ở chân hộp trước đây bỏ nội dung mà không hỏi, nay hỏi như Esc.
- **Tổng tạm tính:** Đơn hàng, Hợp đồng, Nghiệm thu dịch vụ. Dòng thiếu số hoặc giá theo BDMT được ghi rõ là chưa gồm trong tổng. Số chính thức vẫn do máy chủ tính khi lưu.
- **Dán từ Excel:** thêm cho dòng hợp đồng và định mức. Một vật tư lặp hai dòng thì báo lỗi, không tự cộng.
- **Nhắc nghi trùng:**
  - Đơn hàng: cùng đối tượng, loại tiền, mặt hàng, giá trị và ngày gần nhau.
  - Hóa đơn điều chỉnh: cùng hóa đơn gốc, dòng, số tiền và ngày gần nhau.
  - Chỉ hỏi, bấm Vẫn lưu thì lưu bình thường. Hóa đơn thường đã có từ PR 138. Phiếu trả hàng không hỏi vì mỗi dòng phiếu trả chỉ lập hóa đơn được một lần.
  - Nhân bản đơn hàng rồi lưu ngay sẽ được nhắc, vì đơn mới giống hệt đơn gốc.

## 3. Mục 2c

- **`Discounts.tsx`:** số còn thiếu để lên bậc tính bằng `subMoney`, chính xác từng đồng.
- **`Trade.tsx`:** số ngày chiết khấu gõ sai thì báo lỗi có tên ô. Trước đây giá trị sai bị bỏ qua mà không báo.
- **Ô tiền:** dùng `MoneyInput` ở các form nhập tiền. Đang gõ thì giữ nguyên chữ, rời ô mới tách nghìn. Số chưa ai sửa thì không đổi, để form không bị coi là đang nhập dở.
- **Chép từ Excel hoặc web:** dấu trừ kiểu chữ in thành dấu trừ thường, khoảng trắng không ngắt thành khoảng trắng thường, bỏ ký tự ẩn. Áp dụng cả khi gõ tay lẫn khi dán bảng.
- **`TaxCitExtras.tsx`:** mỗi ô sai hiện lý do riêng, ví dụ số tiền phải là đồng nguyên.

## 4. Lỗi tìm thấy khi rà và đã sửa

Một số ô tự xóa ký tự không phải chữ số trong lúc gõ, nên "1.000,5" thành 10005. Nay ô giữ nguyên chữ và báo lỗi:

- Số tiền chiết khấu ở Chiết khấu không theo hóa đơn.
- Số tờ ở Kiểm kê quỹ.
- Số ngày ở Danh mục đối tượng; số ngày, số tháng ở Nhóm danh mục.

## 5. Kiểm tra tự động giữ chuẩn

`uirules.test.ts` có thêm bốn quy tắc: ô tiền phải dùng `MoneyInput` hoặc `QtyInput`, không xóa ký tự khi gõ, chọn vật tư phải dùng `ItemSelect`, không cộng trừ tiền bằng số thực.

## 6. Kết quả kiểm thử

| Bộ kiểm thử | Kết quả |
|---|---|
| Domain | 170/170 đạt |
| Tích hợp trên SQLite | 840/840 đạt |
| Tích hợp trên PostgreSQL 16 | 840/840 đạt |
| Ca đơn vị của giao diện | 258/258 đạt |
| Ca chạy trên trình duyệt (E2E) | 133/133 đạt, có 7 ca mới ở `v139.e2e.mjs` |
| `oxlint` | 0 lỗi, 0 cảnh báo |
| Gói `index` | 94,61 kB, không gói nào vượt 500 kB |

Sáu tệp E2E cũ được sửa cách thao tác: chọn vật tư qua ô tìm, đọc số tiền đã tách nghìn, trả lời hộp nghi trùng khi nhân bản đơn. Không bỏ ca nào, không nới điều kiện kiểm tra số liệu.

## Bổ sung: ô số lượng tách hàng nghìn (cùng ngày)

Chị báo ô Số lượng kế hoạch hiện 1000000000 không ngăn cách. Sửa ở `QtyInput` nên áp cho mọi ô số lượng, tỷ lệ, tỷ giá:

- Rời ô thì tách nhóm nghìn (1.000.000.000), nhận tới sáu số lẻ. Đang gõ thì giữ nguyên chữ.
- Sửa tiếp số đã tách nhóm: phần mềm bỏ dấu chấm cũ, con trỏ ở lại chỗ đang sửa, rời ô thì tách lại. Áp cả cho ô tiền; trước đây thêm số 0 vào 1.500.000 thành 1.500.0000 và bị báo sai.
- Tự gõ hoặc dán cả cụm "1.500" ở ô số lượng thì vẫn hỏi là 1,5 hay 1 500, như trước.
- Giá trị gửi đi không đổi. Kiểm ở `grouping.test.ts` và `v142.e2e.mjs`.

## Rà lại toàn bộ ô nhập (cùng ngày)

Rà mọi thẻ ô nhập trong `web/src`: 505 ô thường (ngày, chữ, tích chọn…), 68 `QtyInput`, 56 `MoneyInput`, 3 `PriceInput`. Đã sửa:

| Màn | Lỗi | Hậu quả trước khi sửa |
|---|---|---|
| Danh mục cần đặt hàng | Số đề xuất đưa vào ô ở dạng máy chủ ("1.125") | 1,125 tấn lưu thành 1125 tấn |
| Lịch nghiệm thu dịch vụ (sửa lịch) | Như trên | Số có ba số lẻ bị nhân 1.000 khi lưu lại |
| Thu, chi ngoại tệ theo hóa đơn | Như trên, với số nguyên tệ còn lại | Như trên, khi nguyên tệ có ba số lẻ |
| Dung sai đối chiếu hóa đơn mua | Ô Giá lệch tuyệt đối có cách đọc số riêng | Gõ 1.500 đồng lưu thành 1,5 đồng |
| Dự thảo tờ khai GTGT, Lấy số từ sổ | Thuế suất gõ "8.5" đọc thành 85 | Không điền được số vào dòng đó |
| Ô tìm theo số tiền | ">1.500" hiểu là lớn hơn 1,5 | Lọc sai danh sách |
| Thẻ tài sản, lịch trả nợ vay | Số tháng, số kỳ gõ sai không báo tên ô | Có trường hợp tự thành 1 tháng |
| Hộp hỏi nhanh (chấp nhận chi, số lỗ, nghĩa vụ thuế, thanh toán đợt hợp đồng, độ khô) | Ô chữ thường | Không tách hàng nghìn |
| Nhóm danh mục | Hạn mức mở ra để sửa không tách hàng nghìn | Chỉ khó đọc |

`uirules.test.ts` thêm bốn quy tắc để các lỗi này không quay lại. Chưa có quy tắc tự động cho việc đưa số thô từ máy chủ vào ô; khi viết màn mới phải qua `formatMoney`.

Số đã lưu trước đây không được sửa. Nên xem lại đơn mua lập từ Danh mục cần đặt hàng, lịch nghiệm thu đã sửa và dung sai giá tuyệt đối đang dùng.

## 7. Chưa kiểm tra

- Chưa thử trên máy Windows của kế toán, bộ gõ tiếng Việt (Unikey) và tệp Excel thật.
- Chưa đối chiếu dữ liệu thật: `AWAITING_REAL_DATA_VALIDATION`.
