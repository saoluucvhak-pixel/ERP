# Lương trên HAK, giảm trừ TNCN, bàn giao công trình XDCB — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase55NativePayroll` (SQLite và PostgreSQL), không quyền mới, không đổi vai trò mặc định.

## 1. Chứng từ lương

- Ba nhóm chi phí mới: nhân công trực tiếp, quản lý phân xưởng, công trình. Gói JSON cũ dùng `PRODUCTION` vẫn chạy như trước.

| Nhóm | Vai trò tài khoản, tìm lần lượt |
|---|---|
| Nhân công trực tiếp | `PAYROLL_EXPENSE_DIRECT_LABOR` → `PRODUCTION` → `GENERAL` |
| Quản lý phân xưởng | `PAYROLL_EXPENSE_FACTORY_OVERHEAD` → `PRODUCTION` → `GENERAL` |
| Công trình | `PAYROLL_EXPENSE_CONSTRUCTION`, thiếu thì chặn, không đổ vào chi phí quản lý |

- Dòng lương gắn được đối tượng giá thành (nhóm sản xuất) hoặc công trình (nhóm công trình). Lương gắn công trình tự vào nội dung chi phí khác của sổ S52 khi ghi sổ.
- Khấu trừ khác: tài khoản theo dõi đối tượng (141, 1388…) thì ghi Có riêng từng người, cấn trừ được đúng khoản tạm ứng đang mở. Tài khoản không theo dõi đối tượng thì gộp hoặc tách theo lựa chọn ở Lập bảng lương → Tham số.
- Bảng kê thuế TNCN theo ngày trả chỉ tính phần thực lĩnh là lương đã trả; khoản cấn trừ tạm ứng trên cùng chứng từ không bị tính thành một lần trả lương.

## 2. Lập và tính bảng lương

Tiền lương → Lập bảng lương: khai tham số, khai hồ sơ lương, nhập hoặc dán công từ Excel, bấm Tính và lưu nháp, xem lại, xác nhận. Xác nhận sinh bảng lương, chứng từ nháp và các khoản miễn thuế trong một giao dịch; sau đó đi đúng luồng duyệt, ghi sổ, hàng chờ trả lương đang có.

- **Phần mềm không có sẵn tỷ lệ, mức trần nào.** Công ty khai theo ngày hiệu lực, kèm căn cứ. Bảng lương lấy tham số có hiệu lực tại ngày cuối kỳ lương.
- Kỳ tính thuế là tháng của ngày trả lương: biểu thuế, hồ sơ thuế, người phụ thuộc, khoản giảm trừ lấy theo tháng đó.
- Người chưa có hồ sơ thuế thì không tự đoán cách tính thuế: phải khai, hoặc sửa tay số thuế kèm lý do.
- Kế toán sửa tay được căn cứ đóng bảo hiểm và số thuế; bắt buộc ghi lý do.
- Hồ sơ lương, hồ sơ thuế hoặc tham số đổi sau lần lưu thì phải lưu lại mới xác nhận được.
- Chứng từ lương bị hủy hoặc đảo thì mở lại bảng lương, thành phiên bản kế tiếp.
- Quyền: lập bảng lương và hồ sơ lương cần đồng thời `voucher.create` và `sensitive.view`; khai tham số cần `config.manage`. Trong các vai trò mặc định, chỉ Kế toán trưởng có đủ hai quyền đầu. Muốn giao cho kế toán lương thì quản trị tạo vai trò riêng.

### Tiền làm thêm giờ được miễn thuế: khác với yêu cầu ban đầu

Yêu cầu ghi tách "phần trả cao hơn giờ làm việc bình thường". Từ kỳ tính thuế 2026, văn bản gốc miễn **toàn bộ** tiền làm thêm giờ, làm đêm trong mức giờ của pháp luật lao động, phần vượt mức vẫn chịu thuế. Vì vậy tham số có hai lựa chọn và bắt buộc người khai chọn; phần mềm không tự chọn.

## 3. Từ thiện, hưu trí tự nguyện

- Hai loại khoản giảm trừ mới ở Thuế → TNCN → Hồ sơ người lao động, bắt buộc ghi chứng từ chứng minh. Bản ghi không sửa, chỉ hủy kèm lý do.
- Vào thu nhập tính thuế tháng, quyết toán năm, 05/QTT-TNCN và 05-1/BK-QTT-TNCN (mẫu theo TT89 cột [17], [19]; theo TT80 cột [18], [20]).
- Hưu trí tự nguyện áp mức tối đa từng tháng, khai trong `pit-parameters.json`: 1 triệu đồng/tháng cho 2020 đến 2025, 3 triệu đồng/tháng từ 2026. Phần vượt tự loại. Từ thiện không có mức tối đa bằng số.
- Tham số và hai phụ lục đã đổi nên **phải xác nhận lại ở Thuế → Danh mục mẫu**.

## 4. Bàn giao công trình thành tài sản

Sổ chi tiết theo mẫu → S52-DN: bảng chi phí chưa bàn giao theo năm nội dung, nút Lập biên bản bàn giao (toàn bộ hoặc một phần, một hay nhiều tài sản), xem trước bút toán rồi mới lập.

- Biên bản sinh chứng từ nháp Nợ tài khoản tài sản / Có 241. Khi ghi sổ, dòng Có tự phân loại là bàn giao nên S52 trừ đúng số.
- Ghi sổ xong thì tạo thẻ từ biên bản: nguyên giá lấy đúng dòng Nợ vừa ghi, không nhập lại.
- Nhóm tài sản trong phần mềm không mang tài khoản, nên tài khoản nguyên giá do người lập chọn, điền sẵn theo vai trò `ASSET_COST_DEFAULT`.
- Đã ghi sổ mà quên lập thẻ: mục đối chiếu thẻ và sổ cái (`ASSET_GL`) của bảng kiểm đóng kỳ báo lệch, chỉ khi có thẻ thì mới khớp.
- Hủy biên bản: chưa ghi sổ thì hủy chứng từ, đã ghi sổ thì đảo; bị chặn khi thẻ từ biên bản còn hiệu lực.

## Căn cứ đã đọc

- [Luật Thuế TNCN 109/2025/QH15](https://datafiles.chinhphu.vn/cpp/files/vbpq/2026/01/luat109-2025.pdf): khoản 8 Điều 4.
- [Nghị định 253/2026/NĐ-CP](https://congbaocdn.chinhphu.vn/180507251028987904/2026/7/16/469959-1784171413_v1_1784174315_signed.pdf), hiệu lực 01/7/2026: Điều 26 (làm thêm giờ), điểm a khoản 2 Điều 46 (3 triệu đồng/tháng, gồm cả phần doanh nghiệp đóng), Điều 49 (từ thiện), Điều 50 và Điều 64 (khấu trừ một mức, không cư trú), Điều 70 (tháng đã khai trước 01/7/2026 điều chỉnh khi quyết toán).
- Mức 1 triệu đồng/tháng cho 2020 đến 2025 lấy theo quy định cũ, **chưa đối chiếu bản gốc**.

## Giới hạn

- Thẻ tạo từ biên bản dùng đường thẳng, ghi hằng tháng; phương pháp khác thì lập ở màn Tài sản cố định với cùng bút toán.
- Chưa làm giảm trừ chi phí y tế, giáo dục (quy định mới từ 2026).
- Gói lương nhận từ phần mềm khác vẫn phải khai tay phần miễn thuế như trước.
- Chưa thử với dữ liệu thật của công ty.

## Kiểm tra

| Bộ kiểm thử | Kết quả |
|---|---|
| Test lõi | 216/216 |
| Tích hợp trên SQLite | 1.052/1.052 |
| Tích hợp trên PostgreSQL 16 | 1.052/1.052 |
| Giao diện (`npm test`) | 427/427, lint 0 cảnh báo, bản dựng đạt |
| E2E trên trình duyệt | 224/224 |

Test mới: `NativePayrollTests`, `PayrollTests.Native.cs`, `ConstructionHandoverTests`, `TaxAppendixTests`, `payrollrun.test.ts`, `payrollcalc.e2e.mjs`. Migration được thử nâng, hạ, nâng lại trên cả hai loại cơ sở dữ liệu.
