# Chi phí mua phát sinh sau khi vật tư đã xuất: ghi theo nơi nhận hàng — 30/12/2026

Anh duyệt phương án B ngày 30/12/2026, thay quyết định 15/10/2026 cho phần đã xuất vào sản xuất, sửa chữa. Không migration (dùng cột `issue_cost_adjustments.account_id` có từ Phase74). Test chỉ dùng số liệu giả.

| Ca | Trước | Sau | Test |
|---|---|---|---|
| Hóa đơn mua lệch giá +100.000; 40 kg đã xuất cho lệnh đang chạy, 20 kg đã bán, 40 kg còn tồn | 60.000 vào giá vốn, giá thành lệnh không đổi | 40.000 tồn kho, 40.000 Nợ dở dang của lệnh (thẻ giá thành cộng đúng số đó), 20.000 giá vốn; hộp xác nhận nêu từng tài khoản | `TradeTests.PriceDifference_OfMaterialIssuedToARunningOrder_GoesIntoTheOrder_AndBlocksReversalOnceTheOrderIsDone` |
| Đảo hóa đơn đó sau khi lệnh hoàn thành | Đảo được | Chặn, nêu số lệnh (đảo sẽ ghi Có dở dang của lệnh đã chốt giá thành, cùng quy tắc 24/10/2026) | cùng test |
| Đảo khi lệnh còn chạy | — | Đảo được; dở dang và thẻ giá thành về như trước | `TradeTests.ReversingThePriceDifference_WhileTheOrderRuns_TakesItBackOutOfTheOrder` |
| Chiết khấu thương mại mua 2% ghi bằng chứng từ, 40 kg đã vào lệnh đang chạy | 40.000 vào tài khoản chiết khấu (giảm giá vốn) | 40.000 ghi giảm dở dang của lệnh; đảo sau khi lệnh hoàn thành bị chặn | `TradeTests.PurchaseRebateVoucher_OfMaterialInARunningOrder_LowersTheOrderCost` |

## Quy tắc nơi nhận

Theo tài khoản đã nhận hàng trên dòng phiếu xuất (hàng chuyển kho thì theo tiếp ở kho nhận):

- Lệnh sản xuất còn chạy: dở dang của lệnh (thẻ giá thành, phần trả lại được, hoàn thành lệnh đều tính).
- Phiếu xuất cho sửa chữa tài sản: chi phí của phiếu sửa chữa.
- Hàng đã bán: giá vốn. Riêng chiết khấu thương mại mua ghi bằng chứng từ: tài khoản chiết khấu như trước.
- Về giá vốn (hoặc tài khoản chiết khấu) kèm lý do: hàng đã trả nhà cung cấp, lệnh đã hoàn thành hoặc đóng, kỳ giá thành đã chốt, hàng đã thành tài sản hoặc công cụ dụng cụ (nguyên giá thẻ không tự đổi theo).

Áp dụng cho: chênh giá hóa đơn mua so với phiếu nhập, hóa đơn điều chỉnh tăng, giảm giá hàng mua, chiết khấu thương mại mua ghi bằng chứng từ (cả bổ sung, thu hồi). Phân bổ chi phí mua đã theo quy tắc này từ Đợt 1 (29/12/2026); phần ngoại lệ tài sản chưa thêm vào phân bổ chi phí mua để không đụng PR 214 đang mở.

## Cần biết khi dùng

- Chỉ chứng từ ghi sổ từ bản này. Chứng từ cũ giữ nguyên định khoản. Bảng kê chiết khấu lập trước bản này (chưa ghi nơi nhận) vẫn ghi cả phần đã xuất vào tài khoản chiết khấu.
- Chứng từ chiết khấu lập nháp xong mà lệnh hoàn thành trước khi ghi sổ: không ghi sổ được, hủy rồi lập lại.
- Đảo chứng từ nguồn khi lệnh nhận phần đó đã hoàn thành, hoặc kỳ giá thành đã chốt: bị chặn. Mở lại lệnh rồi đảo, hoặc lập hóa đơn, chứng từ điều chỉnh.
- Điều kiện chặn điều chỉnh chiết khấu (bổ sung, thu hồi) khi vật tư đã vào sản xuất, sửa chữa vẫn giữ như cũ.
