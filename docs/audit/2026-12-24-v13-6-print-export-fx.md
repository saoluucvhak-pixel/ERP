# Mẫu in, tệp Excel và bảng giải trình tỷ giá (prompt V13.6, mục 25 đến 28) — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION`: chỉ thử bằng dữ liệu giả lập. Bố cục chờ kế toán trưởng duyệt.

## Đã làm

| Phần | Trước | Nay |
|---|---|---|
| Phiếu thu, chi | In tổng Nợ làm số tiền | In tiền thật vào, ra tài khoản tiền; có nguyên tệ, tỷ giá, số chứng từ gốc kèm theo |
| Tên trên phiếu | Lấy danh mục hiện nay | Lấy tên, địa chỉ lưu lúc ghi sổ (`DocumentPrintFacts`, không sửa được) |
| Phiếu kho | Không có đơn giá, giá trị | Có; người không có quyền xem giá trị thì để trống từ máy chủ |
| Ủy nhiệm chi | Thiếu ngân hàng bên trả | Đủ hai bên, tiền bằng chữ, dòng cảnh báo theo trạng thái lệnh |
| Bộ báo cáo tài chính | Nhãn "Kỳ này", "Kỳ so sánh"; cột Thuyết minh chứa lời giải thích công thức | Nhãn cột, tên mẫu, căn cứ ban hành, dòng ngày và người ký theo mẫu đăng Công báo của từng thông tư |
| Bố cục | Bảng rộng bị cắt hoặc chữ quá nhỏ | Tự chọn dọc, ngang, chữ từ 9 pt, tách nhóm cột có lặp cột khóa, "Trang x/y", ô ký không tách trang |
| Thư viện mẫu in | Không có | Thiết lập → Mẫu in: nhân bản, sửa, in thử, người khác duyệt, áp dụng từ ngày, về bản chuẩn |
| Excel | Một trang, số dài mất chữ số | Trang trình bày và trang dữ liệu, bảng phụ riêng trang, MST và số tài khoản là chữ, quá giới hạn dòng thì tách trang |
| Giải trình tỷ giá | Không có | Ngoại tệ → Bảng giải trình chênh lệch tỷ giá: từng khoản, tổng theo loại tiền, so với sổ cái, khoản chưa đánh giá và lý do loại trừ |

Migration `Phase41PrintTemplates` cho SQLite và PostgreSQL. Công thức báo cáo, định khoản, quyền của vai trò mặc định không đổi.

## Đối chiếu bản in với mẫu Công báo

Nguồn: Công báo 1577+1578, 1579+1580 ngày 16/11/2025 (TT 99/2025) và 1103+1104, 1105+1106 ngày 12/10/2016 (TT 133/2016), tải lại từ congbao.chinhphu.vn. Mã SHA-256 của bản Word 1577+1578 và hai tệp TT 133 trùng số ghi trong `legal/`.

| Điểm | TT 99 | TT 133 |
|---|---|---|
| Căn cứ | Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 | Ban hành theo Thông tư số 133/2016/TT-BTC ngày 26/8/2016 |
| Cột B01 | Số cuối năm, Số đầu năm; giữa niên độ: Số cuối quý, Số đầu năm | Số cuối năm, Số đầu năm |
| Cột B02, B03 | Năm nay, Năm trước; giữa niên độ thêm tầng Quý và Lũy kế | Năm nay, Năm trước |
| Dòng ngày | Phê duyệt, ngày… | Lập, ngày… |
| Người ký đầu | Người lập | Người lập biểu |
| Số âm | Trong ngoặc đơn | Trong ngoặc đơn |

- Nhãn "Số cuối năm", "Năm nay" chỉ in khi kỳ đang in đúng là niên độ; kỳ khác in ngày thật.
- Lời giải thích cách lấy số không còn nằm ở cột Thuyết minh của bản in. Trong Excel nó ở cột cuối "Cách lấy số". Cột Thuyết minh chỉ in số tham chiếu dạng `V.1` nếu mẫu có khai.
- Bảng B09 bỏ cột mã của phần mềm (V1.1), không kèm cột kỳ so sánh khi mẫu đã có cột đầu năm, cuối năm. Biến động vốn chủ sở hữu in hai bảng: năm trước, năm nay.
- Kiểm tra số liệu không đạt được in ngay đầu báo cáo.
- Bản in nêu "Mẫu … chưa được xác minh" cho tới khi chị xác minh mẫu.

## Nghiệm thu IN01 đến IN10

Tệp thật do test giao diện sinh: `web/e2e/output.e2e.mjs`, `web/e2e/statements.e2e.mjs` (đặt `E2E_OUT=<thư mục>` để giữ tệp).

| Mã | Kết quả | Bằng chứng, phần chưa kiểm tra |
|---|---|---|
| IN01 | Đạt | Phiếu chi VND, phiếu có chiết khấu (tổng Nợ 1.000.000, tiền chi 980.000), phiếu thu USD, phiếu kho, ủy nhiệm chi |
| IN02 | Đạt | In lại giữ tên, địa chỉ cũ; đổi công ty khi bản in đang tải thì không in |
| IN03 | Đạt | 1, 10, 11, 18 cột; 0, 1, 48, 500 dòng; đã xem ảnh từng dạng |
| IN04 | Một phần | Bảy bộ ở trên, mở PDF và xem trang. Nhãn cột, căn cứ, phần ký đã so với Công báo. Chưa so lại từng dòng chỉ tiêu trong đợt này; phần lời B09 chỉ có một mục thử |
| IN05 | Đạt | Test `xlsx.test.ts`; mở lại hai tệp bằng openpyxl và LibreOffice. Chưa mở bằng Microsoft Excel |
| IN06 | Đạt | 125 chứng từ, chọn 123, lập thêm chứng từ và sửa một chứng từ đã chọn trong lúc đang mở màn: tệp, bản in và màn đều đúng 123 dòng, số đọc lại từ máy chủ |
| IN07 | Một phần | Bản nháp, chưa duyệt, đã hủy, chưa xác minh, chưa chốt, không có dòng đều có chữ báo. Bản đã được thay thế: chưa kiểm tra |
| IN08 | Đạt | TG01 đến TG08 và bảng in, Excel khớp sổ |
| IN09 | Một phần | PDF dựng ngoại tuyến, máy không có Times New Roman vẫn đọc được, tên dài, ô ký sát cuối trang. Chưa in ra giấy đen trắng |
| IN10 | Một phần | Thu quyền đúng lúc đang xuất Cân đối phát sinh thì máy chủ từ chối, không có tệp (`roles.e2e.mjs`). Chưa thử riêng trên bảng lương |

TG01 đến TG08: mỗi ca một test ở `FxTests.Explanation.cs`, số kỳ vọng lấy đúng bảng 27.2 của prompt.

## Kiểm thử

- Nghiệp vụ (Domain) 162/162. Tích hợp SQLite 713/713, PostgreSQL 16 713/713.
- Giao diện 228/228, build đạt, lint 0.
- E2E đủ: 109/110. Ca đỏ do ô "Số chứng từ gốc kèm theo" mới chen vào giữa Diễn giải và dòng hạch toán, làm phím Enter dừng ở ô đó. Đã đưa ô lên trước Diễn giải; chạy lại tệp có ca đỏ đạt 7/7. Hai ca thêm sau lượt chạy đủ (IN02 đổi công ty, IN10 thu quyền) đạt khi chạy riêng.

## Giới hạn

- In qua hộp thoại của trình duyệt; phần mềm không biết người dùng đã in thật hay chưa.
- Chứng từ ghi sổ trước bản này không có tên lưu lúc ghi sổ: bản in lấy tên hiện nay và ghi rõ điều đó.
- Mẫu phiếu thu, chi, kho, ủy nhiệm chi là mẫu nội bộ, chưa đối chiếu mẫu chứng từ của thông tư hay của ngân hàng.

## Phần bổ sung — 25/12/2026

### Đã làm

- **In, xuất chứng từ đã chọn:** đọc lại đúng các chứng từ đã chọn ngay trước khi in, xuất (`POST /api/vouchers/pick`). Chứng từ đã đổi hoặc không còn đọc được thì dừng, nêu số chứng từ để xem lại. Thanh lựa chọn hiện tổng tiền.
- **Logo:** thêm ở Thiết lập → Mẫu in, tệp PNG hoặc JPG đến 300 KB. Logo gắn với bản mẫu đã duyệt và không sửa được, nên chứng từ cũ in lại vẫn mang logo của mẫu lúc đó. Không in chữ ký hay con dấu.
- **Tùy chọn in riêng:** nút "Tùy chọn in" ở thanh bên: khổ giấy, chiều giấy, số liên, cỡ chữ, in màu hay đen trắng. Chỉ đổi giấy của người chọn, không đổi nội dung, tên mẫu, căn cứ hay phần ký; lưu ở máy chủ theo người và công ty.
- **Bảng tỷ giá tới chỉ tiêu báo cáo:** mỗi chỉ tiêu của B01, B02, B03, B09 có số trên báo cáo, phần do tỷ giá đã thực hiện, phần do đánh giá lại; bấm tên mẫu để mở báo cáo cùng kỳ. Có trong bản in và trang riêng của Excel. Cách tính: chạy lại đúng mẫu đang dùng sau khi bỏ phần tỷ giá khỏi sổ rồi lấy hiệu, không có công thức thứ hai (`FxStatementLinkService`, `ReportService.ImpactAsync`). Có theo dõi qua kết chuyển 413, 515, 635, 911, 421.
- Bảng nói rõ: phần chênh lệch chưa vào lợi nhuận trước thuế và lý do, mẫu chưa nạp, chỉ tiêu đang lỗi, bút toán không tách được.

Migration `Phase42PrintLogos` cho SQLite và PostgreSQL. Quyền của vai trò mặc định không đổi.

### Lãi, lỗ đánh giá lại kết chuyển từ 413 vào B02 (chị chốt 25/12/2026)

Trước đây mẫu B02 bỏ mọi chứng từ kết chuyển (CLS), kể cả bước 413 sang 515, 635 do phần mềm lập, nên lãi, lỗ đánh giá lại có ở lợi nhuận trên B01 mà không có ở B02. Chị chọn đưa vào B02.

- Các hàm `NET_` của mẫu nay tính bước chuyển từ tài khoản đánh giá lại (vai trò `FX_REVALUATION`), cả khi đảo; các bước còn lại của chứng từ kết chuyển vẫn bị loại (`RevaluationClosing`). Không đổi bút toán, công thức mẫu hay số dư.
- Ảnh hưởng: B02 (22, 23; TT 133: 21, 22), lợi nhuận ở B03 gián tiếp và B09, và số lấy từ B02 vào phụ lục 03-1A, tỷ số phân tích, Tổng quan. Kỳ cũ có bước này, khi lập lại sẽ ra số mới; bản đã chốt giữ nguyên.
- Để B03 gián tiếp loại đúng phần chưa phải tiền, tài khoản nhận phải là tài khoản chi tiết riêng mang nhãn `DGL`. Chưa có nhãn thì bảng tỷ giá cảnh báo. Có nhãn: thử lãi 22.000 và lỗ 38.000, lợi nhuận B02 thay đổi đúng, lưu chuyển tiền giữ nguyên và bằng phương pháp trực tiếp.
- Chứng từ kết chuyển ghi tay gộp nhiều tài khoản hai bên thì không tách chắc chắn được: giữ cách cũ và bảng tỷ giá nêu số chứng từ.

### Giới hạn của phần bổ sung

- Tiền đã thu, chi và công nợ đã tất toán ghi theo số thật, nên phần đã thực hiện chỉ hiện ở doanh thu, chi phí tài chính và lợi nhuận.
- Logo chưa thử in ra giấy.
- Chưa mở tệp bằng Microsoft Excel.

### Kiểm thử phần bổ sung

- Nghiệp vụ (Domain) 162/162. Tích hợp SQLite 719/719, PostgreSQL 16 719/719. Giao diện 233/233, build đạt, lint 0.
- E2E đủ: 113/114. Ca đỏ (danh sách việc cần làm) do 126 chứng từ nháp của ca IN06 để lại đẩy việc khác khỏi 20 dòng đầu. Ca IN06 nay tự hủy nháp thử; chạy lại hai tệp liên quan đạt 29/29.
