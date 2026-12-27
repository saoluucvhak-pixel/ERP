# Mẫu chứng từ Phụ lục I theo Thông tư 99 — 27/12/2026


Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi hạch toán.

**Nguồn hình mẫu:** cột, chỉ tiêu và phần ký lấy từ một trang đăng lại Thông tư 99/2025/TT-BTC, vì hai máy chủ văn bản của Chính phủ không tải được tệp trong ngày làm. Chưa so từng mẫu với bản gốc. Kế toán trưởng cần đối chiếu trước khi dùng chính thức.

## Các sổ S35, S36, S37, S51, S52

Đã có trong `main` từ PR 157 (`2026-12-27-detail-book-forms.md`), nên đợt này không thêm màn thứ hai. Đợt này thêm test đối chiếu chéo: số dư, phát sinh của S36, S37, S51, S52 bằng cả Bảng cân đối số phát sinh lẫn Sổ Cái (`ClosingChain137Tests.BookTieOut.cs`). S35 đã có ca so với tài khoản doanh thu, giảm trừ và giá vốn.

Tên đúng theo Phụ lục III: S35 Sổ chi tiết bán hàng, S36 Sổ chi phí sản xuất, kinh doanh, S37 Thẻ tính giá thành, S51 Sổ theo dõi chi tiết vốn đầu tư của chủ sở hữu, S52 Sổ chi phí đầu tư xây dựng. Tiền vay là S34, thanh toán là S31 đến S33.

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

## Điểm kế toán cần đối chiếu

1. So tiêu đề cột, dòng, phần ký của 12 mẫu với bản gốc Phụ lục I.
2. 01-VT: Nợ, Có theo đúng bút toán của phần mềm, nên hàng về trước hóa đơn hiện tài khoản hàng về chưa có hóa đơn.
3. 01-LĐTL: phần mềm chỉ nhận tổng thu nhập và các khoản trừ từ tệp lương, nên cột 1 đến 10 để trống. Muốn đủ cột thì tệp lương phải gửi thêm chi tiết.
4. 05-VT: giá trị theo sổ là của đúng kho, đúng ngày; phiếu còn chưa tính giá thì để trống.
5. 05-TSCĐ: tài sản không thấy ghi chênh lệch âm toàn bộ nguyên giá và giá trị còn lại.

## Chưa làm

Các mẫu còn lại của Phụ lục I ngoài 12 mẫu ở bảng trên (ví dụ 04-VT, 06-VT, 07-VT, 02-LĐTL, 02-TSCĐ, 05-TT, 08b-TT). Mẫu HTKK 05-2, 05-3, 03-3A, 03-8 và quyết toán theo Thông tư 89 giữ nguyên. Chưa mở tệp bằng Microsoft Excel, chưa in ra giấy.

## Kiểm thử

- Tích hợp SQLite 974/974, domain 199/199, frontend 377/377, lint 0, build đạt.
- E2E toàn bộ 209/209, trong đó 6 ca mới ở `tt99-forms.e2e.mjs` (in đủ 12 mẫu, tải Excel 7 mẫu, quyền xem lương).
- PostgreSQL 16: 12/12 ca liên quan trên bản đã gộp PR 157. Bộ đầy đủ 969/969 đạt trước khi gộp PR 157, chưa chạy lại đầy đủ sau khi gộp, chờ CI.
- Thử phông chữ rộng như máy CI: hàng tab vẫn nằm trên một dòng. Ca này một lần quá giờ chờ khi máy đang chạy song song bộ PostgreSQL, chạy riêng thì đạt.
