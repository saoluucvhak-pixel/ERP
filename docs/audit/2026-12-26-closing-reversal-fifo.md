# Đảo kết chuyển sau khi tính giá thành, và đổi kho bình quân sang FIFO (26/12/2026)

Nền: main `dc68e2f`. Không migration, không đổi quyền, không tự sửa số đã ghi. Mọi số là số thử. Trạng thái: `AWAITING_REAL_DATA_VALIDATION`.

## 1. Đảo bút toán kết chuyển làm TK 154 âm

- Lỗi: kết chuyển cả kỳ có bước 621, 622, 627 sang 154, tính giá thành, rồi đảo bút toán kết chuyển thì vẫn đảo được. Với 60 triệu ở 622: 154 thành -60 triệu trong khi giá thành còn hiệu lực. Trước đây chỉ chặn với chứng từ chuyển chi phí sản xuất riêng.
- Sửa: `ClosingService.CheckReversalAllowedAsync` xét cả hai loại. Bút toán kết chuyển không đụng tài khoản dở dang vẫn đảo như cũ.
- Thứ tự sửa sai: hủy lần tính giá thành, đảo kết chuyển, chuyển lại, tính lại.
- Sổ đã bị ảnh hưởng từ trước không tự đổi: kỳ nào từng đảo kết chuyển sau khi tính giá thành thì xem lại số dư 154.

## 2. Kho bình quân đổi sang FIFO bị kẹt

- Lỗi: hóa đơn mua đến muộn chỉnh giá một phiếu nhập lúc kho còn bình quân. Dựng lại theo FIFO thì lô đó đã hết nên báo "phần này phải vào giá vốn". Kho đã hết hàng cũng không đổi được; nếu đã đặt FIFO từ trước thì năm sau nhập được mà không xuất được.
- Sửa: điều chỉnh ghi lúc kho còn bình quân không bắt buộc còn lô (`CostedMovement.Averaged`). Tổng lớp vẫn phải bằng sổ kho như quy tắc cũ, nên còn hàng mà lệch thì từ chối, nêu số và cách xử lý.
- Kho dùng FIFO từ đầu không đổi.

## Kiểm thử

`ReversingTheFullClosing_IsRefused_WhileItsProductionCostIsCosted`, `SwitchingToFifo_Works_WhenALateInvoiceRepricedAveragedStock_AndTheWarehouseIsEmpty`, `SwitchingToFifo_ExplainsTheDifference_WhenRepricedAveragedStockIsLeft`. Các tình huống này đều hỏng trên mã cũ. Kết quả chạy đầy đủ trên SQLite và PostgreSQL xem ở PR.
