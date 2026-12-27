# Rà soát toàn bộ trước phát hành — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi cách hạch toán.

## Cách rà

- Gọi 268 đường dẫn đọc với tham số lạ (mã sai, ngày 0001, 9999) và các đường dẫn ghi với thân hỏng.
- Mở 65 màn trên một công ty mới tạo, chưa khai gì, ở bề ngang 1366 px.

## Đã sửa

1. **Công ty mới chưa chọn tài khoản phải thu, phải trả.** Số việc chờ và kế hoạch tiền trước đây báo lỗi cả màn. Nay phần tính được vẫn hiện, phần thiếu ghi rõ cần chọn tài khoản nào ở Thiết lập.
2. **Ngày gõ sai năm.** Trước đây gây lỗi hệ thống 500 hoặc lưu vào năm vô lý. Nay ngày trong dữ liệu gửi lên phải thuộc năm 1900 đến 2200, sai thì trả 400 kèm lý do.
3. **Thông tin ghi sổ của tài sản.** Lần tải đã bỏ mà về muộn thì đè lên phần vừa gõ. Đã sửa; ca E2E mới hỏng trên mã cũ. Đây cũng là hiện tượng thấy ở lượt E2E đỏ của PR 154.
4. **Bảng trống.** Tài khoản, đối tượng, kho, thẻ tài sản, khế ước vay, kỳ kế toán ghi rõ chưa có dữ liệu.
5. **Thông báo lỗi.** Câu giải thích đứng trước, mã lỗi chuyển xuống dòng nhỏ bên dưới. Tổng quan gộp các tháng liền nhau thiếu cùng một mẫu.
6. **Nhật ký kiểm toán** hiện chữ tiếng Việt thay cho dạng `\u00F4`; nội dung lưu và mã băm giữ nguyên.
7. **Quản lý chu trình** có biểu tượng và mô tả cho Hóa đơn điện tử, Chiết khấu thương mại.

## Chưa làm

- 60 đường dẫn ghi trả 500 khi thân là `{}` (thiếu trường bắt buộc). Không ghi dữ liệu, giao diện không gửi như vậy.
- Bảng nhập dòng hóa đơn cuộn ngang ở màn hình hẹp.
- Hóa đơn điều chỉnh, thay thế của nhà cung cấp chưa đếm vào số việc chờ.
- Chưa đối chiếu với dữ liệu thật của công ty.

## Quy tắc rút ra

- Hiệu ứng tải số liệu vào ô nhập phải bỏ kết quả của lần tải cũ (`live`), nếu không sẽ xóa phần người dùng vừa gõ.
- Hàng chờ cần tài khoản theo vai trò phải chịu được công ty chưa khai vai trò: phần đó trống kèm ghi chú, không làm hỏng cả màn.
- Bảng trống phải nói chưa có gì; chỉ hiện sau khi tải xong và không có lỗi.
