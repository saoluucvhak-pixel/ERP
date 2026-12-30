# Tỷ lệ thực hiện hợp đồng theo từng dòng (mục 40 của khảo sát) — 30/12/2026

Anh giao ngày 30/12/2026. Không migration, không quyền mới, không đổi định khoản, số dư hay cách kiểm hạn mức (đơn nháp vẫn giữ chỗ như cũ). Test chỉ dùng số liệu giả.

| Ca | Trước | Sau | Test |
|---|---|---|---|
| Hợp đồng khung số lượng: phụ gia 100 kg đã đặt 50, bu lông 50 cái đã đặt 46 | Tỷ lệ chung (50 + 46) / 150 = 64%, cộng kg với cái; không cảnh báo hạn mức | Tỷ lệ chung để trống; danh sách hiện "dòng cao nhất 92"; cảnh báo "có dòng hàng đã dùng 92%" | `TradeTests.QuantityContract_MixedUnits_ShowsProgressPerLine_AndWarnsOnTheFullestLine` |
| Cùng hợp đồng, mỗi dòng | Chỉ có Đã đặt (gồm nháp), Còn lại, % | Thêm Trong đó nháp, Đã xác nhận, Đã nhận / giao (phiếu kho đã ghi sổ; dịch vụ theo nghiệm thu đã xác nhận), Đã lập hóa đơn (hóa đơn đã ghi sổ trừ hàng trả lại); đơn hủy không tính | cùng test |
| Hai dòng cùng đơn vị kg, một dòng đặt 95/100 | Tỷ lệ chung 47,5%, không cảnh báo | Tỷ lệ chung giữ 47,5%; dòng cao nhất 95% nên có cảnh báo | `TradeTests.QuantityContract_SameUnit_KeepsTheOverallPercent` |

## Cần biết khi dùng

- Hạn mức hợp đồng khung số lượng kiểm theo từng dòng, nên cảnh báo và nút lọc "Dùng ≥ 90% hạn mức" nay xét dòng dùng nhiều nhất.
- Cột Đã lập hóa đơn của dòng dịch vụ đọc số lượng kho của dòng hóa đơn, nên dịch vụ đang hiện 0; số tiền hóa đơn vẫn đúng ở màn đơn hàng.
- API: `ContractLineView` thêm `draftQty`, `confirmedQty`, `deliveredQty`, `invoicedQty`; `ContractRow` thêm `maxLinePercent`. Trường cũ giữ nguyên tên, `percentDone` của hợp đồng khác đơn vị nay là `null`.
