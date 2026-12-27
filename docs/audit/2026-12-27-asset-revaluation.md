# Hạch toán biên bản đánh giá lại TSCĐ (04-TSCĐ) — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase53AssetRevaluation` (SQLite và PostgreSQL), không quyền mới.

Kế toán trưởng chốt 27/12/2026: phần mềm hỏi lý do rồi lập chứng từ **nháp**; người có quyền duyệt, ghi sổ xong thì thẻ tài sản mới đổi.

## Luồng làm việc

1. Tài sản, CCDC → Đánh giá lại TSCĐ: lập và chốt biên bản như trước.
2. Chốt xong, hộp hạch toán mở ngay (đóng lại rồi làm sau bằng nút "Lập chứng từ" cũng được). Chọn lý do, xem thẻ và định khoản sẽ đổi thế nào, sửa thời gian hoặc sản lượng còn lại nếu cần, bấm "Lập chứng từ nháp".
3. Chứng từ đi qua gửi duyệt, duyệt, ghi sổ như mọi chứng từ. Trong lúc chờ, thẻ giữ giá trị cũ; chưa chạy khấu hao và chưa ghi giảm được tài sản đó.
4. "Hủy hạch toán" trên dòng của biên bản: chứng từ chưa ghi sổ thì hủy, đã ghi sổ thì đảo đúng ngày; thẻ trở lại giá trị cũ. Đã khấu hao theo giá mới, đã ghi giảm hoặc đã đánh giá lại lần sau thì phải bỏ các việc đó trước.

## Định khoản

| Phần thay đổi | Tăng | Giảm |
|---|---|---|
| Nguyên giá | Nợ TK nguyên giá của thẻ | Có |
| Hao mòn | Có TK hao mòn của thẻ | Nợ |
| Giá trị còn lại, lý do: quyết định của Nhà nước; trường hợp khác theo pháp luật | Có vai trò `ASSET_REVALUATION` (412) | Nợ 412 |
| Giá trị còn lại, lý do: góp vốn vào đơn vị khác; chia, tách, hợp nhất, sáp nhập, chuyển đổi loại hình | Có `ASSET_REVALUATION_GAIN` (711) | Nợ `ASSET_REVALUATION_LOSS` (811) |

Căn cứ: Phụ lục II Thông tư 99/2025/TT-BTC, tài khoản 412. Lãi, lỗ tính riêng từng tài sản, không bù trừ. Ba vai trò do công ty khai ở Thiết lập; thiếu thì màn báo tên vai trò và có nút mở chỗ khai. Tài khoản nhận 711, 811 nên mang nhãn `TLTS` để báo cáo lưu chuyển tiền tệ gián tiếp loại phần chưa phải tiền.

## Quy tắc tính

- **Giá mới áp từ kỳ nào:** kỳ của ngày biên bản chưa chạy khấu hao thì cả kỳ đó tính theo giá mới. Đã chạy thì biên bản phải lập ngày cuối kỳ và giá mới áp từ kỳ sau. Màn xem trước ghi rõ trường hợp đang gặp.
- **Khấu hao sau đánh giá lại:** (nguyên giá mới − hao mòn mới − giá trị thu hồi) chia cho phần còn lại, theo đúng phương pháp của thẻ. Phần còn lại giữ như thẻ, sửa được trong hộp; thẻ đã hết thời gian mà còn giá trị thì bắt nhập.
- **Giá trị trên biên bản phải bằng sổ.** Thẻ đã khác biên bản thì không lập được; chứng từ nháp cũng được xét lại ở mỗi bước gửi duyệt, duyệt, ghi sổ.
- Không sửa dòng nào của thẻ: lần đánh giá lại là một bản ghi riêng, chỉ có hiệu lực khi chứng từ của nó đang ở trạng thái đã ghi sổ. Xem số tại ngày trước đánh giá lại vẫn ra giá trị cũ.
- Danh mục thẻ, số tại một ngày, đối chiếu với sổ cái, S21, S22, S23, 06-TSCĐ, kiểm kê, nhật ký tài sản, ghi giảm đều dùng giá mới từ ngày đánh giá lại.

## Giới hạn

- Góp vốn: chứng từ này chỉ đưa tài sản về giá đánh giá lại. Bàn giao tài sản thì ghi giảm thẻ và chọn tài khoản đầu tư nhận giá trị còn lại.
- Phần mềm không tự xử lý số dư 412 về sau (kết chuyển theo quyết định của cơ quan có thẩm quyền thì lập chứng từ tay).

## Kiểm tra

- `AssetRevaluationTests`: bốn lý do, lãi và lỗ từng tài sản, bốn phương pháp khấu hao, kỳ đã chạy và chưa chạy, các trường hợp bị chặn, ghi giảm sau đánh giá lại, hủy nháp và đảo, khớp sổ cái, S21, S23, bản ghi bất biến, chép sang cơ sở dữ liệu khác, hạ rồi nâng migration.
- `web/e2e/records.e2e.mjs`: chốt, chọn lý do, báo thiếu vai trò tài khoản, xem trước, lập nháp, người khác duyệt và ghi sổ, thẻ đổi, hủy hạch toán.
- Tích hợp SQLite 1024/1024, domain 199/199, giao diện 408/408, lint 0.
- Chưa thử với dữ liệu thật của công ty.
