# Cách tính và ca kiểm chứng (prompt V13, mục 11)

Tài liệu ghi **phần mềm đang tính thế nào**, không phải ý kiến về chính sách. Mục có dấu **(chờ xác nhận)** cần kế toán trưởng quyết; hiện giữ cách cũ. Tất cả số trong ca kiểm thử là số giả.

| Nội dung | Cách tính hiện tại | Kiểm soát thêm ở đợt V13 | Ca kiểm chứng |
|---|---|---|---|
| Đánh giá lại ngoại tệ cuối kỳ | Từng khoản mở, tỷ giá nhập tay kèm nguồn, tách tỷ giá bên Nợ và bên Có | Phải xem trước; hai khoản ngược chiều có tổng 0 vẫn đánh giá riêng; bỏ khoản nào phải ghi lý do; số liệu đổi sau khi xem thì phải xem lại | `RevaluationPreview_…`, `OffsettingOpenItems_…` |
| Chi từ tài khoản ngoại tệ | Bình quân gia quyền di động | Không phải nhập tỷ giá; tính lại lúc ghi sổ, lệch thì từ chối | `PayingOut_NeedsNoRate_…` |
| Phân bổ thu chi | Theo khoản được chọn hoặc đến hạn trước | Xem trước ghép tự động, máy chủ so lại; phân bổ lùi ngày không được làm số mở âm tại ngày nào. Phân bổ do bút toán đảo sinh ra không thuộc phép chặn này | `BackDatedAllocation_…`, `AutoAllocation_…` |
| Bù trừ phải thu, phải trả | Chứng từ nháp Nợ phải trả, Có phải thu | Chỉ chạm đúng hai khoản đã chọn; đảo thì mở lại đủ | `OffsettingReceivable…` |
| Khấu hao | Tròn tháng, theo ngày, sản lượng, số dư giảm dần (từng thẻ) | Xem trước đúng bằng số sẽ ghi; hết khấu hao và tháng ghi giảm có ca riêng | `UnitsOfProduction_…` |
| Chia chi phí theo bộ phận | Tỷ lệ theo thẻ | Tỷ lệ có ngày hiệu lực, kỳ cũ giữ tỷ lệ cũ. Kỳ quý có thay đổi giữa quý dùng một tỷ lệ cho cả quý, là tỷ lệ có hiệu lực ở **đầu tháng ghi sổ (chờ xác nhận)** | `ExpenseSplit_HasEffectiveDates_…` |
| Phân loại CCDC và chi phí trả trước | Người dùng chọn trên thẻ | Báo cáo tách hai loại | cùng ca trên |
| Giá xuất kho | FIFO, bình quân tức thời, bình quân cuối tháng theo kho | Giải thích giá xuất của từng dòng; ba phương pháp chạy trên một bộ số tính tay | `ThreeMethods_SameMovements_…` |
| Chênh lệch giá hóa đơn với phiếu nhập đã ghi sổ | Phần còn tồn vào tồn kho, phần đã xuất vào giá vốn (quyết định 15/10/2026) | Tách đúng lô với bình quân tức thời. Hàng đã xuất sau ngày hóa đơn thì cảnh báo; hàng xuất cho sản xuất, sửa chữa, kho khác vẫn vào giá vốn **(chờ xác nhận)** | `PriceDifference_…` (2 ca) |
| Giá thành | Chi phí thực tế theo lệnh | Vật tư ở kho bình quân cuối tháng chưa tính giá thì chờ, không chốt với giá 0 | `ActualCost_WaitsForMonthly…`, `CompletedOrder_…` |
| Nợ gốc vay tại ngày đã qua | Phát sinh tính đến ngày đó | Trả gốc rồi đảo ở tháng sau: ngày trước đảo vẫn thấy khoản đã trả | `V13_ReversedRepayment_…` |

Mọi phép tính dùng `decimal`; giao diện gửi chuỗi số chuẩn. Ô số lượng gõ "1.500" được hỏi lại là 1,5 hay 1 500 trước khi lưu.
