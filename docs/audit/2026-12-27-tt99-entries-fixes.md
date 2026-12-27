# Sửa bảy nghiệp vụ ghi sổ theo Thông tư 99 và Thông tư 133 — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase55InvoiceAdvanceDifference` (SQLite và PostgreSQL), không quyền mới.

Kế toán trưởng duyệt "Sửa cả 7 điểm" ngày 27/12/2026. Bản sửa chỉ áp dụng cho chứng từ lập mới; sổ đã ghi giữ nguyên. Chỗ hai thông tư khác nhau thì lấy theo chế độ của năm tài chính chứa ngày ghi sổ.

| # | Nghiệp vụ | Trước | Nay |
|---|---|---|---|
| 1 | Chiết khấu thương mại mua hàng, hạch toán bằng chứng từ | Ghi giảm giá vốn toàn bộ | Phần hàng còn tồn giảm giá trị kho; phần đã xuất giảm giá vốn. Sổ kho và sổ cái đổi cùng lúc |
| 2 | Hóa đơn ngoại tệ có ứng trước (mua, bán) | Cả hóa đơn theo tỷ giá ngày hóa đơn | Phần đã ứng theo tỷ giá ngày ứng, phần còn lại theo tỷ giá hóa đơn. Thuế GTGT vẫn theo tỷ giá hóa đơn |
| 3 | Đánh giá lại khoản ứng trước ngoại tệ | Mặc định có | Mặc định không; chỉ đánh giá khoản chắc chắn phải hoàn bằng tiền, phải ghi căn cứ |
| 4 | Lương | Có 334 theo thực lĩnh | Có 334 toàn bộ tiền lương; Nợ 334 bảo hiểm, thuế, khoản khấu trừ. Số chờ trả vẫn đúng bằng thực lĩnh |
| 5 | Cổ tức | Có 332 theo số sau thuế, thuế ghi lúc công bố | Có 332 toàn bộ khi công bố; thuế TNCN Nợ 332 / Có 3335 khi chi trả |
| 6 | Vật tư xuất cho lệnh sản xuất | Ghi thẳng 154 | Năm theo TT99: Nợ 621 rồi chuyển sang 154 trong cùng chứng từ. Năm theo TT133: thẳng 154 |
| 7 | Đánh giá lại ngoại tệ cuối kỳ | Qua 413 rồi kết chuyển | Năm theo TT99: ghi số thuần thẳng vào 515 hoặc 635. Năm theo TT133: vẫn qua 413 |

Thêm một mục ở bảng kiểm đóng kỳ: bảng 01-BH (hàng đại lý) mới ghi sổ một vế, ví dụ có doanh thu mà chưa có giá vốn.

Căn cứ: TT99 Phụ lục II (TK 131, 156, 331, 332, 334, 413, 621); TT133 Điều 22 mục 9, Điều 42, Điều 52.

## Cần khai ở Thiết lập

- Năm theo TT99: `FX_UNREALIZED_GAIN` (515), `FX_UNREALIZED_LOSS` (635). Chưa khai thì dùng tài khoản lãi, lỗ tỷ giá đã thực hiện.
- Năm theo TT99, có lệnh sản xuất: `PROD_MATERIAL_DIRECT` (621). Danh mục có đúng một tài khoản 621 ghi sổ được thì phần mềm tự dùng.

## Cách dùng điểm 2

Khi bấm Ghi sổ hóa đơn ngoại tệ mà đối tượng còn khoản ứng trước cùng loại tiền, phần mềm hiện danh sách và điền sẵn từ khoản cũ nhất. Khoản không thuộc hóa đơn thì xóa số. Phần mềm không tự ghi khi chưa hỏi. Riêng hóa đơn điện tử đã được cấp số thì ghi sổ ngay theo khoản cũ nhất, vì không thể dừng sau khi đã phát hành. Hóa đơn thay thế dùng lại đúng khoản ứng của hóa đơn gốc.

## Điều cần biết

- Trích trước chiết khấu thương mại chiều mua chỉ trích phần hàng đã xuất đến ngày trích; phần còn tồn chờ quyết toán.
- Ô chọn "ghi giảm giá vốn ngay" ở màn Chiết khấu thương mại đã bỏ. Cột cũ trong cơ sở dữ liệu còn đó nhưng không còn tác dụng.
- Tồn kho đổi sau khi lập chứng từ quyết toán nháp thì lúc ghi sổ báo lệch; hủy nháp và lập lại.
- Hàng đã xuất vào sản xuất tính là đã xuất, vào giá vốn, theo quyết định 15/10/2026.
- Chi phí mua phân bổ sau cho vật tư đã xuất vào sản xuất vẫn ghi thẳng 154, chưa qua 621.
- Mẫu gợi ý kết chuyển 413 chỉ cần cho năm theo TT133.
- Chưa có bút toán tự động cho 229, 821 và trích quỹ; các việc này vẫn lập chứng từ tay.

## Quy tắc cho lần sửa sau

1. Giá trị ghi sổ của dòng hóa đơn là `CommercialInvoiceLine.BookAmount`; `FunctionalAmount` là số trên hóa đơn, dùng cho thuế, hóa đơn điện tử, chiết khấu. Báo cáo doanh thu, giá trị hàng đọc `BookAmount`.
2. Khoản ứng trước chỉ áp qua `InvoiceService.ApplyAdvancesAsync`.
3. Chia chiết khấu mua hàng chỉ ở `DiscountAgreementService.PurchaseValue.cs`; hàm chạy khi đảo chứng từ quyết toán phải gọi trước khi tạo bút toán đảo.
4. Khớp phần khấu trừ lương có nguồn `SettlementOrigins.Payroll`; nơi tính tiền lương đã trả phải bỏ nguồn này.
