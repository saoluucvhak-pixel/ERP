# Rà màn nhập liệu, bộ lọc thông minh và cấu trúc nhóm danh mục — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Có migration `Phase50GroupStructure` (SQLite và PostgreSQL): thêm cột cho bảng nhóm, không sửa dữ liệu cũ. Không đổi định khoản, khóa kỳ, quyền hay số liệu sổ.

## Đã tìm thấy và sửa

1. **Danh sách bị cắt mà không báo.** Hóa đơn, phiếu kho, lệnh thanh toán chưa có ô tìm; đơn hàng và hợp đồng chỉ tìm trong phần đã tải. Mười danh sách khác bị cắt ở 200 đến 500 dòng. Nay đơn hàng, hóa đơn, phiếu kho, lệnh thanh toán lọc ở máy chủ trên toàn bộ dữ liệu; các danh sách còn lại lấy tới 5.000 dòng (`ListLimits.Rows`).
2. **Ô chọn thiếu chứng từ cũ.** Chọn đơn để lập lệnh bán, nghiệm thu dịch vụ, chấm giờ, đóng đơn mua, và chọn hóa đơn gốc ở yêu cầu trả hàng chỉ thấy 100 đến 500 chứng từ mới nhất. Nay lấy đủ (`everytrade.ts`).
3. **Chưa có bộ lọc:** khế ước vay, phân bổ chi phí mua, thỏa thuận chiết khấu, nghiệm thu dịch vụ, giữ hàng, lệnh sản xuất, đề nghị mua sắm, tài sản đang dùng, hóa đơn điện tử, thông báo sai sót, thông báo rủi ro, lệnh bán, chờ thu, phiếu nhập chờ kiểm nghiệm, nhà cung cấp, chờ thanh toán, vật tư. Xuất Excel ở Chờ thu và Chờ thanh toán theo đúng bảng đang lọc.
4. **Nhóm tài sản trộn ba loại thẻ.** Nay mỗi nhóm thuộc TSCĐ, CCDC hoặc Chi phí trả trước, khớp ba tab. Nhóm lập trước đây thành "dùng chung" và vẫn hiện ở cả ba, sửa nhóm để chọn riêng. Nhóm con theo loại của nhóm cha; máy chủ chặn xếp thẻ sai loại.
5. **Nhóm vật tư chỉ có thuế suất mặc định.** Thêm đơn vị tính, TK kho, TK doanh thu, TK chi phí; ô trống lấy của nhóm cha. Chỉ điền sẵn khi thêm vật tư, dịch vụ mới.
6. **Màn Nhóm danh mục:** thu gọn cây, tìm không dấu, thêm và bỏ thành viên hàng loạt, xem mặc định đang có hiệu lực và lấy từ nhóm nào, đếm mục chưa thuộc nhóm, không cho chọn nhóm cha là chính nhánh của nó. Trước đây hộp thêm thành viên cắt ở 300 mục mà không báo.
   Nút “Tạo nhóm mới” luôn hiện và tạo nhóm gốc kể cả khi đang chọn một nhóm; “Thêm nhóm con của …” là nút riêng.
7. **Nhập từ Excel:** hai loại mới, cây nhóm và xếp mục vào nhóm.
8. Lỗi nhỏ: bảng đối tượng thiếu tiêu đề "CK thanh toán" nên các cột sau bị lệch; dòng phụ của tệp Excel danh mục thẻ in nguyên chữ `${words…}`; ngày ở vài bảng còn dạng năm-tháng-ngày.

## Chỗ phải tự chọn

- Đơn hàng, hóa đơn, phiếu kho mở ra với tháng này; có nút "Tất cả ngày". Lệnh thanh toán và các danh sách việc còn dở mở ra với mọi ngày.
- Nhóm tài sản tách theo loại thẻ, nhóm cũ giữ dùng chung chứ không tự đoán loại.
- Dòng vừa lưu, dòng mở từ màn khác luôn hiện ở đầu bảng dù nằm ngoài bộ lọc.

## Quy tắc cho lần sửa sau

- Danh sách chứng từ lớn dùng `useServerList` và `ListTail`; danh sách máy chủ trả đủ một lần dùng `useListFilter`. Không tự viết ô tìm riêng, không cắt dòng mà không báo.
- Tìm chữ ở máy chủ dùng `ListSearch` (cùng cú pháp với `matchesQuery`: không dấu, nhiều từ, "cụm", >500tr). Lọc theo nhóm dùng `GroupScope`, gồm cả nhóm con.
- Ô chọn đơn hàng, hóa đơn dùng `everyOrder`, `everyInvoice`.
- Loại danh mục của nhóm khai ở `CATALOGS` (`groupdata.ts`); mặc định kế thừa đọc bằng `defaultsOf`.

## Kiểm thử

- E2E chạy đủ mọi tệp: 171 ca, kể cả năm ca mới ở `v152.e2e.mjs`. Ca P1-04 đổi bước mở màn vì hóa đơn cũ nay nằm ngoài tháng mặc định.
- Máy chủ: 197/197 ca domain; các bộ tích hợp có liên quan đạt trên SQLite; nhóm và lọc danh sách đạt trên PostgreSQL 16. Bộ tích hợp đầy đủ của hai CSDL chạy ở kiểm tra tự động của PR.
- Web: 320/320, oxlint 0, bản dựng đạt.
- Chưa đo với dữ liệu thật: tìm trong hàng chục nghìn hóa đơn.
