# Kiểm soát tiền, kho, dự phòng, vốn — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase55StockControls` (SQLite và PostgreSQL), không quyền mới.

## 1. Ngân hàng, kiểm kê quỹ với ngoại tệ

- Sao kê có loại tiền; để trống là đồng tiền hạch toán. Sao kê ngoại tệ khớp theo số nguyên tệ, cùng loại tiền, cùng chiều. Báo cáo đối chiếu nêu số dư nguyên tệ và giá trị ghi sổ để tham chiếu.
- Lập chứng từ từ dòng sao kê ngoại tệ: tiền vào nhập tỷ giá, tiền ra theo tỷ giá bình quân gia quyền của tài khoản.
- Khớp nhóm: chọn nhiều dòng sao kê và nhiều bút toán, tổng có dấu hai bên phải bằng nhau. Hủy một dòng của nhóm thì hủy cả nhóm và trả trạng thái lệnh chi. Báo cáo tại một ngày chỉ coi nhóm là đã khớp khi mọi dòng hai bên đều đến ngày đó.
- Lệnh chi có loại tiền; gắn khoản phải trả ngoại tệ thì kiểm theo nguyên tệ còn nợ, kể cả sau khi đánh giá lại tỷ giá.
- Kiểm kê quỹ ngoại tệ so với số dư nguyên tệ. Thiếu quỹ ghi theo bình quân gia quyền, thừa quỹ phải nhập tỷ giá.

## 2. Chuyển kho bình quân cuối tháng

- Ghi sổ được phiếu chuyển giữa hai kho cùng tính bình quân cuối tháng; hai chiều chờ giá đến lúc chạy tính giá. Kho xuất bình quân cuối tháng, kho nhận FIFO hoặc bình quân tức thời thì vẫn chặn, vì kho nhận cần giá ngay.
- Các kho chuyển qua lại nhau trong tháng được tính cùng một lần; kho một chiều thì báo kho nào phải tính trước. Hủy lần tính giá thì hủy cả nhóm; kho nhận đã tính giá dựa trên hàng chuyển sang thì phải hủy ở kho đó trước.

## 3. Giữ hàng

- Chỉ giữ hàng ở kho đang hoạt động. Phiếu xuất không theo đơn bán và phiếu chuyển kho không được lấy vào phần đang giữ; câu báo nêu tồn, số đang giữ theo từng đơn và cách giải phóng.

## 4. Biên bản kiểm kê kho

- Kho → Kiểm kê: lập biên bản (số đếm, kém phẩm chất, nguyên nhân, ban kiểm kê), người khác xác nhận thì chốt số lượng và giá trị sổ, sau đó lập phiếu nhập hàng thừa và phiếu xuất hàng thiếu. Hai phiếu lập cùng lúc hoặc không phiếu nào.
- Phiếu điều chỉnh không sửa được, chỉ hủy hoặc đảo; khi đó biên bản lập lại phiếu được. Màn nhắc mặt hàng còn tồn mà chưa đếm và phiếu nháp chưa vào sổ.
- In mẫu 05-VT từ biên bản. Phiếu kiểm kê lập bằng cách cũ vẫn hiện ở danh sách dưới.

## 5. Nợ khó đòi, dự phòng

- Xóa được nợ ngoại tệ theo nguyên tệ; số tiền hạch toán lấy theo giá trị ghi sổ của khoản nợ.
- Sổ "Nợ khó đòi đã xử lý" (màn Phê duyệt bán hàng): số đã xóa, thời hạn theo dõi, số đã thu lại, còn theo dõi, xuất Excel. "Thu lại nợ" lập chứng từ nháp ghi vào thu nhập.
- Màn "Dự phòng" (Tổng hợp & Tài chính): nợ phải thu tính theo bậc tuổi nợ do công ty khai, có tỷ lệ riêng kèm lý do; hàng tồn kho so giá gốc với giá trị thuần nhập tay kèm chứng cứ. Phần mềm so với số dư dự phòng rồi lập chứng từ nháp trích thêm hoặc hoàn nhập phần chênh.
- Phần mềm không điền sẵn tỷ lệ trích: công ty khai theo quy định đang áp dụng.

## 6. Cổ tức, vốn góp

- Chia cổ tức vượt lợi nhuận còn được chia thì chặn khi ghi nhận và chặn lại lúc gửi duyệt, duyệt, ghi sổ.
- Góp, rút vốn bằng ngoại tệ, bằng tài sản hoặc công nợ theo biên bản định giá, hoặc nối với chứng từ đã ghi sổ (hàng nhập kho phải đi qua phiếu nhập).

## Tài khoản cần khai

Vai trò mới, đều do công ty khai ở Thiết lập, có nút gợi ý: `INVENTORY_SURPLUS`, `INVENTORY_SHORTAGE`, `INVENTORY_PROVISION`, `INVENTORY_PROVISION_EXPENSE`, `BAD_DEBT_RECOVERY`. Riêng `BAD_DEBT_PROVISION`, `BAD_DEBT_EXPENSE` đã có, nay dùng thêm cho trích lập.

## Hạ phiên bản

Bản trước không có khớp nhóm: hạ phiên bản thì các nhóm đang khớp được bỏ, dòng sao kê trở lại chưa khớp. Biên bản kiểm kê kho, bậc trích, lần trích và khoản thu lại nợ không còn trong bản cũ; phiếu kho và chứng từ đã lập vẫn giữ. Phải sao lưu trước khi hạ.

## Kiểm tra

Trên bản đã gộp PR 175, 176, 177, 178 từ `main`:

- 1113/1113 tích hợp trên SQLite, 1113/1113 trên PostgreSQL 16; 218/218 domain; giao diện 435/435, lint 0, dựng 0 cảnh báo; E2E chạy trên CI.
- Migration nâng, hạ, nâng lại đạt trên SQLite và PostgreSQL.
- `v161.e2e.mjs`: góp vốn, đối chiếu USD, xóa và thu lại nợ, dự phòng ở công ty mới.

Khi gộp:

- Migration `Phase55StockControls` sinh lại sau các migration của `main`, nội dung không đổi.
- PR 176 (tạm ứng nhiều đợt): `Phase55StockControls` sinh lại sau `Phase60AdvanceSettlements`, phần EF sinh ra khớp bản trước, giữ trigger và lệnh hạ viết tay; lệnh chi lập từ tạm ứng không ghi `Currency` nên số tiền là tiền hạch toán; kiểm kê quỹ giữ loại tiền, tỷ giá bên cạnh quyết toán nhiều đợt.
- PR 183 (rà soát nhập liệu đợt 1): chỉ xung đột ở `CLAUDE.md`, `STATUS.md`, không có migration mới; bản này kiểm tra bằng CI. Job `backend` của CI nới giới hạn từ 40 lên 60 phút vì bộ test SQLite một lượt đã quá 40 phút.
- Lệnh chi đang ở ngân hàng so theo đúng loại tiền của lệnh.
- Tính giá nhóm kho bình quân cuối tháng ghi vật tư lệnh sản xuất qua 621 theo TT99.
- Cổ tức: mức chặn theo lợi nhuận còn được chia giữ nguyên, thuế TNCN ghi khi chi trả.
