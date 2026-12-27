# Chứng từ kế toán theo Phụ lục I Thông tư 99/2025/TT-BTC — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới.

Căn cứ: Phụ lục I, trang 1563+1564 của bản đăng chính thức (SHA-256 `9aa44ed7a5aed27f18001df6e163858332ede3c4280397faf74fba01c1ccc86d`). Theo Điều 9, mẫu chứng từ để tham khảo, doanh nghiệp được sửa.

## Đã làm

33 mẫu khai ở `web/src/voucherforms.ts` (08-TT có hai mẫu 08a, 08b). Mẫu nào cũng in trống được ở Thiết lập → Mẫu in → Danh mục bản in.

| Mẫu | In có số liệu ở đâu |
|---|---|
| 01-TT, 02-TT | Phiếu thu, phiếu chi (Nợ, Có, ngoại tệ, tỷ giá, số quy đổi) |
| 03-TT, 04-TT | Tạm ứng → Xem |
| 05-TT | Lệnh thanh toán ngân hàng |
| 06-TT, 09-TT | Phiếu thu; phiếu chi |
| 08a-TT | Kiểm kê quỹ → Xem / In |
| 01-VT, 02-VT | Phiếu nhập, phiếu xuất kho |
| 03-VT | Mua hàng → biên bản kiểm nghiệm |
| 05-VT | Kiểm kê kho; kiểm kê công cụ dụng cụ |
| 07-VT | Kho → Nhập – xuất – tồn, theo tháng |
| 01, 02, 03, 05, 06-TSCĐ | Bàn giao, thanh lý, sửa chữa, kiểm kê, khấu hao |
| 01, 07, 08-LĐTL | Bảng lương đã nhập |

Chỉ in trống, vì phần mềm chưa có dữ liệu: 02 đến 06-LĐTL, 04-VT, 06-VT, 01-BH, 02-BH, 07-TT, 08b-TT, 04-TSCĐ.

## Nguyên tắc số liệu

- Ô không có số liệu thì để trống để ghi tay, không in 0.
- Số lấy từ sổ: 07-VT khớp phát sinh của phiếu xuất (đã trừ phiếu đảo, không tính hàng trả nhà cung cấp, dòng chưa tính giá thì báo số dòng); 06-TSCĐ: tháng trước + tăng − giảm = tháng này ở mọi cột; 08-LĐTL khớp sổ cái của từng tài khoản.
- Tên người trên bảng lương chỉ có khi được xem dữ liệu nhạy cảm; 07, 08-LĐTL chỉ có số tổng.
- Ký hiệu mẫu chỉ in khi năm của chứng từ theo TT99 và công ty giữ ô ký của mẫu. Còn lại in là mẫu nội bộ.
- Chứng từ ngân hàng, chứng từ khác, chuyển kho giữ bản in nội bộ vì thông tư không có mẫu riêng.

## Kiểm tra

- `web/src/voucherforms.test.ts`, `formfill.test.ts`; `VoucherForms` ở các test tài sản, lương, kho, in.
- `web/e2e/voucherforms.e2e.mjs` in PDF thật 33 mẫu trống và 19 chứng từ có số liệu; đặt `E2E_OUT` để giữ tệp xem.

## Lỗi có sẵn đã sửa

- Phiếu sửa chữa tài sản: danh sách máy chủ trả về thiếu số phiên bản nên nút "Gửi duyệt" và "Duyệt" luôn bị từ chối. Đã thêm `RowVersion` vào `AssetRepairView`; E2E bấm hai nút này trên màn.

## Chưa làm

- Chưa đối chiếu với chứng từ thật của công ty.
- 02 đến 06-LĐTL cần dữ liệu chấm công, thưởng; gói lương hiện chỉ có tổng thu nhập từng người.
