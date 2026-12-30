# Đề nghị mua vật tư, hàng hóa — 29/12/2026

Chị chọn làm sau giai đoạn 3 rà soát nhập liệu (PR 198 nêu khoảng trống: chỉ có đề nghị mua sắm tài sản nên luồng "đề nghị mua đến thanh toán" chỉ kiểm được từ bước mua).
Chị duyệt cách làm và **cách 1: không thêm quyền** ngày 29/12/2026.

## Đã làm
- Bảng `purchase_requests`, `purchase_request_lines`; cột `trade_order_lines.purchase_request_line_id` (migration `Phase72PurchaseRequests`, SQLite và PostgreSQL). Số `DNMH{năm}-{số}` (khóa `PUR-DNMH`).
- Trạng thái lưu: Nháp → Chờ duyệt → Đã duyệt → Đã đóng; Đã hủy. Từ chối có lý do trả về Nháp (`RejectNote`), người lập sửa rồi gửi lại; người lập thu hồi được đề nghị đang chờ duyệt. "Chưa đặt / đặt một phần / đã đặt đủ" không lưu, tính từ đơn mua.
- Quyền: lập, sửa, gửi, thu hồi, hủy = `stock.document` hoặc `invoice.document`; duyệt, từ chối = `voucher.approve`, khác người lập theo `Company.RequireDistinctApprover`; đóng = một trong ba quyền trên. Lập đơn từ đề nghị đi qua `OrderService.CreateAsync` (`invoice.document`), nên giữ mọi kiểm soát của đơn mua.
- Nối đơn mua: dòng đơn mua mang `PurchaseRequestLineId`. Một dòng đề nghị chia được nhiều đơn, nhiều nhà cung cấp; tổng đặt không vượt số đề nghị. Kiểm ở `PurchaseRequestControl.ValidateAsync` khi lập, sửa nháp và xác nhận đơn (đơn đã đóng thu hồi về nháp thì phần chưa nhận lại tính là đặt).
- Tiến độ mỗi dòng: đã đặt (`PurchaseRequestControl.OrderedAsync`: đơn nháp, đã xác nhận tính số đặt; đơn đã đóng tính phần đã nhập; đơn hủy không tính), đã nhập kho và đã lập hóa đơn (lấy từ `OrderService.FulfilmentsAsync`), hóa đơn của các đơn kèm số đã trả, còn nợ (cũng từ `FulfilmentsAsync`).
- Không ghi Nhật ký, không giữ hàng, không kiểm ngân sách, không đổi hạch toán.
- Giao diện: khối "Đề nghị mua vật tư, hàng hóa" ở màn Mua hàng → Thanh toán (khâu 1 đổi tên thành "Đề nghị mua hàng", đếm đề nghị chờ duyệt và đã duyệt chưa đặt đủ); nút "Lập đề nghị mua hàng từ các dòng đã chọn" ở danh mục cần đặt hàng. Việc cần làm có dòng "Duyệt đề nghị mua hàng".
- API `/api/cycles/procurement/requests` (danh sách, xem, lập, sửa `?rowVersion=`, submit, recall, approve, reject, cancel, close, create-order).

## Kiểm thử
- `TradeTests.PurchaseRequest_ApproveRejectAndOrderCeiling_WithoutAnyJournal`: kiểm tra đầu vào, phiên bản, quyền duyệt, tách người, từ chối về nháp, sửa, đặt từng phần, trần số đặt khi lập và sửa đơn, đơn bán không gắn được, hủy và đóng, không sinh bút toán.
- `TradeTests.PurchaseRequest_EndToEnd_RequestOrderReceiveInvoicePay_AndClosedOrderReleasesTheRest`: đề nghị → hai đơn mua → nhập kho → hóa đơn → chấp nhận thanh toán → lệnh chi → đã trả; đơn đóng khi mới nhận một phần trả phần còn lại cho đề nghị; mở lại đơn vượt trần thì không xác nhận được.
- E2E `web/e2e/purchaserequest.e2e.mjs`: lập trên giao diện, gửi duyệt, người khác duyệt, lập đơn mua nháp 30 trên 50.

## Bổ sung 29/12/2026 (PR sau)
- Mẫu in "Phiếu đề nghị mua vật tư, hàng hóa" (mẫu nội bộ `DNMH`, không có trong Phụ lục I): nút "In phiếu đề nghị" ở dòng đề nghị; cột STT, tên, mã, ĐVT, số lượng, đơn giá dự kiến, thành tiền dự kiến (SL × giá, làm tròn đồng; dòng không giá để trống), NCC gợi ý, ghi chú; ký Người đề nghị, Trưởng bộ phận, Người duyệt. Nháp, chờ duyệt, đã hủy in kèm dấu trạng thái. Mẫu sửa được ở Mẫu in (`PrintCatalog.All`, không thuộc 29 mẫu Phụ lục I).
- Tìm nhanh Ctrl+K có nhóm "Đề nghị mua hàng": tìm theo số, lý do, bộ phận, mã và tên vật tư trên dòng; cùng quyền xem danh sách (`report.view`); chọn dòng thì mở màn Mua hàng → Thanh toán với đề nghị đó mở sẵn.

## Bổ sung 30/12/2026 (sau rà PR 205)
- Tìm nhanh Ctrl+K: dòng phụ của đề nghị mua hàng ghi ngày và trạng thái tiếng Việt ("12/03/2026 · Chờ duyệt"); máy chủ vẫn gửi mã trạng thái ở `kind`, giao diện đổi sang chữ qua `PURCHASE_REQUEST_STATUS_VI` (`labels.ts`, dùng chung với màn đề nghị).
- Mẫu in `DNMH`: thành tiền dự kiến làm tròn theo số lẻ của đồng tiền hạch toán (`PrintData.FunctionalCurrencyDecimals`, lấy từ danh mục loại tiền), không cắt cố định về đồng.

## Chưa làm
- Nhiều cấp duyệt hoặc hạn mức duyệt theo giá trị.

## Quy tắc rút ra
1. "Đã đặt" của dòng đề nghị chỉ tính ở `PurchaseRequestControl.OrderedAsync`; đã nhập, đã lập hóa đơn, đã trả lấy từ `OrderService.FulfilmentsAsync`, không viết công thức thứ hai.
2. Màn sửa đơn không gửi `purchaseRequestLineId`: `OrderService.UpdateDraftAsync` giữ liên kết của dòng cùng vị trí, cùng vật tư.
3. Thêm trạng thái hay bước cho đề nghị thì sửa cả `PurchaseRequest` (miền), `PurchaseRequestService.TransitionAsync` và `PurchaseRequests.tsx`.
