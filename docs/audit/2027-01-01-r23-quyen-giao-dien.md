# Rà soát đợt 23, nhóm 3: khớp quyền giao diện với dịch vụ (01/01/2027)

Nguồn: ERP-23-prompt.md mục 3, ERP-23-ra-soat.md mục 3, ERP-23-phan-quyen.csv, matrix.mjs. Main khi bắt đầu 98c6fcb.

## Quyết định của chủ nghiệp vụ

Ngày 01/01/2027 chị chọn **phương án 1**: không thêm quyền (kể cả quyền chuyển số đầu kỳ riêng), không đổi quyền mặc định của 11 vai trò, không làm luồng cấu hình tối thiểu cho ADMIN. Chỉ sửa giao diện cho khớp quyền máy chủ; màn phân vai ghi rõ ADMIN phải đi kèm vai trò kế toán; nút mở năm khóa kèm lý do trước khi điền.

## Tái hiện trên main 98c6fcb

`node matrix.mjs` cho bảng giống hệt ERP-23-phan-quyen.csv. Bộ thử More23.cs: `CHECKLIST report.view FORBIDDEN`, `OPB voucher.create preview valid=2` (dịch vụ cho, màn không mở).

## Sửa (chỉ giao diện và một bước đọc của danh sách thiết lập)

- `openingaccess.ts`: quyền của từng thẻ nhập theo đúng dịch vụ (danh mục `catalog.manage`; số dư `voucher.create`; tồn kho `stock.document`; thẻ tài sản `asset.manage`; chuyển chứng từ `data.import` và `voucher.create`), đối chiếu `report.view`, danh sách thiết lập `voucher.view`, gửi duyệt `voucher.submit`, duyệt và ghi sổ hàng loạt `voucher.approve` và `voucher.post`, mở năm `config.manage`.
- Màn Số dư ban đầu: mở cho người có `voucher.create`, `stock.document` hoặc `asset.manage` (trước chỉ người xem chứng từ, báo cáo); quyền quản trị công ty đứng riêng vẫn không mở (phương án 1). Mỗi thẻ khóa và ghi quyền còn thiếu. Tạo nhanh đầu kỳ thêm `stock.document`, `asset.manage`.
- Đối chiếu số dư ban đầu không tự gọi khi thiếu `report.view` (thủ quỹ, quyền xem chứng từ đơn); danh sách thiết lập không tự gọi khi thiếu `voucher.view` (quyền xem báo cáo đơn). Nói rõ quyền thiếu thay vì lỗi từ chối.
- Màn nhập: loại dữ liệu thiếu quyền ghi "(thiếu quyền)", nút Kiểm tra, Nhập khóa kèm lý do; nút gửi duyệt, duyệt và ghi sổ hàng loạt khóa theo quyền riêng. Được nhập không có nghĩa được ghi sổ.
- Thiết lập, tab Năm tài chính: thiếu `config.manage` thì khóa cả biểu mẫu và nói rõ trước khi điền.
- Quản trị, người dùng và phân quyền: ở Quyền thực tế và khi cấp vai trò, báo khi quản trị công ty đứng riêng (cần vai trò kế toán đi kèm hoặc phối hợp) và khi người làm kế toán thiếu `config.manage` (không tự mở năm, đặt phương pháp giá).
- Máy chủ, `SetupChecklistService`: thêm bước "Đủ quyền vận hành từ lập đến ghi sổ" (lập, gửi duyệt, duyệt, ghi sổ; gộp mọi vai trò của người dùng đang hoạt động tại công ty), tách khỏi bước "Quy trình lập và duyệt" (đủ người lập và người duyệt khác nhau). Không đổi quyền của dịch vụ nào.
- Tải lại quyền không dựng lại màn nhập đang dở (danh sách quyền không đổi thì giữ nguyên; đổi thì chỉ vẽ lại nút), không mất dữ liệu đang nhập.

## Sau khi sửa

| Vai trò, quyền đơn | Trước | Sau |
|---|---|---|
| ADMIN đứng riêng | Không mở màn nghiệp vụ, không có hướng dẫn | Vẫn không mở (phương án 1); màn phân vai nêu cần vai trò kế toán đi kèm |
| Kế toán trưởng (thiếu config.manage) | Điền hết biểu mẫu mở năm rồi bị từ chối | Biểu mẫu khóa, nói rõ cần quyền thiết lập; màn phân vai nêu trước |
| Thủ quỹ | Mở màn đầu kỳ, tự gọi đối chiếu cần report.view | Không gọi, nói rõ thiếu quyền xem báo cáo; thẻ số dư mở (đúng dịch vụ) |
| Chỉ report.view | Danh sách thiết lập FORBIDDEN | Không gọi, nói rõ thiếu quyền xem chứng từ |
| Chỉ voucher.create / stock.document / asset.manage | Không mở màn đầu kỳ dù dịch vụ cho | Mở màn, chỉ thẻ tương ứng dùng được |
| Chỉ data.import | Không mở | Không mở (không thẻ nào đủ quyền) |

Kiểm thử: `openingaccess.test.ts` (đọc 11 vai trò từ `SessionContext.cs` như matrix.mjs, thêm 8 quyền đơn của CSV), `Permission23Tests` (hai bước tách riêng; nhiều vai trò cộng gộp; người ngừng hoạt động; công ty khác), `SetupReviewTests` cập nhật thứ tự bước (thêm `operation`).

## Chưa làm

- Phiên đăng nhập E2E theo từng vai trò cho 19 cấu hình: chưa viết; kiểm bằng kiểm thử hàm `canSeeScreen`, `canCreateAt`, `missingFor` trên cùng danh mục vai trò của máy chủ.
- Không đổi quyền mặc định, không thêm quyền; nếu sau này muốn quyền chuyển số đầu kỳ riêng hay luồng cấu hình tối thiểu cho ADMIN thì cần chị quyết lại.
