# Sửa sẵn trước đợt rà soát phát hành — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi cách hạch toán.

## Đã sửa

1. **Số việc chờ của các màn trong "Nghiệp vụ khác".** Trang chủ và hàng tab trước đây không đếm các màn sau, nên việc chờ duyệt nằm yên mà không ai thấy:
   - Phê duyệt bán hàng: yêu cầu trả hàng, giảm giá chờ duyệt; phiếu xóa nợ chờ duyệt; phiếu xóa nợ đã duyệt chưa lập chứng từ (kể cả khi chứng từ đã bị hủy hoặc đảo).
   - Hóa đơn điện tử, phía Bán hàng: hóa đơn chờ kết quả hoặc bị lỗi; thông báo sai sót chưa gửi hoặc bị từ chối; thông báo của cơ quan thuế chưa phản hồi.
   - Chiết khấu thương mại, tách bán và mua: thỏa thuận còn áp dụng, đã hết hạn mà chưa quyết toán. Thỏa thuận không đạt bậc nào thì bấm ngừng áp dụng để hết nhắc.

   Chỉ người có quyền xem báo cáo mới thấy, đúng quyền mà danh sách của từng màn đang yêu cầu.
2. **Mã tài khoản sai trên đường dẫn trả lỗi hệ thống 500.** Khấu trừ thuế GTGT và mẫu sổ nhật ký đặc biệt nay trả 400 kèm lý do. Bài kiểm hỏng trên mã cũ, đạt trên mã mới.
3. **Thư viện máy chủ.** EF Core Design và Sqlite phải nâng cùng lúc: nâng riêng Design làm bản dựng hỏng với lỗi CS1705 (PR 116). Đã nâng cùng lúc Design, Sqlite, Mvc.Testing, Microsoft.Data.Sqlite lên 10.0.16 và JsonSchema.Net lên 9.7.3.
4. **Nút Đối chiếu dữ liệu ở Tổng quan bấm sớm thì không tự chạy.** Danh sách kỳ tải chung với các số liệu nặng, bấm trước khi tải xong thì màn đối chiếu mở ra mà không có kỳ và đứng yên. Nay danh sách kỳ tải riêng, nút mờ cho tới khi biết kỳ đang xem. Ca E2E làm chậm danh sách kỳ 1,5 giây: hỏng trên mã cũ, đạt trên mã mới.

## Chưa làm

- `Microsoft.Data.Sqlite` 11 (PR 115): khác bản lớn với EF Core 10, chờ EF Core 11.
- Playwright 1.66.1 (PR 112): để PR đó tự gộp, vì phải tải đúng bản trình duyệt.
- Chiết khấu thanh toán không đếm: đó là cơ hội trả sớm, không phải việc bắt buộc.
- Hóa đơn điều chỉnh, thay thế của nhà cung cấp chưa đếm: gợi ý hiện phải đọc toàn bộ hóa đơn đầu vào, đếm ở trang chủ sẽ chậm.

## Quy tắc rút ra

- Tham số danh sách mã trên đường dẫn đọc bằng `QueryLists`, không dùng `Guid.Parse`.
- Thêm màn có việc chờ thì khai quyền ở `HomeService.ViewPermission` và đếm ở `WorkQueueAsync`; màn theo chiều mua, bán khai thêm ở `KINDED_SCREENS` (`web/src/App.tsx`).
- Nút chuyển màn mang theo khóa đang tải thì mờ cho tới khi có khóa, không mở màn đích khi thiếu khóa.
