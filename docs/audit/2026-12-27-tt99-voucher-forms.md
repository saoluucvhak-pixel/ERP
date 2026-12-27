# Mẫu chứng từ Phụ lục I theo Thông tư 99 — 27/12/2026


Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi hạch toán.

**Nguồn hình mẫu:** Phụ lục I của bản gốc Thông tư 99/2025/TT-BTC, Công báo 1563+1564 ngày 16/11/2025, trang 58 đến 94. Đã đọc bản gốc của đủ 33 mẫu: tiêu đề, cột, ký hiệu cột, dòng cộng, phần ký. Các chỗ khác nhau đã sửa theo bản gốc:

- 03-VT: chỉ hai người ký, đại diện bộ phận có nhu cầu kiểm nghiệm và đại diện bộ phận cung cấp dịch vụ kiểm nghiệm.
- 05-VT, 05-TSCĐ: tên là "Biên bản tổng hợp kiểm kê"; 05-VT gộp Thừa, Thiếu dưới Chênh lệch, người ký cuối là Trưởng ban/Chủ tịch Hội đồng kiểm kê; dòng cộng của 05-TSCĐ không cộng số lượng.
- 01-LĐTL: Người lập bảng; cột 1 là ngạch bậc lương hoặc cấp bậc chức vụ; Số tiền và Ký nhận nằm dưới Kỳ II được lĩnh.
- 01-TSCĐ: thêm dòng căn cứ quyết định, tên cột theo bản gốc.
- 02-LĐTL: cột Ký nhận nằm dưới Mức thưởng, dòng cộng ghi x ở các cột chữ.
- 03-TT ghi Địa chỉ; giám đốc ở 02-VT, 03-TT, 04-TT, 05-VT, 01-LĐTL chỉ ký, họ tên, không ghi đóng dấu; 08a-TT, 01-TT, 02-TT sửa câu chữ.

Chỗ phần mềm cố ý ghi khác bản gốc: góc trái in thêm mã số thuế, địa chỉ công ty theo mẫu in đã khai; bảng lương tách BHXH (cột 13), BHYT, BHTN, khoản khác (cột 14a, 14b, 14c, vì cột 14 của mẫu để mở) và cột 16 ghi "Cộng khấu trừ", theo ý kế toán trưởng 27/12/2026; 05-VT có thêm dòng Kho; phiếu thu, chi có thêm mã số thuế. Mẫu cho phép doanh nghiệp tự thiết kế biểu mẫu chứng từ (ghi chú cuối mỗi mẫu).

## Các sổ S35, S36, S37, S51, S52

Đã có trong `main` từ PR 157 (`2026-12-27-detail-book-forms.md`), nên đợt này không thêm màn thứ hai. Đợt này thêm test đối chiếu chéo: số dư, phát sinh của S36, S37, S51, S52 bằng cả Bảng cân đối số phát sinh lẫn Sổ Cái (`ClosingChain137Tests.BookTieOut.cs`). S35 đã có ca so với tài khoản doanh thu, giảm trừ và giá vốn.

Tên đúng theo Phụ lục III: S35 Sổ chi tiết bán hàng, S36 Sổ chi phí sản xuất, kinh doanh, S37 Thẻ tính giá thành, S51 Sổ theo dõi chi tiết vốn đầu tư của chủ sở hữu, S52 Sổ chi phí đầu tư xây dựng. Tiền vay là S34, thanh toán là S31 đến S33.

## Mẫu chứng từ

Phụ lục I có 33 mẫu (08-TT tách 08a, 08b). 21 mẫu có số liệu, 12 mẫu chỉ in trống. Cả 33 mẫu in trống được ở Thiết lập, Mẫu in, Danh mục bản in.

Mỗi mẫu có nút In và Xuất Excel; lưu PDF bằng hộp thoại in. Logo, số liên, khổ giấy, chức danh ký theo mẫu in của công ty (Thiết lập, Mẫu in).

| Mẫu | Mở ở | Ô để trống vì phần mềm chưa có dữ liệu |
|---|---|---|
| 01-TT, 02-TT Phiếu thu, chi | Chứng từ | Quyển số |
| 03-TT, 04-TT Đề nghị, thanh toán tạm ứng | Tạm ứng | Bộ phận; số tạm ứng các kỳ trước chưa chi hết |
| 08a-TT Bảng kiểm kê quỹ (VND) | Kiểm kê quỹ | Giờ kiểm kê, kết luận |
| 01-VT, 02-VT Phiếu nhập, xuất kho | Kho | Số lượng theo chứng từ (theo yêu cầu) |
| 03-VT Biên bản kiểm nghiệm | Mua hàng | Phương thức kiểm nghiệm |
| 05-VT Biên bản kiểm kê vật tư | Kho, Kiểm kê | Phẩm chất. Dòng chưa kiểm hoặc phiếu còn chờ tính giá thì để trống giá trị thừa, thiếu và không cộng |
| 01-LĐTL Bảng thanh toán tiền lương | Lương | Bậc, hệ số, công, sản phẩm, phụ cấp, tạm ứng kỳ I |
| 01-TSCĐ Biên bản giao nhận | Mua sắm, bàn giao | Các thành phần của nguyên giá |
| 05-TSCĐ Biên bản kiểm kê TSCĐ | Mua sắm, bàn giao | Ban kiểm kê |
| 05-TT Giấy đề nghị thanh toán | Ngân hàng, lệnh thanh toán | Người đề nghị, bộ phận |
| 06-TT Biên lai thu tiền | Chứng từ, phiếu thu | Quyển số |
| 09-TT Bảng kê chi tiền | Chứng từ, phiếu chi | Người chi; số hiệu, ngày chứng từ gốc |
| 07-VT Phân bổ vật liệu, dụng cụ | Kho, Nhập – xuất – tồn (chọn tháng) | Giá hạch toán |
| 02-TSCĐ Biên bản thanh lý | Tài sản, thẻ đã ghi giảm | Ban thanh lý, chi phí thanh lý, giá trị thu hồi |
| 03-TSCĐ Bàn giao sửa chữa | Mua sắm, bàn giao, phiếu đã nghiệm thu | Kết quả kiểm tra |
| 06-TSCĐ Tính và phân bổ khấu hao | Khấu hao (chọn tháng) | Tỷ lệ khấu hao |
| 07-LĐTL Bảng kê trích nộp | Lương | Quỹ lương trích, phần công đoàn cấp trên và để lại |
| 08-LĐTL Phân bổ tiền lương | Lương | Các khoản khác của TK 334, TK 335 |

Bổ sung cùng ngày: mười hai mẫu dưới đây đã có màn nhập số liệu, xem `2026-12-27-form-records.md`.

Mười hai mẫu chỉ in trống vì phần mềm chưa có dữ liệu nguồn: 02-LĐTL, 03-LĐTL, 04-LĐTL, 05-LĐTL, 06-LĐTL, 04-VT, 06-VT, 01-BH, 02-BH, 07-TT, 08b-TT, 04-TSCĐ.

- 07-VT lấy phiếu xuất đã ghi sổ trong tháng, trừ phiếu đảo và vật tư sản xuất nhập lại kho, không tính hàng trả nhà cung cấp, cộng phần phân bổ công cụ, chi phí trả trước. Dòng chưa tính giá không vào bảng và được báo số dòng. Phần chênh giá hóa đơn mua ghi vào giá vốn sau khi xuất không phải phiếu xuất nên không nằm trong bảng.
- 06-TSCĐ: tháng trước + tăng - giảm = tháng này ở mọi cột. Tháng chưa chạy khấu hao thì in có dấu báo.
- 07-LĐTL, 08-LĐTL chỉ có số tổng, không có tên người.
- Mẫu trống dựng từ chính hàm của mẫu có số liệu rồi bỏ số (`web/src/blankforms.ts`), nên cột không khai hai lần. Mẫu gốc in ngang thì in ngang. 08-LĐTL trống dài hai trang như bản gốc.
- Sửa lỗi có sẵn: nút Gửi duyệt, Duyệt của phiếu sửa chữa tài sản luôn bị từ chối vì máy chủ không trả số phiên bản dòng.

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

Chỗ nhập liệu cho 12 mẫu đang in trống (làm ở đợt sau). Mẫu HTKK 05-2, 05-3, 03-3A, 03-8 và quyết toán theo Thông tư 89 giữ nguyên. Chưa mở tệp bằng Microsoft Excel, chưa in ra giấy, chưa đối chiếu dữ liệu thật.

## Kiểm thử

- Tích hợp SQLite 982/982, PostgreSQL 16 982/982, domain 199/199, frontend 392/392, lint 0, build đạt.
- E2E toàn bộ 211/211. `tt99-forms.e2e.mjs` in đủ 33 mẫu trống, in 21 mẫu có số liệu, tải Excel các mẫu, bấm Gửi duyệt và Duyệt phiếu sửa chữa trên màn, kiểm người không có quyền xem lương vẫn in được 07, 08-LĐTL mà không thấy tên.
- 07-VT, 08-LĐTL khớp sổ cái, 06-TSCĐ khớp lần chạy khấu hao: `InventoryTests`, `ProductionCostTests`, `PayrollTests.VoucherForms.cs`, `AssetTests.VoucherForms.cs`.
- Các bộ trên chạy trước khi đưa PR 156 vào nhánh; sau đó chạy lại frontend và các ca liên quan, bộ đầy đủ do CI của commit cuối chạy.
- Đã xem PDF thật của 33 mẫu trống và chín mẫu mới.
