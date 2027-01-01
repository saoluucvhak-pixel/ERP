# ERP-28: TSCĐ, CCDC, chi phí trả trước (01/01/2027)

Cơ sở: main `8f08b6c0` (đề bài soát ở `a6f17cc95614`). Trước khi sửa, bốn phát hiện đều còn tái hiện bằng test quan sát tạm:

- đơn bảo hiểm bắt đầu 10/04 hiện "Còn hạn" ngày 15/03;
- hai trung tâm chi phí cùng tài khoản, nhãn trống gộp thành một dòng báo cáo;
- sửa số lượng, loại thẻ làm đổi S22 của ngày cũ;
- khấu hao tháng ghi giảm không vào số gợi ý định phí sản xuất (1.357.143 thành 0).

## Đã đổi

1. **Thông tin thẻ theo thời điểm.** Bảng chỉ ghi thêm `asset_info_versions` (loại, số lượng, đơn vị, hợp đồng, nhà cung cấp, tài sản cha, phiếu sửa chữa). Thẻ nháp sửa như cũ. Thẻ đã ghi tăng hoặc đã giảm: cần thêm `voucher.approve`, lý do, phiên bản dòng, ngày hiệu lực hoặc đánh dấu "sửa nhầm"; không được chạm kỳ đã khóa, không sau ngày ghi giảm. Sổ tại ngày và S22 lấy giá trị của ngày xem. Người lưu là người duyệt (một bước, không có hàng chờ duyệt riêng).
2. **Đối chiếu và phân bổ.** Dòng khấu hao lưu trung tâm chi phí và loại thẻ lúc ghi. Báo cáo chi phí tách theo trung tâm, có chi tiết từng thẻ kèm chứng từ, xuất Excel. Đối chiếu có phần theo nhóm, từng thẻ, bút toán chưa gắn thẻ, cầu nối đầu kỳ đến cuối kỳ. Tổng tài khoản vẫn so một lần với sổ cái. Không ghi bút toán nào.
3. **Giá thành.** Số gợi ý định phí gồm khấu hao TSCĐ của tháng ghi giảm theo ngày ghi sổ và đúng phần chia vào tài khoản; không gồm giá trị còn lại khi thanh lý.
4. **Bảo hiểm, kiểm định.** Trạng thái mới "Chưa đến hiệu lực"; đơn liền kề, chồng lấn nối thành một khoảng; có khoảng trống thì nêu; đơn tương lai không che đơn đang sắp hết. Nhật ký thẻ thêm số phiếu đang xử lý, vật tư, nhân công và chi ngoài, bồi thường, đại tu còn lại.

## API

- `PUT /api/assets/{id}/allocation-info` thêm `effectiveFrom`, `correction`, `reason`, `rowVersion`. **Đổi hành vi:** thẻ đã ghi tăng thiếu các trường này hoặc thiếu quyền duyệt thì bị từ chối.
- Mới: `GET /api/assets/{id}/allocation-history`, `/info-review`, `/reconciliation/accounts/{accountId}`, `/roll-forward`, `/expense-allocation/detail`.

## Migration `Phase82AssetInfoHistory` (SQLite, PostgreSQL)

Một bảng mới có trigger chỉ ghi thêm; ba cột trên `depreciation_entry_splits`; chỉ mục duy nhất của tỷ lệ chia thêm trung tâm chi phí. Không ghi lại dữ liệu cũ. Quay lui: `Down` dựng lại chỉ mục cũ, **sẽ lỗi nếu đã có hai dòng cùng tài khoản, nhãn mà khác trung tâm**; phải gộp trước, hoặc khôi phục bản sao lưu. Migration `Phase82AssetInfoHistory` sinh sau `Phase81OpeningBatches` trên nền `main`.

## Dữ liệu cũ không phục dựng được

- Giá trị thẻ trước khi có bảng phiên bản đã bị ghi đè; `/info-review` chỉ liệt kê thẻ có dấu vết sửa trong nhật ký và thẻ chưa phân loại (chạy được sau khi nâng cấp, không phải trước).
- Dòng khấu hao cũ chỉ nhận trung tâm khi dòng sổ cái cùng tài khoản, số tiền, diễn giải cho đúng một trung tâm; còn lại hiện "chưa xác định". Loại thẻ của dòng cũ lấy theo thẻ hiện nay.

## Chưa làm, chưa kiểm

- Đề nghị sửa có bước duyệt riêng; đối chiếu số lượng với bàn giao (biên bản bàn giao không ghi số lượng).
- Cảnh báo "phải tính lại giá thành" khi nguồn đổi: không đổi trong đợt này, chưa soát lại.
- Nhật ký thẻ chưa tách nội dung sửa, chi phí đã phân bổ, chi ngoài khỏi nhân công.
- Chưa đối chiếu dữ liệu thật (`AWAITING_REAL_DATA_VALIDATION`).
