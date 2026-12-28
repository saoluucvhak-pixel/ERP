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

# Giai đoạn 2: danh mục và thiết lập (28/12/2026)

Chị duyệt 28/12/2026 hai đề xuất: danh mục đơn vị tính và bảng tỷ giá. Bộ phận, trung tâm chi phí đã có ở PR 181 (`CostCenter`), không làm lại ở đây. Migration `Phase63UnitsFxQuotes` (SQLite và PostgreSQL), đặt số 63 để không trùng Phase61, Phase62 của PR 180, 181.

## Đã làm

1. **Đơn vị tính** (Danh mục → Kho, vật tư → Đơn vị tính; `UnitService`, bảng `units_of_measure`). Mã không trùng trong công ty kể cả chỉ khác hoa thường, dấu; mã không đổi sau khi lập; tên sửa được; ngừng dùng, dùng lại; mỗi thao tác ghi nhật ký. Công ty đã khai danh mục thì vật tư mới, vật tư đổi đơn vị chính hoặc đơn vị quy đổi phải dùng mã đang dùng trong danh mục (gõ "Tấn" được đưa về "tấn"); chưa khai thì như cũ. Bảng các cách ghi đơn vị trên vật tư đọc giống nhau hoặc chưa có trong danh mục; phần mềm không tự gộp, người dùng chọn đơn vị đích và xác nhận từng cách ghi (chỉ đổi chữ, không đổi số lượng, hệ số). Hệ số quy đổi vẫn theo từng vật tư: cùng mã "thùng", hàng A 12 cái, hàng B 24 cái. BDMT theo độ khô để riêng như trước.
2. **Tiền tệ và tỷ giá** (Ngoại tệ → Bảng tỷ giá, có lối vào ở Danh mục; `FxQuoteService`, bảng `fx_quotes`). Tỷ giá theo loại tiền, ngày, nguồn (ngân hàng), loại (mua, bán, chuyển khoản, trung tâm). Hóa đơn bán gợi ý tỷ giá mua, hóa đơn mua gợi ý tỷ giá bán, lấy ngày công bố gần nhất không sau ngày hóa đơn; người lập bấm Dùng hoặc tự nhập. Không có tỷ giá đúng loại thì không gợi ý, không lấy loại khác thay. Chứng từ lưu tỷ giá riêng nên sửa, xóa dòng ở bảng không đổi chứng từ đã lập. Quản trị hệ thống thêm được loại tiền mới (`POST /api/currencies`, mã ISO 3 chữ).
3. **Tình trạng tích hợp** (Quản trị, chỉ quản trị hệ thống): môi trường dữ liệu thật hay thử nghiệm, hóa đơn điện tử (nhà cung cấp, giả lập hay thật, hóa đơn bị từ chối, đang chờ, chưa ghi sổ), sao lưu tự động, truy cập từ xa và chứng chỉ; mỗi dòng có trạng thái, thời điểm, lỗi và nút mở đúng nơi sửa. Chỉ đọc, không lộ mật khẩu.

Không đổi định khoản, số dư, phương pháp thuế, giá xuất kho. Không quyền mới (dùng `catalog.manage`, quản trị hệ thống).

## Còn lại của giai đoạn 2

- Nhập lô đơn vị tính, tỷ giá từ Excel; lịch sử từng dòng tỷ giá ngoài nhật ký chung.
- Một vật tư nhiều đơn vị quy đổi (thùng và lốc); nhập chứng từ theo đơn vị quy đổi.
- ~~Dùng bảng tỷ giá cho dự báo dòng tiền (`CurrentRates`) và cho đánh giá lại cuối kỳ~~: chị duyệt 28/12/2026, làm ở phần dưới.
- Khởi tạo theo phân hệ (trạng thái cấu hình, người phụ trách), xem trước màn theo vai trò: chưa làm.

# Đánh giá lại ngoại tệ và dự báo lấy tỷ giá từ bảng tỷ giá (28/12/2026)

Chị duyệt bốn điểm ngày 28/12/2026, ngân hàng mặc định chọn trong app. Migration `Phase64FxQuoteBank` (thêm cột `Company.FxQuoteBank`, SQLite và PostgreSQL).

| Điểm | Cách làm | Bằng chứng |
|---|---|---|
| Loại tỷ giá | Số dư Nợ (tiền, phải thu) điền tỷ giá mua, số dư Có (phải trả) điền tỷ giá bán. Thiếu một loại thì để trống, không lấy loại kia thay. | `FxQuoteService.RevaluationRatesAsync`, `FxQuoteRevaluationTests` |
| Ngân hàng | Thiết lập "Ngân hàng lấy tỷ giá" trong Bảng tỷ giá (quyền thiết lập hệ thống, có nhật ký). Chưa chọn thì chỉ lấy khi ngày đó bảng có đúng một ngân hàng. Tiền gửi (chế độ cho tỷ giá riêng, TT99) điền tỷ giá mua của ngân hàng mở tài khoản, nối tên ngân hàng không phân biệt dấu, hoa thường. | `SetBankAsync`, `SameBank` |
| Ngày chưa có tỷ giá | Lấy ngày công bố gần nhất trước đó và hiện cảnh báo ghi rõ ngày đã lấy. | `Pick` |
| Dự báo | `CurrentRates` ưu tiên bảng tỷ giá (phải thu theo mua, phải trả theo bán của ngân hàng mặc định), chỉ khi có cả hai; không có thì như cũ. | `CurrentRateService.cs` |

Không đổi: tài khoản hạch toán chênh lệch (TT99 ghi thuần vào 515/635, TT133 qua 413), không tự hoàn nhập đầu kỳ sau, hủy bằng chức năng hủy lần đánh giá. Tỷ giá điền sẵn vẫn sửa được trước khi ghi sổ; nguồn tỷ giá tự ghi ngân hàng và ngày đã lấy. Lần đánh giá đã ghi sổ giữ tỷ giá đã lưu.

Lưu ý: TT99 (TK 413 mục 1.5.1) nói tiền gửi dùng tỷ giá mua bán chuyển khoản trung bình của ngân hàng mở tài khoản. Theo điểm chị duyệt, phần mềm điền tỷ giá mua; người làm sửa được nếu cần dùng tỷ giá trung bình.
