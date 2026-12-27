# Mẫu chứng từ Phụ lục I và sổ S35, S36, S37, S51, S52 theo Thông tư 99 — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi hạch toán.

**Nguồn hình mẫu:** cột, chỉ tiêu và phần ký lấy từ một trang đăng lại Thông tư 99/2025/TT-BTC, vì hai máy chủ văn bản của Chính phủ không tải được tệp trong ngày làm. Chưa so từng mẫu với bản gốc. Kế toán trưởng cần đối chiếu trước khi dùng chính thức.

## Tên mẫu sổ đúng theo Phụ lục III

| Mẫu | Tên trong Thông tư | Khác với yêu cầu ban đầu |
|---|---|---|
| S35-DN | Sổ chi tiết bán hàng | Không phải sổ chi phí |
| S36-DN | Sổ chi phí sản xuất, kinh doanh | |
| S37-DN | Thẻ tính giá thành sản phẩm, dịch vụ | |
| S51-DN | Sổ theo dõi chi tiết vốn đầu tư của chủ sở hữu | Không gồm thanh toán, tiền vay |
| S52-DN | Sổ chi phí đầu tư xây dựng | Không phải sổ thanh toán |

Tiền vay là S34, thanh toán là S31 đến S33, đã có từ đợt 26/12/2026.

## Sổ mới

Nơi mở: Tổng hợp & Tài chính, nhóm Sổ kế toán, "Sổ chi phí, vốn, bán hàng"; hoặc Ctrl+K gõ s35, s36, s37, s51, s52. Quyền `report.view`. Xem, in, xuất Excel dùng chung `BookTable`, `BookExport`; cột khai ở `web/src/bookform.ts`.

| Sổ | Nguồn số liệu | Đối chiếu trong test |
|---|---|---|
| S35 | Hóa đơn bán đã ghi sổ, giá vốn của phiếu kho liên kết | Cộng phần ngoài hóa đơn bằng phát sinh tài khoản doanh thu, giảm trừ |
| S36 | Sổ cái và bảng cân đối số phát sinh của tài khoản đã chọn | Số dư, phát sinh bằng bảng cân đối |
| S37 | Chứng từ tính giá thành của đối tượng | Dở dang đầu, cuối và phát sinh khớp tài khoản dở dang |
| S51 | Tài khoản 411 và tài khoản theo vai trò Vốn góp | Bốn cột cộng lại bằng bảng cân đối |
| S52 | Tài khoản 241 đã chọn | Cộng kỳ, lũy kế, số dư bằng bảng cân đối |

## Mẫu chứng từ

Mỗi mẫu có nút In và Xuất Excel; lưu PDF bằng hộp thoại in. Logo, số liên, khổ giấy, chức danh ký theo mẫu in của công ty (Thiết lập, Mẫu in).

| Mẫu | Mở ở | Ô để trống vì phần mềm chưa có dữ liệu |
|---|---|---|
| 01-TT, 02-TT Phiếu thu, chi | Chứng từ | Quyển số |
| 03-TT, 04-TT Đề nghị, thanh toán tạm ứng | Tạm ứng | Bộ phận; số tạm ứng các kỳ trước chưa chi hết |
| 08a-TT Bảng kiểm kê quỹ (VND) | Kiểm kê quỹ | Giờ kiểm kê, kết luận |
| 01-VT, 02-VT Phiếu nhập, xuất kho | Kho | Số lượng theo chứng từ (theo yêu cầu) |
| 03-VT Biên bản kiểm nghiệm | Mua hàng | Phương thức kiểm nghiệm |
| 05-VT Biên bản kiểm kê vật tư | Kho, Kiểm kê | Đơn giá, giá trị thừa thiếu, phẩm chất |
| 01-LĐTL Bảng thanh toán tiền lương | Lương | Bậc, hệ số, công, sản phẩm, phụ cấp, tạm ứng kỳ I |
| 01-TSCĐ Biên bản giao nhận | Mua sắm, bàn giao | Các thành phần của nguyên giá |
| 05-TSCĐ Biên bản kiểm kê TSCĐ | Mua sắm, bàn giao | Ban kiểm kê |

- Ký hiệu mẫu chỉ in ở năm theo Thông tư 99. Năm theo Thông tư 133 in "Mẫu in nội bộ".
- Báo Có, báo Nợ, phiếu kế toán, chuyển kho và ủy nhiệm chi không có trong Phụ lục I nên vẫn là mẫu nội bộ.
- Số tiền phiếu thu, chi là tiền thật vào, ra. Tài khoản Nợ, Có của phiếu kho lấy từ dòng sổ cái đã ghi, phiếu nháp để trống.
- Bảng lương có tên từng người: máy chủ đòi `sensitive.view`; xuất Excel đòi thêm `data.export` và được ghi nhật ký.

## Điểm kế toán cần đối chiếu bằng sổ thật

1. S35: cột Thuế trong các khoản tính trừ để trống vì phần mềm không ghi riêng thuế tiêu thụ đặc biệt, xuất khẩu. Đơn giá của dòng có chiết khấu hoặc ngoại tệ là thành tiền chia số lượng. Mỗi mặt hàng một sổ; để "Tất cả mặt hàng" thì bản in có dòng nhắc.
2. S35: doanh thu ghi bằng bút toán tay không gắn được với mặt hàng, sổ nêu riêng ở phần ngoài hóa đơn.
3. S36: có hơn bảy tài khoản chia ra thì cột cuối gộp phần còn lại. Bút toán nhiều tài khoản đối ứng không tách được cũng nằm ở cột này.
4. S37: chỉ chi phí phát sinh trong kỳ chia được theo khoản mục; dở dang và giá thành có một số tổng.
5. S51: tài khoản 411 không theo số hiệu 4111, 4112, 4113 và không gắn vai trò Vốn góp thì vào cột Vốn khác.
6. S52: ghi Có là số âm, nên lũy kế từ khởi công bằng số dư cuối kỳ. Tài khoản chưa gắn nhãn `XD_XL`, `XD_TBL`, `XD_TBK`, `XD_CC`, `XD_KH` chỉ nằm ở cột Tổng số. Sau khi quyết toán công trình thì lũy kế về 0; cần xác nhận cách ghi này.
7. 01-VT: Nợ, Có của phiếu nhập theo đúng bút toán của phần mềm, nên hàng về trước hóa đơn hiện tài khoản hàng về chưa có hóa đơn.

## Chưa làm

Sổ S61 đến S63, các sổ về thuế và các mẫu còn lại của Phụ lục I ngoài 12 mẫu ở bảng trên (ví dụ 04-VT, 06-VT, 07-VT, 02-LĐTL, 02-TSCĐ, 05-TT, 08b-TT). Mẫu HTKK 05-2, 05-3, 03-3A, 03-8 và quyết toán theo Thông tư 89 giữ nguyên. Chưa mở tệp bằng Microsoft Excel, chưa in ra giấy.

## Kiểm thử

KIEMTHU
