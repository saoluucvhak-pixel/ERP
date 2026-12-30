# Khóa đổi, bỏ hợp đồng của đơn đã phát sinh (mục 38 của khảo sát) — 30/12/2026

Anh giao làm tiếp các mục khảo sát còn lại ngày 30/12/2026. Không migration, không quyền mới, không đổi định khoản, số dư, chứng từ đã ghi sổ. Test chỉ dùng số liệu giả.

| Ca | Trước | Sau | Test |
|---|---|---|---|
| Đơn mua theo hợp đồng A đã nhận 4/10, thu hồi xác nhận rồi đổi sang hợp đồng B | Lưu được: phần đã nhận và phiếu cũ chuyển theo sang B, A nhả hạn mức | Từ chối `ORDER_MISMATCH`, báo đơn đã có chứng từ theo hợp đồng A | `TradeTests.Order_WithPostedReceipt_CannotMoveToAnotherContract_OrDropIt` (đỏ trên mã cũ) |
| Như trên nhưng bỏ trống hợp đồng | Lưu được, đơn rời hợp đồng | Từ chối như trên | cùng test |
| Đơn đã nhận, giữ hợp đồng A, giảm 10 còn 8 | Được | Vẫn được (phần chưa thực hiện) | cùng test |
| Đơn nháp chưa phát sinh đổi A sang B | Được | Vẫn được | cùng test |
| Đơn cũ chưa gắn hợp đồng, đã nhận 4, gán vào hợp đồng cam kết 5 | Được | Vẫn được, vẫn kiểm cam kết (10 vượt 5 bị chặn, 5 thì gán được) | `TradeTests.LegacyOrder_WithReceipt_CanStillBeLinkedToAContract_WithinItsLimit` |

"Đã phát sinh" dùng đúng tập chứng từ của `CheckAgainstUsed`: phiếu kho nháp hoặc đã ghi sổ, lệnh xuất bán chưa hủy, biên bản nghiệm thu chưa từ chối, hóa đơn thường nháp hoặc đã ghi sổ.

## Cần biết khi dùng

- Muốn chuyển đơn đã phát sinh sang hợp đồng khác: hủy hoặc trả lại các chứng từ đã thực hiện trước, hoặc đóng đơn rồi lập đơn mới theo hợp đồng đúng.
- Chưa có nghiệp vụ chuyển hợp đồng riêng có duyệt (khảo sát có nêu): chờ anh quyết có cần không.
