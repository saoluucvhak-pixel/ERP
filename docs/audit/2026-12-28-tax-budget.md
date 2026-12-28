# Thuế ngành, phân bổ GTGT dùng chung, thuế nhà thầu, lịch phân bổ, bộ phận và ngân sách — 28/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase61TaxBudget` (SQLite và PostgreSQL), đứng sau `Phase60AdvanceSettlements` của PR 176. Không thêm quyền mới; sáu vai trò tài khoản tùy chọn mới.

Yêu cầu gốc của kế toán trưởng: 5 hạng mục (phí thu hộ và thuế tài nguyên ngành nước; phân bổ GTGT đầu vào dùng chung và gợi ý B4; thuế nhà thầu, TNCN đầu tư vốn; lịch phân bổ doanh thu nhận trước, chi phí trả trước; bộ phận và ngân sách), đủ máy chủ, migration, API, giao diện và test.

## Đã làm

| Hạng mục | Máy chủ | Màn hình |
|---|---|---|
| Phí thu hộ | `Item.IsPassThroughFee`, `LiabilityAccountId`; dòng hóa đơn `IsPassThroughFee` ghi Có tài khoản phải trả thu hộ, không vào doanh thu, không chịu GTGT; `VatService` tách khỏi doanh thu tính thuế; `EInvoiceXml` xuất dòng phí riêng | Danh mục → Kho, vật tư: ô "Phí thu hộ" khi thêm dịch vụ; Hóa đơn bán: ô "Khoản thu hộ" trên dòng không gắn phiếu kho; Thuế tài nguyên → tab Phí thu hộ |
| Thuế tài nguyên | `ResourceTaxService`: nguồn khai thác, biểu giá theo ngày hiệu lực (người dùng khai theo quyết định của UBND tỉnh), sản lượng tháng, chứng từ nháp Nợ chi phí / Có `RESOURCE_TAX_PAYABLE`, tổng hợp 01/TAIN, 02/TAIN, đưa vào sổ nghĩa vụ thuế | Thuế → Thuế tài nguyên, phí thu hộ |
| Phân bổ GTGT dùng chung | `VatOffsetService.Apportionment`: đánh dấu dòng thuế đầu vào dùng chung hoặc chỉ cho hoạt động không chịu thuế; tỷ lệ = doanh thu chịu thuế (gồm 0%) ÷ tổng doanh thu, không tính phí thu hộ; phần không được khấu trừ ghi Nợ `VAT_NON_DEDUCTIBLE_EXPENSE` trên chứng từ khấu trừ; quyết toán cả năm chỉ kết chuyển phần chênh | Thuế GTGT → Khấu trừ thuế cuối kỳ: chọn "Quyết toán phân bổ cả năm", bảng phân bổ, bảng đánh dấu; nút tạo chứng từ gửi `fingerprint` |
| Gợi ý B4 | `CitService.SuggestAdjustmentsAsync`: hóa đơn mua từ ngưỡng (người dùng khai theo thời kỳ) trả tiền mặt, bút toán trên tài khoản `TAX_PENALTY_EXPENSE`, khoản chi đánh dấu không có hóa đơn | Hồ sơ và nghĩa vụ thuế → Thuế TNDN: khung "Gợi ý khoản điều chỉnh", nút Đưa vào từng dòng; không tự ghi |
| Thuế nhà thầu, TNCN đầu tư vốn | `WithholdingTaxService`: điều khoản theo hợp đồng (NET, GROSS, tỷ lệ do kế toán nhập), xem trước, chứng từ nháp `FCT_VAT_PAYABLE`, `FCT_CIT_PAYABLE`, `VAT_INPUT`; bảng kê 01/NTNN; bảng kê 06/TNCN từ `DIVIDEND_PIT_PAYABLE` | Thuế → Thuế nhà thầu, đầu tư vốn |
| Lịch phân bổ | `DeferredScheduleService`: khoản phân bổ từ dòng sổ cái gốc, theo tháng tròn hoặc theo ngày; chạy theo kỳ sinh bút toán hệ thống; hủy ngược thứ tự kỳ; mục `DEFERRED_SCHEDULE` ở bảng kiểm đóng kỳ | Tài sản, CCDC → Lịch phân bổ (mã màn `deferred`), mở từ bảng kiểm đóng kỳ đúng kỳ |
| Bộ phận | `CostCenter` (mã, tên, cấp trên, ngừng dùng); `CostCenterId` tùy chọn trên dòng chứng từ, dòng sổ cái, dòng hóa đơn, dòng thu chi; dữ liệu cũ giữ trống | Danh mục → Bộ phận; ô Bộ phận trên chứng từ kế toán, phiếu thu chi, hóa đơn (chỉ hiện khi đã khai bộ phận); lọc bộ phận ở Sổ chi tiết |
| Kết quả theo bộ phận | `CostCenterService.PnlAsync`: doanh thu, chi phí theo bộ quy tắc kết chuyển đang hiệu lực, bộ phận cấp trên gồm cấp dưới | Tổng hợp & Tài chính → Báo cáo, phân tích → Kết quả theo bộ phận |
| Ngân sách | `BudgetService`: lập theo năm, tài khoản (+ bộ phận, + kỳ), gửi duyệt, trả lại, duyệt (người duyệt khác người lập), hủy; bản duyệt sau thay bản trước; so sánh thực hiện; kiểm soát Cảnh báo, Chặn, Tắt khi lập chứng từ | Tổng hợp & Tài chính → Ngân sách; chứng từ kế toán, phiếu thu chi hỏi lại khi vượt |

Vai trò tài khoản mới (Thiết lập → Vai trò tài khoản), đều tùy chọn: `PASSTHROUGH_FEE_PAYABLE`, `RESOURCE_TAX_PAYABLE`, `VAT_NON_DEDUCTIBLE_EXPENSE`, `TAX_PENALTY_EXPENSE`, `FCT_VAT_PAYABLE`, `FCT_CIT_PAYABLE`. Nút gợi ý điền sẵn 3339, 3336, 811, 33311 khi danh mục có đúng số hiệu đó; `VAT_NON_DEDUCTIBLE_EXPENSE` và `FCT_CIT_PAYABLE` để trống vì tùy công ty mở chi tiết (632, 642, 3338…), kế toán tự chọn.

## Không viết cứng

- Không có tài khoản, thuế suất, đơn giá tài nguyên, ngưỡng tiền mặt hay tỷ lệ thuế nhà thầu nào trong mã, kể cả làm giá trị điền sẵn trên màn. Thiếu thì màn để trống kèm lý do (ví dụ "chưa có biểu giá, chưa tính được thuế").
- Mọi bút toán sinh ra là chứng từ nháp hoặc chứng từ hệ thống qua `AccountingEngine`.

## Hòa main 28/12/2026 (PR 176)

- Một xung đột ở `VatService.cs`: hai bên cùng sửa `LedgerVatInvoice`. Giữ cả hai: tham số `PassThroughFee` của đợt này và thuộc tính `AdvanceId` cùng hóa đơn trên bảng kê hoàn ứng của PR 176. Không đổi cách hạch toán.
- `AccountingEngine.cs`, `PeriodCloseChecklistService.cs`, `HakDbContext.cs`, `ReconciliationCenterService.*` tự hòa, chỉ cộng thêm hai bên.
- Bỏ migration cũ của nhánh, sinh lại `Phase61TaxBudget` trên nền main mới cho cả hai loại dữ liệu, rồi chép lại phần viết tay (trigger bất biến, `DROP COLUMN` thuần cho SQLite, `ImmutabilityTriggers.ManagementStatements()` cho PostgreSQL). `has-pending-model-changes`: không còn thay đổi ở cả hai.

## Kiểm tra

Xem mục đầu `STATUS.md` cho số liệu của lần chạy cuối.

- Tích hợp: `TaxBudgetTests` (12 ca, gồm hạ rồi nâng lại migration giữ dữ liệu cũ), `TaxBudgetEndpointTests` (ca HTTP: enum dạng chữ, nút ghi thiếu `fingerprint` bị từ chối, phiên bản cũ bị từ chối, không lộ dữ liệu công ty khác).
- Giao diện: `taxbudget.test.ts` (đọc ô nhập ngân sách, lịch phân bổ, thuế nhà thầu; bước duyệt; biểu giá hiệu lực; dòng hóa đơn thu hộ; quyền mở màn; gợi ý vai trò; bảng kiểm đóng kỳ).
- E2E `e2e/taxbudget.e2e.mjs`, bốn ca trên công ty mới: bộ phận + ngân sách + kết quả theo bộ phận; lịch phân bổ; thuế tài nguyên + thuế nhà thầu; khấu trừ GTGT có phân bổ + gợi ý B4. Máy cloud không tải được trình duyệt nên E2E chạy ở CI.

## Còn chờ dữ liệu thật

- Biểu giá, thuế suất tài nguyên nước theo quyết định của tỉnh; mẫu XML 01/TAIN, 02/TAIN, 01/NTNN, 06/TNCN của HTKK (đợt này chỉ có bảng tổng hợp và Excel).
- Hóa đơn điện tử có dòng phí thu hộ của nhà cung cấp HĐĐT đang dùng.
- Tỷ lệ phân bổ GTGT trên số liệu một năm thật có doanh thu không chịu thuế.
