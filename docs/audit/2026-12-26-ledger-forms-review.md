# Rà biểu mẫu báo cáo và sổ kế toán, 26/12/2026

Nguồn: TT 99/2025, Điều 12; Phụ lục III phần giải thích sổ, Công báo 1577+1578 (trang 7 đến 31). Hình mẫu sổ ở Công báo 1575+1576 (trang 41 đến 58), đã đọc và chép cột cho các mẫu S06, S07, S07a, S08, S10, S11, S12, S31, S38.

Điều 12: mẫu sổ ở Phụ lục III để tham khảo. Doanh nghiệp được sửa nhưng phải ban hành quy chế nêu rõ; không sửa thì áp dụng mẫu của thông tư.

## Báo cáo tài chính

Bộ TT99 (B01, B02, B03, B09; năm, giữa niên độ, không hoạt động liên tục) và TT133 đã dựng theo Công báo từ trước. Chưa được kế toán trưởng xác minh; chưa so với báo cáo thật ngoài phần chuyển dữ liệu FAST.

## Sổ kế toán so với Phụ lục III

Bảng dưới là hiện trạng lúc rà. Nhóm dùng hằng ngày đã làm xong, xem mục cuối.

| Mẫu | Phần mềm | Còn thiếu |
|---|---|---|
| Mọi sổ | In, xuất Excel có tên công ty, kỳ, chỗ ký | Ký hiệu mẫu sổ; ngày ghi sổ tách khỏi ngày chứng từ |
| S06 Cân đối số phát sinh | Đủ 6 cột số | Ký hiệu mẫu |
| S07, S07a Sổ quỹ | Dùng chung sổ chi tiết tài khoản | Số phiếu thu, phiếu chi riêng cột; tồn quỹ |
| S08 Sổ tiền gửi | Dùng chung sổ chi tiết | Nơi mở, số tài khoản; cột gửi vào, rút ra, còn lại |
| S10 Sổ chi tiết vật tư | Thẻ kho trên màn hình | Không in, không xuất Excel; đơn giá, tài khoản đối ứng, giá trị nhập và xuất riêng cột; dòng tồn đầu và cộng |
| S11 Tổng hợp chi tiết vật tư | Bảng nhập xuất tồn theo kho | Lập riêng theo từng tài khoản kho |
| S12 Thẻ kho | Như S10 | Không in được |
| S21 Sổ TSCĐ | Sổ tài sản | Chứng từ tăng, giảm; nước sản xuất; tỷ lệ và mức khấu hao năm; lý do giảm |
| S22 Tài sản tại nơi sử dụng | Chưa có | Cả sổ |
| S23 Thẻ TSCĐ | Có thẻ và nhật ký tài sản | Chưa có bản in theo mẫu |
| S31 Thanh toán người mua, người bán | Sổ chi tiết lọc theo đối tượng | Thời hạn chiết khấu; dư Nợ, dư Có riêng cột |
| Tổng hợp công nợ theo đối tượng | Có tuổi nợ | Bảng đầu kỳ, phát sinh, cuối kỳ của mọi đối tượng |
| S32, S33 Thanh toán ngoại tệ | Chưa có dạng sổ | Tỷ giá, nguyên tệ và quy đổi trên cùng sổ |
| S34 Chi tiết tiền vay | Sổ theo dõi khế ước | Chưa so từng cột |
| S38 Chi tiết các tài khoản | Sổ chi tiết tài khoản | Dư Nợ, dư Có riêng cột |
| S35, S36, S37, S51, S52, S61 đến S63 | Chưa so | Cần rà tiếp |
| S41 đến S45 | Không có | Chỉ cần khi có đầu tư liên doanh, cổ phiếu, chứng khoán |

Phiếu thu, phiếu chi, phiếu kho in ra là mẫu nội bộ, chưa đối chiếu Phụ lục I.

## Thứ tự đề nghị

1. Sổ quỹ, sổ tiền gửi, sổ chi tiết và tổng hợp công nợ, sổ chi tiết vật tư và thẻ kho. Đã làm.
2. Sổ TSCĐ, sổ tài sản nơi sử dụng, sổ ngoại tệ, tiền vay.
3. Nhật ký chung, sổ cái (cần Công báo 1575+1576), giá thành, thuế, mẫu chứng từ.

## Đã làm: nhóm dùng hằng ngày

| Mẫu | Mở ở đâu |
|---|---|
| S06 Bảng cân đối số phát sinh | Tổng hợp, Cân đối phát sinh |
| S07, S07a Sổ quỹ | Sổ chi tiết, tài khoản 111 |
| S08 Sổ tiền gửi | Sổ chi tiết, tài khoản 112; nơi mở và số tài khoản lấy từ Thiết lập, Tài khoản ngân hàng |
| S31 Thanh toán người mua, người bán | Sổ chi tiết, tài khoản 131, 331, chọn đối tượng |
| S38 Chi tiết các tài khoản | Sổ chi tiết, các tài khoản còn lại |
| Tổng hợp theo đối tượng | Sổ chi tiết, chọn "Tổng hợp theo đối tượng"; bấm một dòng mở sổ của đối tượng đó |
| S10, S12 | Kho, Thẻ kho |
| S11 | Kho, Nhập – xuất – tồn, chọn tài khoản kho |

- Màn hình, bản in và Excel dùng chung cột khai ở `web/src/bookform.ts`. Số do máy chủ tính (`LedgerQueryService`, `StockService.StockBookAsync`).
- Ký hiệu mẫu chỉ in khi năm tài chính theo TT99. Năm theo TT133 in cùng cột nhưng ghi là mẫu nội bộ.
- Kỳ xem chọn tự do nên tiêu đề ghi "Từ ngày … đến ngày …" thay cho "Tháng", "Năm" trên hình mẫu; "đầu tháng", "cuối tháng" ở S06 ghi thành "đầu kỳ", "cuối kỳ". S12 thêm dòng tồn đầu kỳ và tên kho.
- Phụ lục III không có mẫu cho bảng tổng hợp theo đối tượng nên bảng này không ghi ký hiệu.
- S07 chỉ ghi số tồn ở dòng cuối ngày. S10 còn phiếu chưa tính giá thì để trống giá trị và ghi "Chờ tính giá".
- Sửa kèm: lập phiếu kho từ phần giữ hàng, bấm lưu khi dòng đơn đang tải thì màn đợi tải xong rồi lưu, không còn bắt bấm lại.

Chưa làm: nhóm 2 và nhóm 3 ở trên. Chưa so với sổ in từ FAST; chờ kế toán trưởng xem bản in.
