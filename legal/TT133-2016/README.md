# Thông tư 133/2016/TT-BTC: Chế độ kế toán doanh nghiệp nhỏ và vừa

**Trạng thái:** đã trích từ bản Công báo ký số của Cổng Thông tin điện tử Chính phủ. **CHƯA được người có trách nhiệm xác minh.** Phần mềm nạp các mẫu này ở trạng thái nháp và không tự áp dụng vào sổ nào.

## Nguồn

- Thông tư số 133/2016/TT-BTC ngày 26/08/2016 của Bộ Tài chính, Công báo số 1099 đến 1108 ngày 12/10/2016. Mã SHA-256 từng tệp ở `nguon-sha256.txt`.
- **Hiệu lực (Điều 93):** năm tài chính bắt đầu từ hoặc sau 01/01/2017.
- **Sửa đổi đã tìm thấy:** Thông tư 46/2025/TT-BTC, Điều 3, viết lại Điều 10 (đăng ký sửa đổi chế độ kế toán) từ 01/07/2025. Không đổi hệ thống tài khoản hay mẫu báo cáo.

| Nội dung | Điều, phụ lục |
|---|---|
| Đối tượng áp dụng | Điều 2 |
| Chọn chế độ khác, thông báo cơ quan thuế, chuyển từ đầu năm | Điều 3 |
| Hệ thống tài khoản | Điều 11–68, Phụ lục 1 |
| Hệ thống báo cáo | Điều 71 |
| Cách lập từng chỉ tiêu | Điều 81 (hoạt động liên tục), Điều 82 (không liên tục), Điều 83 (F01) |
| Mẫu báo cáo | Phụ lục 2 |

## Hệ thống tài khoản

- `phu-luc-1-danh-muc-tai-khoan.csv` / `.json`: danh mục đúng như Phụ lục 1.
- `nhap-he-thong-tk-de-xuat.csv`: 123 tài khoản để nhập. Trong phần mềm: Thiết lập → Nhập từ Excel/CSV → **Lấy danh mục đề xuất của chế độ**. Các cột theo dõi đối tượng, công nợ, loại tiền, số dư âm là đề xuất quản lý của phần mềm, không phải quy định của Thông tư.
- Số hiệu trùng nhưng khác nghĩa so với TT99: `6421` (chi phí bán hàng), `6422` (chi phí quản lý doanh nghiệp), `3385` (bảo hiểm thất nghiệp), `3386` (nhận ký quỹ), `1386` (ký quỹ), `2112`, `2113` (TSCĐ thuê tài chính, vô hình), `3524` (dự phòng khác). Không có `521`, `641`, `622`, `623`, `627`, `212`, `213`, `244`, `344`, `221`, `222`.

## Đề xuất ánh xạ vai trò tài khoản (kế toán trưởng duyệt, không tự áp dụng)

| Vai trò | TK | Ghi chú |
|---|---|---|
| CASH_DEFAULT | 1111 | |
| AR_TRADE / AP_TRADE | 131 / 331 | Cần tách hàng về chưa có hóa đơn thì mở TK con của 331 |
| VAT_INPUT / VAT_OUTPUT | 1331 / 33311 | |
| SALES_REVENUE | 5111, 5112 hoặc 5113 | Theo mặt hàng |
| SALES_RETURNS, SALES_DISCOUNT, SALES_TRADE_DISCOUNT | 511 chi tiết | TT133 không có TK 521: các khoản giảm trừ ghi Nợ 511 và lên mã 02 của B02-DNN |
| COGS | 632 | |
| PAYROLL_EXPENSE_SELLING / ADMIN, GENERAL | 6421 / 6422 | |
| PAYROLL_EXPENSE_PRODUCTION | 154 | TT133 không có 622, 627 |
| PAYROLL_PAYABLE; SI / HI / UI / UNION | 334; 3383 / 3384 / 3385 / 3382 | UI khác TT99 (3386) |
| PAYROLL_PIT_PAYABLE | 3335 | |
| FX_REVALUATION; FX_REALIZED_GAIN / LOSS | 413; 515 / 635 | |
| BANK_FEE / BANK_INTEREST_INCOME | 6422 / 515 | |

Kết chuyển cuối kỳ: dùng mẫu gợi ý "mã TK theo TT133" ở Thiết lập → Hạch toán tự động (không có bước 521, không có 641).

## Khai báo chế độ

Quản trị → Chế độ kế toán → **Điền sẵn TT 133/2016**, xem lại rồi Khai báo. Xác minh là bước riêng, do người đã đối chiếu văn bản gốc thực hiện.

## Mẫu báo cáo

| Tệp | Mẫu | Dòng | Mức (Điều 71) |
|---|---|---|---|
| `mau-B01a-DNN.json` / `mau-B01b-DNN.json` | Báo cáo tình hình tài chính; chỉ dùng một trong hai. B01b tách ngắn hạn, dài hạn | 49 / 67 | Bắt buộc |
| `mau-B02-DNN.json` | Kết quả hoạt động kinh doanh | 16 | Bắt buộc |
| `mau-B09-DNN-*.json`, `mau-B09-DNN-thuyet-minh.md` | Thuyết minh: 5 bảng số liệu và khung phần lời | | Bắt buộc |
| `mau-F01-DNN.json` | Bảng cân đối tài khoản | 124 | Gửi kèm khi nộp cơ quan thuế |
| `mau-B03-DNN.json`, `mau-B03-DNN-gian-tiep.json` | Lưu chuyển tiền tệ trực tiếp, gián tiếp | 27 / 38 | Khuyến khích; thiếu không chặn chốt bộ |
| `mau-B01-DNNKLT.json`, `mau-B09-DNNKLT-*` | Khi không đáp ứng giả định hoạt động liên tục, dùng cùng B02-DNN | 40 | Bắt buộc trong trường hợp này |

Chưa có mẫu cho doanh nghiệp siêu nhỏ (DNSN trong TT133, TT132/2018, TT58/2026). Phần mềm báo chưa kèm bộ mẫu, không dùng mẫu DNN thay.

Nạp trong phần mềm: Báo cáo theo mẫu → Mẫu báo cáo → **Nạp bộ mẫu đi kèm**.

**Khác TT99 khi lấy số:**
- B01b: tổng tài sản mã 300, nợ phải trả 400, vốn 500, tổng nguồn vốn 600. B01a và B01-DNNKLT: 200, 300, 400, 500.
- B02: 22 là chi phí tài chính, 23 là chi phí lãi vay, 24 là chi phí quản lý kinh doanh (TT99 dùng 23, 24, 25, 26).
- Mã 02 của B02 là phát sinh Nợ 511, trừ phần thuế đối ứng 333 và trừ kết chuyển.

### Nhãn tài khoản

| Nhãn | Gắn cho | Dùng ở |
|---|---|---|
| `TDT` | Chi tiết 1281, 1288 là tương đương tiền | mã 110 |
| `CV` | Chi tiết 1288 là khoản cho vay | phải thu khác, không ở đầu tư nắm giữ đến ngày đáo hạn |
| `DH` | Phần dài hạn | B01b, B09 mục vay |
| `NO` | Chi tiết 4111 là cổ phiếu ưu đãi phân loại nợ phải trả | vay và nợ thuê tài chính |
| `LV` | Chi tiết 635 (lãi vay), 335 (lãi phải trả) | B02 mã 23, B03 |
| `TLTS` | Chi tiết 711, 811 thanh lý TSCĐ | B02 mã 31, 32 trình bày thuần; B03 |
| `DT`, `DGL` | Hoạt động đầu tư; chênh lệch tỷ giá đánh giá lại | B03 gián tiếp |

Không dùng nhãn `HCSD` của TT99 với sổ TT133: mẫu DNN không có chỉ tiêu tiền bị hạn chế sử dụng.

### Chỗ khác bản in Công báo

- Biểu B03-DNN gián tiếp in trong Công báo thiếu dòng mã 40 và 50, trong khi phần hướng dẫn và dòng 60, 70 có dùng. Mẫu trong phần mềm thêm hai dòng này. **Người xác minh cần xem riêng điểm này.**

## Sinh lại

```
pdftotext -layout <Công báo 1103+1104>.pdf 1.txt ; pdftotext -layout <Công báo 1105+1106>.pdf 4.txt
python3 legal/TT133-2016/tools/chart.py 1.txt legal/TT133-2016
python3 legal/TT133-2016/tools/templates.py 1.txt 4.txt legal/TT133-2016
python3 legal/TT133-2016/tools/b09.py 4.txt legal/TT133-2016
```

Kiểm thử: `Tt133StatementsTests` (bộ số liệu mẫu chạy ở cả TT133 và TT99), `RegimeChangeTests`, `RegimeEndpointTests`.
