# ERP 27, nhóm 1: phần nợ đã dự phòng giữ đúng giá trị qua các lần đánh giá lại — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi tài khoản nhận chênh lệch.

## Lỗi

10.000 USD × 25.000, giữ nguyên 4.000 USD (100.000.000), đánh giá 25.300: công nợ đúng 251.800.000, lãi 1.800.000.
Mỗi lần đánh giá lại tất toán dòng nợ cũ và mở dòng mới, nhưng bản cũ không nối phần giữ nguyên sang dòng mới:

- Quên chọn lại thì lãi thêm 1.200.000 (đánh giá cả 10.000 USD).
- Chọn lại đúng 4.000 USD thì phần giữ bị tính lại bằng 40% của 251.800.000 = 100.720.000, sinh chênh 720.000.
- `StalenessAsync` báo "còn chênh" dù không có phát sinh nào.

## Cách làm

- `FxKeptParts` đọc các lần chạy còn hiệu lực, đi theo dòng cũ sang dòng mới trên chính bút toán đánh giá lại. Hủy lần sau thì tự về căn cứ của lần trước.
- Mỗi lần chạy lưu trong `ResultJson`: nguyên tệ giữ (`ExcludedForeign`), giá trị ghi sổ giữ (`KeptBook`), từ ngày nào (`KeptSince`), phiên bản căn cứ (`KeptRevision`), căn cứ (`Reason`).
- Xem trước, ghi sổ, kiểm "đã cũ", giải trình và bảng kiểm cuối năm dùng chung `PlanAsync`. Phần giữ tự mang sang, không phải chọn lại.
- Nhập số giữ khác mà không bấm "Đổi phần giữ nguyên" thì bị từ chối. Đổi có căn cứ: giảm thì bớt theo tỷ lệ của chính phần giữ; tăng thì phần thêm mang giá trị ghi sổ hiện tại.

| Trường hợp | Xử lý |
|---|---|
| Chạy lại, tải lại màn, mã dòng đổi | Chênh 0, từ chối ghi bút toán trùng |
| Có hóa đơn mới | Chạy bổ sung chỉ ghi phần của hóa đơn mới |
| Thu một phần | Chặn đến khi kế toán chọn cách trừ: theo tỷ lệ, phần chưa dự phòng trước, hoặc phần đã dự phòng trước. Lựa chọn được lưu cả khi không có chênh lệch |
| Thu hết | Không còn gì để giữ |
| Đảo thanh toán | Khoản nợ về số cũ thì dùng lại căn cứ cũ; đảo sau khi đã đánh giá phần còn lại thì cần xác minh |
| Sang kỳ sau | Giữ đúng giá trị gốc |

## Dữ liệu cũ

Lần chạy cũ không có `KeptBook`. Lần đầu còn đủ cơ sở nên suy được đúng. Lần chạy chồng đã tính theo tỷ lệ mới thì khoản đó ở trạng thái cần xác minh, không ghi bổ sung được đến khi nhập số nguyên tệ và giá trị ghi sổ gốc theo hồ sơ.
Không sửa bút toán cũ nào.

## Quay lui

Gỡ bản sửa là đủ: trường mới trong `ResultJson` được bản cũ bỏ qua. Nhưng bản cũ sẽ tính sai trở lại, nên sau khi quay lui không chạy đánh giá lại cho khoản có phần giữ nguyên.

## Kiểm thử

`FxTests.KeptPart` (viết trước, hỏng trên bản cũ với đúng các số 1.200.000 và 1.230.000), `fxkept.test.ts`, E2E `v137` (ghi sổ, xem trước lại chênh 0, đổi phần giữ, hủy).

## Chưa quyết

Mức mặc định khi thu một phần: phần mềm đang bắt chọn từng lần, chưa có mặc định.
