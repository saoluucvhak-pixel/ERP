# Mẫu chứng từ Phụ lục I theo Thông tư 99 — 27/12/2026


Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi hạch toán.

**Nguồn hình mẫu:** Phụ lục I của bản gốc Thông tư 99/2025/TT-BTC, Công báo 1563+1564 ngày 16/11/2025, trang 58 đến 94. Đã so từng mẫu trong 12 mẫu với bản gốc: tiêu đề, cột, ký hiệu cột, dòng cộng, phần ký. Các chỗ khác nhau đã sửa theo bản gốc:

- 03-VT: chỉ hai người ký, đại diện bộ phận có nhu cầu kiểm nghiệm và đại diện bộ phận cung cấp dịch vụ kiểm nghiệm.
- 05-VT, 05-TSCĐ: tên là "Biên bản tổng hợp kiểm kê"; 05-VT gộp Thừa, Thiếu dưới Chênh lệch, người ký cuối là Trưởng ban/Chủ tịch Hội đồng kiểm kê; dòng cộng của 05-TSCĐ không cộng số lượng.
- 01-LĐTL: Người lập bảng; cột 1 là ngạch bậc lương hoặc cấp bậc chức vụ; Số tiền và Ký nhận nằm dưới Kỳ II được lĩnh.
- 01-TSCĐ: thêm dòng căn cứ quyết định, tên cột theo bản gốc.
- 03-TT ghi Địa chỉ; giám đốc ở 02-VT, 03-TT, 04-TT, 05-VT, 01-LĐTL chỉ ký, họ tên, không ghi đóng dấu; 08a-TT, 01-TT, 02-TT sửa câu chữ.

Chỗ phần mềm cố ý ghi khác bản gốc: góc trái in thêm mã số thuế, địa chỉ công ty theo mẫu in đã khai; bảng lương tách BHXH (cột 13), BHYT, BHTN, khoản khác (cột 14a, 14b, 14c, vì cột 14 của mẫu để mở) và cột 16 ghi "Cộng khấu trừ", theo ý kế toán trưởng 27/12/2026; 05-VT có thêm dòng Kho; phiếu thu, chi có thêm mã số thuế. Mẫu cho phép doanh nghiệp tự thiết kế biểu mẫu chứng từ (ghi chú cuối mỗi mẫu).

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

- Dòng "Bộ phận" in dưới tên công ty, để chấm cho người lập ghi tay; 01-TT, 02-TT không có vì mẫu gốc ghi địa chỉ.
- Bảng lương rộng hơn khổ A4 ngang thì tách hai bảng trên cùng tờ: cột 1 đến 10, rồi cột 11 đến ký nhận, nên tổng số, khấu trừ và số được lĩnh luôn nằm cạnh nhau.
- Ký hiệu mẫu chỉ in ở năm theo Thông tư 99. Năm theo Thông tư 133 in "Mẫu in nội bộ".
- Báo Có, báo Nợ, phiếu kế toán, chuyển kho và ủy nhiệm chi không có trong Phụ lục I nên vẫn là mẫu nội bộ.
- Số tiền phiếu thu, chi là tiền thật vào, ra. Tài khoản Nợ, Có của phiếu kho lấy từ dòng sổ cái đã ghi, phiếu nháp để trống.
- Bảng lương có tên từng người: máy chủ đòi `sensitive.view`; xuất Excel đòi thêm `data.export` và được ghi nhật ký.

## Điểm kế toán cần đối chiếu

1. Các chỗ cố ý ghi khác bản gốc nêu ở đầu tài liệu có phù hợp với công ty không.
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
- Sau khi sửa theo bản gốc: frontend 378/378, lint 0, build đạt, E2E `tt99-forms` 6/6, `output` 9/9. Chỉ sửa giao diện nên không chạy lại test máy chủ.
