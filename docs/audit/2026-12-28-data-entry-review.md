# Rà soát nhập liệu, đợt 1: chống sai số liệu (28/12/2026)

Theo `ERP-Quy-trinh-prompt.md` và báo cáo `ERP-Quy-trinh.md` (bản 66d2e79). Đọc lại trên main `d34c47f` (đã có PR 176). Chị dặn làm tiếp đến khi PR mở, CI đạt và gộp main, nên lượt đọc không dừng chờ duyệt. Chỉ dùng số liệu giả.

## Bảng bằng chứng (P0)

| Phân hệ | Tác vụ | Vai trò, quyền | Đường vào | Giao diện | API | Trường nhập | Kiểm tra | Bảng lưu | Bút toán | Báo cáo | Khoảng trống tìm thấy (đã kiểm chứng) | Ưu tiên | Test |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Mua, Bán | Sửa dự thảo hợp đồng | `invoice.document` | Hợp đồng → Sửa dự thảo | `Contracts.tsx` | `PUT /api/contracts/{id}` | tên, đối tác, ngày, loại tiền, tỷ giá, ngày ký, tiền thuế, dòng, mốc | `ContractService.ApplyAsync` | `Contracts`, `ContractLines`, `ContractMilestones` | không | tiến độ, chênh giá, mốc | (1) lưu sửa dự thảo luôn lỗi "Dữ liệu đã bị người khác thay đổi" vì dòng, mốc mới bị EF cập nhật thay vì thêm; (2) màn không gửi loại tiền, tỷ giá, ngày ký, tiền thuế nên máy chủ ghi về VND, 1, trống, 0; (3) ghi chú dòng và % mốc cũng mất; (4) không kiểm phiên bản khi hai người cùng sửa | P0 | `ContractTests.DraftEdit_*` (mua, bán), `contractform.test.ts` |
| Mua, Bán | Lập đơn mới, đơn kế thừa hợp đồng | `invoice.document` | Đơn hàng; Hợp đồng → Lập đơn hàng | `Orders.tsx` | `POST/PUT /api/orders` | ngày giao dự kiến, loại tiền, chiết khấu % | `OrderService.BuildAsync`, `ContractControl` | `TradeOrders`, `TradeOrderLines` | không | tiến độ đơn | (1) không có ô ngày giao, loại tiền, chiết khấu trên đơn mới; (2) đơn kế thừa hợp đồng USD vẫn lưu được thành đơn VND; (3) dòng có thể giảm giá lần hai trên giá hợp đồng đã trừ chiết khấu; (4) ngày đơn ngoài hiệu lực chỉ báo khi máy chủ từ chối | P0 | `ContractTests.CallOff_*`, `ordercontract.test.ts` |
| Mua, Bán | Chọn loại tiền | mọi người dùng đã đăng nhập | Hóa đơn, Hợp đồng, Đơn hàng | `Trade.tsx` 236 | (mới) `GET /api/currencies` | loại tiền | máy chủ kiểm mã có trong `Currencies` | `Currencies` | không | không | danh sách loại tiền viết cứng ở `Trade.tsx` | P0 | build, test web |
| Bán | Ghi nhận hóa đơn đã phát hành bên ngoài | `einvoice.issue` + `voucher.post` | Hóa đơn bán, dòng đã ghi sổ | `Trade.tsx` | `POST /api/einvoice/invoices/{id}/register-external`, (mới) `GET /api/einvoice/linked` | chứng cứ ≥ 10 ký tự | `EInvoiceIssueService.RegisterExternalAsync` | `EInvoiceDocuments`, nhật ký | không (không phát hành, không ghi sổ lại) | màn Hóa đơn điện tử | chưa có nút trên web; máy chủ nhận cả hóa đơn ký hiệu, số trống | P0 | `TradeTests.EInvoice29_*` (bấm hai lần, liên kết) |
| Báo cáo | Kiểm tra bộ báo cáo năm | `report.view` | Báo cáo theo mẫu → Bộ mẫu đi kèm | `ReportEngine.tsx` | `POST /api/report-library/package-check` | ngày, mã mẫu | `ReportLibraryService.CheckAsync` | không ghi | không | — | API có, chưa có nút | P1 | build, test web |
| Tổng hợp | Nhập gói chứng từ JSON | `voucher.*` | — | — | `POST /api/exchange/journal-vouchers` | gói JSON | kiểm trước khi ghi (`commit=false`) | chứng từ | có | — | chưa thấy người dùng thực cần; Excel/CSV là luồng khác. Chưa làm giao diện | — | — |

## Đã sửa

1. **Hợp đồng.** `ContractInput`: loại tiền, tỷ giá, tiền thuế, ngày ký để trống là giữ nguyên khi sửa, mặc định khi lập; xóa ngày ký bằng `ClearSignedDate`. Hợp đồng VND phải có tỷ giá 1, ngoại tệ lập mới phải có tỷ giá; ngày ký không sau hạn. `PUT ?version=` từ chối bản sửa của phiên bản cũ. Dòng, mốc mới khai là thêm mới nên lưu sửa dự thảo không còn lỗi. Màn có ô Ngày ký, Loại tiền, Tỷ giá, Tiền thuế; mở dự thảo nạp đủ cả ghi chú dòng, % mốc.
2. **Đơn hàng.** Màn có ô Ngày giao dự kiến, Loại tiền, cột Chiết khấu %. Chọn hợp đồng thì lấy loại tiền của hợp đồng (ô bị khóa). Báo trước khi lưu, và máy chủ chặn lại: khác loại tiền với hợp đồng, ngày đơn ngoài hiệu lực, chiết khấu trên dòng mà giá hợp đồng đã trừ chiết khấu. 4 × 100 giảm 10% ra 360 trước thuế; theo hợp đồng giảm 10% thì giá thuần 90, 4 × 90 = 360.
3. **Loại tiền.** `GET /api/currencies` từ danh mục của phần mềm; Hợp đồng, Đơn hàng, Hóa đơn dùng chung `useCurrencies`.
4. **Hóa đơn bán đã phát hành bên ngoài.** Nút "Ghi nhận đã phát hành bên ngoài" chỉ hiện với hóa đơn bán thường đã ghi sổ, có ký hiệu và số thật, chưa có bản ghi điện tử, người dùng có đủ hai quyền. Hỏi xác nhận ký hiệu, số và chứng cứ. Bấm hai lần thì lần sau bị từ chối.
5. **Bộ báo cáo.** Nút "Kiểm tra bộ báo cáo" ở phần bộ mẫu đi kèm: mẫu đã có cùng mẫu đang chọn còn thiếu gì. Chỉ đọc.

Không đổi định khoản, số dư, phương pháp thuế, giá xuất kho. Không migration, không quyền mới.

## Giả thuyết chưa kiểm chứng, việc còn lại

- Bấm "Ghi nhận" cùng lúc từ hai máy trên PostgreSQL: chưa có chỉ mục duy nhất theo hóa đơn ở `EInvoiceDocuments`; mỗi giao dịch giữ khóa ghi chung nên khả năng trùng thấp, chưa thử.
- Hợp đồng giá theo BDMT nhưng lượng theo MT: chưa quy đổi (đã nêu ở PR 182).
- Giai đoạn 2 (danh mục Bộ phận, Trung tâm chi phí, Đơn vị tính, Tiền tệ và tỷ giá; đơn vị phụ theo vật tư; khởi tạo theo phân hệ; tình trạng tích hợp; lối tắt hợp đồng ở LAUNCHER) và giai đoạn 3 (lịch sử lô nhập, đối chiếu số dư ban đầu, bảng phụ thuộc cuối kỳ, kiểm thử xuyên suốt) chưa làm: mỗi phần cần migration và quyết định nghiệp vụ riêng, làm ở các PR sau.
- Chưa chạy giao diện với từng vai trò thực tế, màn hẹp, chế độ sáng tối; chưa có ảnh màn hình.
