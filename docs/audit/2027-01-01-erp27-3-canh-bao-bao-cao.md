# ERP 27, nhóm 3: cảnh báo và bảng giải trình chênh lệch tỷ giá — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION`. Xếp trên nhóm 1. Không migration, không quyền mới, không đổi chính sách tỷ giá.

## Hướng dẫn làm được

Bảng kiểm cuối năm bảo "chạy bổ sung với cùng tỷ giá" cả khi sổ có thêm loại tiền mới, trong khi lần bổ sung phải dùng đúng bộ tỷ giá cũ nên chắc chắn bị từ chối.

- Thêm chứng từ cùng loại tiền: vẫn hướng dẫn chạy bổ sung.
- Thêm loại tiền, thêm tỷ giá riêng của ngân hàng, đổi tỷ giá: hướng dẫn hủy lần đó kèm lý do rồi chạy lại một lần.
- Một câu duy nhất (`FxService.RerunGuide`) dùng ở bảng kiểm, lúc xem trước và lúc ghi sổ. Xem trước báo ngay kèm tỷ giá lần trước và khóa nút ghi; không tự thay tỷ giá.

## Bảng giải trình (màn, Excel, bản in cùng một bộ số)

- Dòng đánh giá lại có: nguyên tệ và giá trị giữ nguyên, giá trị được đánh giá, chênh lệch kỳ này, lũy kế từ lần đánh giá đầu của chính khoản gốc. Không cộng lũy kế, không cộng nguyên tệ khác loại.
- Tổng hợp theo loại tiền có chênh lệch ròng, chiết khấu cho khách, chiết khấu được hưởng, làm tròn ở cột riêng.

## Cần xem lại (chỉ đọc)

Cùng khoảng ngày với bảng, không tạo bút toán:

- Lần đánh giá lại cũ tính sai phần đã dự phòng, kèm chênh ước tính so với căn cứ gốc.
- Chứng từ thu, chi ngoại tệ còn hiệu lực mà tiền ghi vào tài khoản không phải tiền. Xét theo khai báo tài khoản hiện nay, nên tài khoản bị đổi khai báo sau khi ghi sổ cũng hiện ở đây.

## Kiểm thử

`FxTests.Guidance27` (viết trước; ca hướng dẫn thêm EUR hỏng trên bản cũ), `fxreport.test.ts`, E2E `v137`. Ca giải trình đối chiếu dòng cuối của bảng với sổ cái và sổ công nợ cùng ngày: 250.600.000.

## Quay lui

Gỡ bản sửa là đủ, không có dữ liệu mới.
