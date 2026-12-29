# Rà soát toàn bộ phần mềm trên main (29/12/2026)

Nền: `main` tại `1d2553a`. Nhánh `claude/busy-faraday-0clacy`. Không có migration, không đổi cách hạch toán. Chưa đối chiếu dữ liệu thật (AWAITING_REAL_DATA_VALIDATION).

## Đã xem

- API: gọi mọi đường dẫn khi chưa đăng nhập, gửi nội dung rỗng tới mọi đường ghi.
- Giao diện: 220 màn, tab, báo cáo ở khổ máy tính, xem bằng ảnh chụp; 238 mục ở khổ 1366 px và 390 px, bắt lỗi trình duyệt và tràn ngang.
- Đọc mã: kết chuyển, khấu trừ và phân bổ thuế GTGT, thuế tài nguyên, thuế nhà thầu, gợi ý thuế TNDN, ngân sách, bộ phận, bảng tỷ giá, dự phòng, kiểm kê kho, tạm ứng nhiều đợt, lịch phân bổ, nhập chứng từ từ tệp.

## Đã sửa

1. **Kết chuyển bù kỳ trước tính kết quả hai lần.** Số kết chuyển là số dư lũy kế, nên khi quên tháng 2 mà đã kết chuyển tháng 3 thì tháng 3 đã gồm phần của tháng 2. Lập bù tháng 2 trước đây vẫn được và lãi bị ghi hai lần. Nay bị từ chối khi tạo nháp, gửi duyệt, duyệt, ghi sổ. Đảo riêng tháng 2 rồi lập lại vẫn được, vì khi đó tháng 3 không gồm phần này.
2. **Khấu trừ thuế GTGT cuối kỳ** có cùng lỗi, thêm hai trường hợp: nháp của kỳ khác chưa ghi sổ thì số của kỳ đang lập gồm cả phần đó; hóa đơn bị đảo sau khi lập nháp thì ghi sổ nháp là trừ quá số thuế còn lại. Màn xem trước nêu lý do và khóa nút lập.
3. **Kiểm kê kho điều chỉnh hai lần.** Hai biên bản cùng kho cùng thấy một khoản thiếu thì đều lập được phiếu điều chỉnh. Phiếu ghi lùi ngày sau khi xác nhận làm chênh lệch trên biên bản sai mà vẫn điều chỉnh theo số cũ. Nay xét lại lúc lập phiếu và lúc ghi sổ phiếu.
4. **Đổi cấp trên của bộ phận tạo vòng lặp trong quá khứ**, làm mất dòng trên báo cáo Kết quả theo bộ phận: xét vòng lặp ở mọi ngày hiệu lực.
5. **Nội dung gửi lên thiếu trường bắt buộc**: 61 đường ghi trả lỗi 500, nay trả 400 kèm tên trường thiếu.
6. **Giao diện**: ô đánh dấu nằm cạnh chữ, nút không bị kéo cao theo ô nhập, tiêu đề cột số thẳng hàng với ô nhập, màn trống có lời chỉ dẫn, chuyển màn thì về đầu trang, ô lọc bộ phận hiện "Tất cả". Bỏ ghi chú nội bộ và đường dẫn mã nguồn khỏi chữ người dùng nhìn thấy.

## Nhánh cũ còn commit chưa vào main

Không có PR nào đang mở. 12 nhánh còn commit riêng, không nhánh nào phải gộp, không xóa nhánh nào:

- `feat/followups`, `fix/audit-25-10`, `chore/lint-and-actions`, `feat/rebate-voucher-amendments`, `ccr-cac32296-dbzjjq`: đã gộp qua PR (gộp nén nên mã commit khác).
- `claude/quirky-dirac-mvvwwd`, `tidy-repo`, `ui-amis-style`, `feature/phan-quyen`: bản tháng 10, tính năng đã làm lại trên main.
- `release/1.0`: bộ cài NSIS thử, main dùng bộ cài Inno.
- `docs/prompt-phan-quyen-nhap-lieu-20261118`: một tệp prompt.
- `claude/mau-chung-tu`: chưa mở PR, trùng phần mẫu chứng từ Phụ lục I đã có trên main; bản sửa số phiên bản của phiếu sửa chữa main cũng đã có.

## Kiểm tra

@@TEST@@

## Còn mở

- Chưa đối chiếu dữ liệu thật.
- Bảng dòng hóa đơn còn cuộn ngang ở 1366 px.
- Vật tư đã xuất nhận thêm chi phí mua (landed cost) vẫn ghi theo cách cũ: đổi là đổi hạch toán, phải hỏi trước.
