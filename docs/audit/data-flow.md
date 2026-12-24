# Bản đồ dữ liệu giữa các màn — 22/12/2026

Lập theo `PROMPT_TONG_THE_HAK_ERP_CODEX.md` (mục 1, 3, 6, 8). Mô tả mã nguồn ở nhánh của đợt này, kiểm bằng **dữ liệu giả**; chưa đối chiếu dữ liệu thật (`AWAITING_REAL_DATA_VALIDATION`).
Kết quả kiểm thử và ma trận mã việc: `2026-12-22-data-flow-test-report.md`.

## Nguyên tắc

- Màn đi chỉ gửi **khóa** của nguồn (`SourceRef` trong `web/src/navIntents.ts`), không gửi số liệu. Màn đích tự tải lại nguồn theo phiên, công ty, quyền hiện tại.
- Ba loại ý định tách riêng: `open` mở đúng một hồ sơ, `from` lập chứng từ mới từ nguồn, `list` mở danh sách đã lọc. Người dùng từ chối rời màn thì ý định bị bỏ, không hiện lại ở lần mở sau.
- Đổi hoặc bỏ nguồn chỉ xóa phần **nguồn đã điền**; ô người dùng tự gõ được giữ (`web/src/autofill.ts`).
- Số còn lại do máy chủ tính, và máy chủ kiểm lại trong giao dịch khi lưu, duyệt và ghi sổ. Màn hình chỉ báo sớm.
- Điều hướng **không** tạo, duyệt hay ghi sổ chứng từ nào.

## Các đường chuyển nguồn

"Gõ/chọn lại" đếm số ô bắt buộc mà dữ liệu đã có ở chứng từ nguồn nhưng người dùng vẫn phải gõ hoặc chọn, với chứng từ một dòng. Số "trước" đếm từ mã form ở bản `e8bd09f`; số "sau" được ca E2E kiểm (màn đích có sẵn giá trị trước khi người dùng nhập).

| Màn đi → màn đến | Khóa | Tự điền | Nhập mới / được sửa | Kiểm số còn lại | Hủy / đảo nguồn | Quyền | Gõ/chọn lại trước → sau | Test |
|---|---|---|---|---|---|---|---|---|
| Hợp đồng → Đơn hàng | `contractId` | Hợp đồng, đối tác, vật tư, lượng còn lại, giá sau chiết khấu, thuế suất | Ngày, diễn giải; được giảm lượng | `ContractControl` chặn vượt cam kết | Hợp đồng hết hiệu lực: không còn trong danh sách, máy chủ từ chối | `invoice.document` | 4 → 0 (hợp đồng, vật tư, lượng, thuế) | chain: Mục 3 |
| Đơn hàng → Phiếu kho | `orderId` + dòng | Loại phiếu, đối tượng, vật tư, lượng còn nhận/giao, TK đối ứng theo vai trò, dòng đơn; phiếu nhập thêm giá trị tạm tính | Kho, ngày, lượng thực | `GET /orders/deliverable`, `CheckStockAgainstOrderAsync` (tính cả phiếu nháp, dung sai) | Hủy nháp hoặc đảo phiếu: lượng mở lại | `stock.document` | 6 → 0 (phiếu nhập 7 → 0) | chain; `Deliverable_MatchesTheLimit…` |
| Phiếu kho → Hóa đơn | `stockDocumentId` + dòng | Đối tượng, dòng phiếu, lượng chưa lập hóa đơn, đơn giá, thuế suất theo đơn; BDMT khi đã đo | Ký hiệu, số, ngày hóa đơn; được lập một phần | `GET /invoices/sources`, kiểm lại khi lập và khi ghi sổ | Hủy nháp hoặc đảo hóa đơn: lượng mở lại; phiếu đảo: hết là nguồn | `invoice.document` | 4 → 0 (đối tượng, dòng phiếu, giá, thuế) | handoff: Mục 2; `InvoiceSources_*` |
| Nghiệm thu dịch vụ → Hóa đơn | `orderId` + dòng | Đối tượng, lượng đã nghiệm thu chưa lập hóa đơn, giá, thuế | Ký hiệu, số, ngày | `ServiceAcceptanceService` | Hủy nghiệm thu: giảm phạm vi | `invoice.document` | đã có từ trước | `Acceptance32_Service100…` |
| Công nợ / hàng chờ thu → Phiếu thu, chi | `journalLineId` (nhiều khoản) | Loại phiếu, nghiệp vụ, đối tượng, khoản nợ, số còn lại | TK tiền, ngày; được giảm số tiền | `GET /documents/open-items`, trừ cả phiếu đang chờ ghi sổ | Đảo phiếu: khoản mở lại | `cash.document / bank.document` | 4 → 0 | chain; handoff: P1-05 |
| Công nợ ngoại tệ → Thu/chi ngoại tệ | `journalLineId`, tài khoản, đối tượng | TK công nợ, đối tượng, khoản đã chọn, nguyên tệ còn lại | TK tiền, tỷ giá, ngày | `FxPaymentService`; so lại số đã xem trước (409 nếu lệch) | Đảo lần thu: mở lại đúng phần đó | `voucher.create` | 3 → 0 | groups: 6.3; `ForeignReceivable_TwoPartials…` |
| Đề nghị tài sản đã duyệt → Thẻ | `requestId` | Tên, loại | Mã, tài khoản, thời gian, nguồn nguyên giá do người dùng chọn | `CreateAssetAsync`: lập thẻ và gắn đề nghị trong một giao dịch | Hủy thẻ theo quy tắc hiện hành | `asset.manage` | 3 → 0 (tên, loại, bước gắn riêng) | groups: 6.8; `AssetCard_FromApprovedRequest…` |
| Số dư đầu kỳ → Thẻ tài sản đầu kỳ | Số OPB | Chọn từ chứng từ OPB đã ghi sổ, thấy ngày và nguyên giá còn gán | Tệp thẻ | `GET /import/opening-vouchers` | OPB đảo: không còn trong danh sách | `asset.manage` | 1 → 0 | groups: 6.13 |
| Danh mục cần đặt → Đơn mua | `itemId` | Vật tư, lượng đề xuất, giá và NCC gần nhất | Lượng, giá, NCC | Hiện "đã đặt chưa nhận" kèm đơn; **không** tự trừ | Đơn hủy: hết tính là đang về | `invoice.document` | đã có từ trước | groups: 6.4; `Supplier_Approval…` |
| Bảng lương → Lệnh chi | `journalLineId` | Người nhận, số còn phải trả | Tài khoản chi | `PayrollPaymentService` | Lệnh hủy: dòng tự do lại | như SEC-02 | đã có từ trước | `PayrollQueue…` |

## Mở đúng hồ sơ và đúng danh sách

| Màn đi | Mở | Ghi chú |
|---|---|---|
| Hồ sơ đơn hàng, lệnh sản xuất, Việc cần làm | Đúng chứng từ theo ID | Kể cả bản ghi ngoài trang đầu. Phiếu thu gộp nhiều hóa đơn của một đơn hiện **một dòng, đúng tổng** |
| Báo cáo theo mẫu: chi tiết chỉ tiêu | Sổ chi tiết đúng tài khoản, đúng kỳ | Quay lại thì mẫu, kỳ và chỉ tiêu còn mở |
| Tổng quan: kết quả kinh doanh | Báo cáo theo mẫu, đúng mẫu B02 và đúng kỳ | Quay lại giữ góc nhìn niên độ hoặc dương lịch |
| Tổng quan: nháp, chờ duyệt, chờ ghi sổ | Danh sách đã lọc, đúng bằng số đếm | |
| Tổng quan: Phải thu / Phải trả | Công nợ phải thu / phải trả | Trước đây "Phải thu" mở nhầm công nợ phải trả |
| Bảng kiểm đóng kỳ | Danh sách đúng kỳ, đúng trạng thái | |
| Sau khi lập chứng từ (kết chuyển, lương, tạm ứng, kiểm quỹ…) | Nút "Mở <số>" | Theo ID máy chủ trả về |

## Kết quả gắn với điều kiện

`web/src/fresh.ts` gắn kết quả với đúng bộ điều kiện đã tải. Đổi kỳ, tài khoản, đối tượng, tệp hoặc tỷ giá thì bảng, tổng, nút xuất, in và thao tác biến mất ngay; phản hồi về muộn bị bỏ. Chốt báo cáo và lập chứng từ ngoại tệ còn được máy chủ so lại với số đang xem trong cùng giao dịch.
Áp cho: Báo cáo theo mẫu, Nhập dữ liệu, Công nợ, Ngân hàng, Ngoại tệ, Thuế GTGT, Sổ nhật ký đặc biệt, Phân tích, Nhóm, Chiết khấu, Bảo trì, Lương, Vay, Tài sản.

## Bổ sung 23/12/2026 (prompt V13)

| Màn đi → màn đến | Khóa | Kiểm lại ở máy chủ | Test |
|---|---|---|---|
| Phần đã giữ hàng → Phiếu xuất (LT31) | `reservationId` | Đúng kho đã giữ; xuất từ kho khác không trừ phần giữ của kho này | v13 LT31; `V13_Lt31…` |
| Khoản phải thu → Đề nghị xóa nợ (LT33) | `journalLineId` | Số mở khi lập, duyệt và khi sinh chứng từ | v13 LT33; `V13_Lt33…` |
| Hóa đơn gốc → Trả hàng (LT26) | Dòng hóa đơn + dòng phiếu kho | Cặp dòng cùng hàng, cùng hóa đơn, lượng còn trả được | v13 LT26; `V13_Lt26…` |
| Lệnh chi → Tệp chuyển tiền (LT22) | ID lệnh | Lệnh đã duyệt, chưa đổi tài khoản thụ hưởng; đánh dấu lần xuất lại | `V13_Lt22…` |
| Vốn góp → Nghị quyết chia (LT21) | Ngày chốt | Chỉ vốn đã ghi sổ tại ngày chốt | `V13_Lt21…` |
| Chấm giờ → Nghiệm thu (LT32) | Tập dòng giờ đã xem | Đúng tập giờ đã xem trước | `V13_Lt32…` |
| Phải thu ↔ phải trả cùng đối tác (CN04) | Hai `journalLineId` | Số mở từng khoản, đúng đối tượng và loại tiền | v13 CN04; `OffsettingReceivableAgainstPayable…` |

Hàng chờ theo đơn (`OrderFlowService.WorklistAsync`) nạp theo lô 100 đơn; hồ sơ từng đơn và hàng chờ dùng chung một phép tính nên không lệch nhau (`OrderWorklist_LoadsInBatches…`).

## Bổ sung 24/12/2026 (prompt V13.5)

| Đường đi | Dữ liệu mang theo | Kiểm tra ở máy chủ |
|---|---|---|
| Danh sách → Sửa nháp (đơn hàng, phiếu kho, hóa đơn) | ID, phiên bản; dòng nguồn tải lại với tham số `editing` | Phiên bản, trạng thái, lượng còn lại trừ chính nháp đang sửa |
| Danh sách → Nhân bản | Nội dung nháp, không có số hóa đơn, liên kết, phân bổ | Như lập mới |
| Đơn đã xác nhận → Thu hồi để sửa | ID, phiên bản, lý do | Không giảm dưới lượng đã giao; giải phóng phần giữ chỗ |
| Chứng từ chờ duyệt → Thu hồi | ID, phiên bản, lý do | Chỉ người lập hoặc người gửi |
| Bảng Excel → dòng nháp | Mã đã đối chiếu danh mục | Như nhập tay |
