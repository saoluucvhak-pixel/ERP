# Nhập số liệu cho 12 mẫu chứng từ trước đây chỉ in trống — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase52FormRecords` (SQLite và PostgreSQL), không quyền mới, không đổi hạch toán.

**Nguồn hình mẫu:** Phụ lục I của Thông tư 99/2025/TT-BTC, bản gốc và phần hướng dẫn cách ghi. Cả 33 mẫu nay có số liệu để in và xuất Excel; mẫu trống vẫn in được như trước.

## Các màn

| Màn | Mẫu | Ghi được khi có quyền |
|---|---|---|
| Lương, Thưởng, làm thêm, giao khoán | 02, 03, 04, 05, 06-LĐTL | `data.import` và `sensitive.view` |
| Lương, nút Chi tiết 01-LĐTL ở từng bảng lương | phần chi tiết của 01-LĐTL | `data.import` và `sensitive.view` |
| Quỹ & Ngân hàng, Kiểm kê ngoại tệ, vàng | 08b-TT, 07-TT | `cash.document` |
| Kho, Bảng kê mua hàng, vật tư | 06-VT, 04-VT | `stock.document` |
| Tài sản, CCDC, Đánh giá lại TSCĐ | 04-TSCĐ | `asset.manage` |
| Bán hàng, Nghiệp vụ khác, Đại lý, thẻ quầy hàng | 01-BH, 02-BH | `invoice.document` |

Mỗi màn có: lập mới, lưu nháp, chốt, hủy kèm lý do, nhân bản (trừ 01-BH, 02-BH), nhập dòng từ tệp Excel, tải tệp mẫu, in, xuất Excel. Bản nháp và bản đã hủy in ra có dấu báo.

## Cách làm

- **Chỉ ghi nhận số liệu.** Không màn nào lập hay sửa bút toán, phiếu kho, thẻ tài sản, công nợ. Ô "Số chứng từ kế toán liên quan" chỉ để in số phiếu và tài khoản Nợ, Có của chứng từ đã có.
- **Một khai báo cho mỗi mẫu**, ở `src/Hak.Application/Forms/forms.json`: ô nhập, ô bắt buộc, công thức, tên cột trong tệp Excel. Màn nhập, kiểm tra ở máy chủ, tính tiền, tệp mẫu Excel đều đọc khai báo này.
- **Công thức có hai bản**: máy chủ (`FormCalculator`) tính số chính thức, màn hình (`web/src/formcalc.ts`) tính thử khi gõ. Hai bản dùng chung bộ ca thử `tests/form-cases.json`.
- **Ô trống khác số 0.** Thiếu số để tính thì ô tính để trống, bản in không ghi 0. Dòng cộng chỉ cộng cột mà mọi dòng đều có số.
- **Chốt rồi thì bất biến** (interceptor và trigger ở cả hai loại cơ sở dữ liệu). Ghi sai thì hủy kèm lý do và lập bản mới.

## Chỗ có nhiều cách làm thì cho chọn

- 03-LĐTL: nhập mức lương, ngày công, giờ công, hệ số để phần mềm tính, hoặc gõ thẳng tiền từng dòng. Phần mềm không điền sẵn mức lương hay hệ số theo luật.
- 04-LĐTL: có đơn giá thì tính thành tiền; thuê khoán gọn thì gõ thẳng. Thuế khấu trừ theo một tỷ lệ chung hoặc từng người.
- 01-LĐTL: tạm ứng kỳ I chưa trừ trong thực lĩnh (kỳ II trừ tiếp) hoặc đã nằm trong khoản khấu trừ khác.
- 08b-TT: ngoại tệ hoặc vàng tiền tệ; số dư sổ quỹ lấy từ sổ cái tại ngày kiểm kê.
- 01-BH: công ty là bên có hàng hoặc bên nhận bán; tồn và nợ kỳ trước lấy từ bảng đã chốt gần nhất với cùng bên.
- 06-LĐTL: điền từ hợp đồng giao khoán đã chốt, hoặc nhập tay.

## Lương từng người

Danh sách, xem, lập, chốt, hủy, danh mục nhân viên của các mẫu lương đều đòi `sensitive.view` ở máy chủ. Nhật ký kiểm toán không ghi tên và số tiền từng người. Tổng các khoản lương ở phần chi tiết 01-LĐTL phải bằng lương gộp của bảng lương đã nhận, nếu lệch thì không chốt được.

Gói lương JSON cũ vẫn nhập được. Trường `details` của từng nhân viên là tùy chọn, chỉ để in đủ cột, không đổi bút toán lương.

## Hạch toán

04-TSCĐ đã làm, xem `2026-12-27-asset-revaluation.md`. 01-BH: xem `2026-12-27-consignment.md`.

Căn cứ đọc ở bản gốc Thông tư 99, phần tài khoản 157, 412, 511.

Kế toán trưởng chốt 27/12/2026: phần mềm lập chứng từ nháp, người có quyền duyệt rồi mới ghi sổ.

**Đánh giá lại tài sản (04-TSCĐ): hỏi lý do rồi lập nháp.** Tài khoản 412 chỉ dùng khi có quyết định của Nhà nước hoặc trường hợp khác theo pháp luật. Đưa tài sản đi góp vốn hay tổ chức lại doanh nghiệp thì chênh lệch vào 711 hoặc 811. Vì vậy phải hỏi lý do đánh giá lại, không mặc định 412.

**Hàng đại lý, ký gửi (01-BH): làm đủ hai chiều giao và nhận.** Bên giao: xuất kho Nợ 157 / Có 155, 156; khi đại lý báo đã bán thì ghi doanh thu và giá vốn Nợ 632 / Có 157; hoa hồng Nợ 641. Bên nhận: hàng nhận chỉ theo dõi và thuyết minh; tiền bán ghi Có 331, hoa hồng Nợ 331 / Có 511. Số trên bảng 01-BH chưa sinh các bút toán này.

## Kiểm tra

- Tích hợp SQLite 1004/1004, PostgreSQL 1004/1004 (316 ca `TradeTests` và 688 ca còn lại), domain 199/199, giao diện 400/400, lint 0 cảnh báo, build đạt.
- Toàn bộ E2E đạt trên GitHub, gồm `web/e2e/records.e2e.mjs`: bảy luồng nhập, chốt, in, xuất của 12 mẫu và phần chi tiết 01-LĐTL, kiểm số trong bản in và tệp Excel, kiểm số chứng từ kế toán không đổi.
- Đã xem PDF thật của 13 mẫu có số liệu thử. Bốn ca của bộ cài Windows đạt.

- Chưa thử với dữ liệu thật của công ty, chưa mở tệp bằng Microsoft Excel, chưa in ra giấy.
