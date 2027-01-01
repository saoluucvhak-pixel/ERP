# ERP 22, nhóm 1: kiểm nghiệm hàng mua — 01/01/2027

Nhánh `claude/r22-kiem-nghiem` (từ main `5bb9479`). Nguồn: `ERP-22-prompt.md` mục 1, `ERP-22-ra-soat.md` mục P0 "Bảng kiểm nghiệm trống". Không migration. Số liệu là số thử.

## Tái hiện trên main 5bb9479 (trước sửa)

Chạy `Inspection22.cs` của bộ rà soát (SQLite): `EMPTY accepted=100 status=Posted` — biên bản lập với `lines = []` được lưu đạt 100/100 và phiếu bắt buộc QC ghi sổ được.
Mã màn hình không đổi từ `2bacb1d`: `InspectionLines` bắt lỗi tải thành `setLines([])`, ô mặc định hiện số nhận nhưng không gửi, nút Lưu chỉ xét tên người kiểm nghiệm nên lỗi tải, xóa trắng ô đều gửi `lines: []`.

## Thay đổi

### Hợp đồng API `POST /api/cycles/procurement/inspections` (đổi có kiểm soát, cần biết)

| Trường | Trước | Sau |
|---|---|---|
| `lines` rỗng hoặc không gửi | ngầm hiểu đạt toàn bộ | **từ chối** `VALIDATION_FAILED`, trừ khi `confirmAllAccepted: true` |
| `lines` thiếu dòng của phiếu | dòng thiếu lấy số nhận (đạt toàn bộ) | **từ chối**, nêu số dòng thiếu |
| Dòng trùng | lỗi 500 (`ToDictionary`) | `VALIDATION_FAILED` |
| Số đạt quá 4 chữ số thập phân | nhận | `VALIDATION_FAILED` |
| `stockDocumentRowVersion` (mới, tùy chọn) | — | khác phiên bản phiếu hiện tại → `CONCURRENCY_CONFLICT` |
| `lines[].itemId`, `lines[].receivedQty` (mới, tùy chọn) | — | khác dòng phiếu hiện tại → `CONCURRENCY_CONFLICT` |
| `confirmAllAccepted` (mới) | — | xác nhận rõ đạt toàn bộ; bắt buộc kèm `stockDocumentRowVersion`; dòng nào có gửi thì phải bằng số nhận |

Nơi gọi đã rà: màn Cung ứng (gửi đủ dòng + phiên bản), E2E `tt99-forms` (đã gửi dòng), các test tích hợp (chỉ `QualityCheck_BlocksPostingOfSupplierReceipts_UntilFullyAcceptedInspection` dựa vào quy ước bỏ trống, nay dùng `ConfirmAllAccepted` và thêm ca bỏ trống bị từ chối). Không có công cụ, dữ liệu mẫu hay tích hợp nào khác gọi.

### Máy chủ

- `GoodsInspectionService.ValidateLines`: kiểm trong cùng giao dịch lập biên bản (khóa ghi toàn cục `InTransactionAsync`: hai phiên lập cùng lúc thì một phiên nhận `DUPLICATE_SOURCE`).
- `StockService.RequireQualityCheckAsync` (lúc ghi sổ): ngoài số đạt, so lại vật tư từng dòng biên bản với dòng phiếu. Quy ước có sẵn "sửa số lượng phiếu xuống bằng số đạt rồi ghi sổ" giữ nguyên.
- Quyền, công ty: như cũ (`stock.document`, lọc theo công ty) — có test.

### Màn hình (`Procurement.tsx`, `inspection.ts` mới)

- Trạng thái tải dòng phiếu đưa lên nơi điều khiển nút Lưu: đang tải, tải lỗi, thiếu quyền, phiếu không có dòng, vật tư chưa đọc được đơn vị, phản hồi của phiếu khác → nút Lưu tắt, hiện lý do; lỗi có nút Tải lại.
- Ô số đạt mặc định trống (chưa kiểm nghiệm); 0 là không đạt; nút "Điền đạt toàn bộ" chỉ điền số nhận vào ô để người kiểm nghiệm xem rồi bấm Lưu.
- Gửi đủ từng dòng (`stockLineNo`, `acceptedQty`, `itemId`, `receivedQty`) và `stockDocumentRowVersion`. Máy chủ báo phiếu đã đổi thì tự tải lại dòng phiếu, giữ số của dòng còn nguyên, bỏ số của dòng đã đổi.

## Kiểm thử

| Ca | Trước | Sau |
|---|---|---|
| `TradeTests.R22_EmptyInspection_IsRejected_AndTheReceiptStaysBlocked` | lưu đạt 100, ghi sổ được (ZIP) | từ chối, phiếu vẫn chặn |
| `R22_OneLineLeftBlank_OnAMultiLineReceipt_IsRejected` | dòng thiếu thành đạt toàn bộ | từ chối, nêu dòng 2; đủ hai dòng thì ghi sổ |
| `R22_ExplicitResults_ZeroPartialFull` (0, 80, 100) | — (đối chứng) | 0, 80 chặn ghi sổ; 100 ghi sổ |
| `R22_ConfirmAllAccepted_NeedsTheVersionSeen_AndAgreesWithTheLines` | — | thiếu phiên bản, mâu thuẫn bị từ chối; hợp lệ thì ghi sổ |
| `R22_BadLines_DuplicateExtraNegativeOverPrecision_AreRejected` | trùng dòng lỗi 500 | mã lỗi nghiệp vụ |
| `R22_ReceiptChangedAfterItWasOpened_IsRejectedUntilReloaded` (hai phiên) | — | `CONCURRENCY_CONFLICT`; đúng phiên bản mới thì ghi sổ |
| `R22_InspectedLineCannotChangeItem_ButLoweringToTheAcceptedQuantityStillPosts` | — (đối chứng) | đổi vật tư dòng đã kiểm nghiệm bị chặn; giảm về số đạt vẫn ghi sổ |
| `R22_TwoSessionsCreatingAtOnce_OnlyOneInspectionStands` | — | chỉ một biên bản còn hiệu lực |
| `R22_PermissionsAndCompany_AreCheckedOnTheServer` | — | hết quyền `FORBIDDEN`, công ty khác `NOT_FOUND` |
| `R22_ItemsWithoutQc_StillPostWithoutAnyInspection` | — (đối chứng) | vật tư không bắt buộc QC vẫn ghi sổ không cần biên bản |
| `web/src/inspection.test.ts` (8 ca) | lỗi tải/ô trống thành `lines: []` (ZIP `ui.log`) | chặn lưu; 0, 80 gửi đúng; phiếu khác, tải lại |
| `web/e2e/r22-kiemnghiem.e2e.mjs` | — | mạng lỗi → không lưu, Tải lại; ô trống chặn; 80 gửi kèm phiên bản; phiếu đổi → từ chối, tải lại, lưu 90 |

Máy làm việc không có Chromium (chặn tải trình duyệt), nên phần E2E chạy trên CI.

## Chưa làm, cần chị duyệt

Hậu kiểm sau ghi sổ (rà soát P1): hủy biên bản đạt 100 của phiếu đã ghi sổ rồi lập biên bản đạt 0 vẫn được, phiếu vẫn Đã ghi sổ. Chưa đổi trong PR này; phương án gửi chị riêng (tách kết quả ban đầu và hậu kiểm, lưu nguyên lịch sử, không tự đảo phiếu hay sửa số dư).
