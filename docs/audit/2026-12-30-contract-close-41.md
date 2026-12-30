# Bảng tồn đọng khi thanh lý hợp đồng (mục 41 của khảo sát) — 30/12/2026

Anh giao ngày 30/12/2026. Không migration, không thêm quyền (dùng quyền duyệt chứng từ `voucher.approve` sẵn có), không đổi định khoản, số dư, đơn hay chứng từ. Test chỉ dùng số liệu giả.

| Ca | Trước | Sau | Test |
|---|---|---|---|
| Hợp đồng mua còn đơn mở, còn 4 chưa nhận, 6 đã nhận chưa có hóa đơn | Bấm thanh lý là chuyển thẳng sang Hoàn tất | Màn thanh lý liệt kê 3 việc dở; thanh lý cần quyền duyệt và lý do, bảng tồn đọng ghi nhật ký `contract.complete_outstanding` | `TradeTests.ContractClose_ListsWhatIsLeft_AndNeedsApproverAndReason_UntilDone` |
| Đơn đã đóng, hóa đơn 660 chưa trả | Như trên | Còn một việc "Hóa đơn … còn phải trả 660"; thanh lý xong hóa đơn vẫn còn nợ 660 | cùng test |
| Hợp đồng bán còn 2 đơn nháp, 2 mốc chưa thu | Người lập thanh lý được | Người lập bị từ chối (thiếu lý do, rồi thiếu quyền); người duyệt thanh lý được, đơn nháp vẫn là nháp | `ContractTests.Contract_Lifecycle_…` (đổi kỳ vọng theo mục 41) |
| Hợp đồng không còn việc dở | Người lập thanh lý được | Như cũ, không cần lý do | `TradeTests.ContractClose_WithNothingLeft_NeedsNoReasonOrApprover` |

Việc dở gồm: đơn nháp hoặc đã xác nhận chưa đóng; phiếu kho nháp của đơn; hàng chưa nhận / giao của đơn đã xác nhận (dịch vụ tính nghiệm thu đã xác nhận); hàng đã nhận / giao chưa lập hóa đơn (trừ hàng trả lại); hóa đơn thường còn phải thu / phải trả; mốc thanh toán chưa đủ. API `GET /api/contracts/{id}/close-check` (chỉ đọc).

## Cần biết khi dùng

- Thanh lý không đóng đơn, không xóa công nợ: đơn mở vẫn mở, hóa đơn còn nợ vẫn theo dõi ở công nợ như cũ.
- Chi phí chưa về (hàng về chưa có hóa đơn) nằm ở dòng "đã nhận chưa lập hóa đơn". Chi phí khác chưa về chưa xét được vì chưa có chi phí gắn hợp đồng.
