# ERP 16–21, mục 20: thanh lọc giữ lỗi /periods thành "không có niên độ" — 01/01/2027

Nhánh `claude/erp16-bo-loc-nien-do` (từ main `fa91807`). Không migration, không đổi máy chủ.

## Lỗi

`SmartFilter.tsx` (dòng 14–27 trên main) tải `/me` và `/periods` một lần cho mỗi phiên và công ty. Lỗi của `/periods` bị `catch(() => [])` đổi thành danh sách rỗng,
nên lời hứa ngoài vẫn thành công và được giữ: cả phiên thiếu nút lọc theo năm tài chính dù lần sau máy chủ trả đúng. Có quyền mà chưa mở niên độ, không có quyền xem kỳ
và tải lỗi đều ra `fiscal = null`, không phân biệt được.

## Sửa

- Logic chuyển sang `web/src/filtercontext.ts` (`createContextCache`, `fiscalOf`), thử được không cần trình duyệt.
- Lỗi `/periods` cho `periodsFailed = true` và không giữ trong bộ nhớ; lỗi `/me` cũng không giữ. Không tự gọi lại nên không có vòng lặp: lần mở thanh lọc sau, hoặc nút **Thử lại** dưới thanh lọc, mới tải lại.
- `noPeriodAccess` tách riêng người không có quyền `voucher.view` (không hỏi `/periods`).
- Khóa bộ nhớ gồm người dùng, công ty, quyền xem kỳ và ngày hôm nay, nên đổi một trong các thứ đó thì hỏi lại. Mở năm tài chính ở Thiết lập gọi `forgetFilterContext()`.

## Test

`web/src/filtercontext.test.ts` (5 ca). Chạy trên logic cũ chép nguyên vào `filtercontext.ts` (trước bản sửa): 3 ca đỏ (lỗi tạm thời bị giữ; không phân biệt không quyền với chưa có niên độ; đổi ngày, quyền không hỏi lại). Sau sửa 5/5 đạt.
Web: `npm test` 564/564, `tsc -b`, `npm run build` đạt; `npm run lint` chỉ còn cảnh báo có sẵn ở `PurchaseRequests.tsx`.

## Hoàn tác

Revert commit; không có dữ liệu nào đổi.
