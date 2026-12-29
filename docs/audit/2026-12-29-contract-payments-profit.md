# Mốc hợp đồng từ chứng từ thu chi, lãi lỗ theo hợp đồng (migration Phase73) — 29/12/2026

Chị duyệt ngày 29/12/2026: mốc thanh toán lấy số từ chứng từ thu chi thật; phân bổ chi phí chung có lựa chọn tiêu thức. Lãi lỗ theo hợp đồng là báo cáo quản trị, không sinh bút toán. Không đổi định khoản, số dư, chứng từ đã ghi sổ.

| Quyết định | Trước | Sau | Test |
|---|---|---|---|
| 24: mốc thanh toán | Số đã thu chi nhập tay, không gắn phiếu, không biết phiếu đã đảo | Nhập số chứng từ đã ghi sổ: số tiền lấy từ dòng công nợ đúng đối tác (Có phải thu với hợp đồng bán, Nợ phải trả với hợp đồng mua; nguyên tệ khi hợp đồng ngoại tệ), ngày là ngày ghi sổ; một phiếu chia nhiều mốc, không vượt số của phiếu; phiếu bị đảo thì lần đó không còn tính. Số nhập tay vẫn được nhưng hiện "chưa xác minh" | `TradeTests.Milestone_FromPostedReceipt_…` |
| 25: lãi lỗ theo hợp đồng | Chưa có | Doanh thu, giá vốn (gồm điều chỉnh sau bán) theo hóa đơn bán đã ghi sổ có đơn gắn hợp đồng; chi phí chung là tổng Nợ − Có của tài khoản chọn và tài khoản con, chia theo doanh thu thuần, sản lượng cùng đơn vị, giá vốn, hoặc trọng số nhập tay (giờ công); mẫu số bằng 0 hay khác đơn vị thì để chờ | `TradeTests.ContractProfit_…` |
| 26: dữ liệu cũ | — | Đơn chỉ có số hợp đồng gõ tay vào danh sách chờ gán tay; doanh thu không có đơn gắn hợp đồng cộng vào dòng "Chưa gắn hợp đồng", không gán theo đối tác | `TradeTests.ContractProfit_…` |

Migration `Phase73ContractPaymentVoucher`: cột `contract_milestone_payments.voucher_id`, chỉ mục, khóa ngoại tới `vouchers`. Cấu hình bảng này trước đây nằm trong phần chỉ dành cho SQLite nên PostgreSQL thiếu chỉ mục, khóa ngoại và độ dài 500 của ghi chú, lý do hủy; migration PostgreSQL bổ sung luôn các phần đó. SQLite nâng, hạ về Phase72, nâng lại đạt.

## Cần biết khi dùng

- Số đã thanh toán lưu trên mốc chỉ tính lại khi ghi nhận hoặc hủy một lần thanh toán; màn hợp đồng tính lại khi phiếu đã gắn bị đảo. Cảnh báo, lịch thanh toán đọc số lưu nên có thể chậm tới lần ghi nhận kế tiếp.
- Lãi lỗ theo hợp đồng mới có hợp đồng bán; chi phí trực tiếp của hợp đồng (mua hàng, dịch vụ thuê ngoài gắn hợp đồng) chưa tập hợp riêng; dòng dịch vụ không qua kho có giá vốn 0 và được đếm riêng.
- Màn Hợp đồng bán có phần "Lãi lỗ theo hợp đồng" (chọn ngày, tài khoản chi phí chung, tiêu thức).
