# Ô số, form, bảng, lint và cỡ gói giao diện (24/12/2026)

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Chỉ thử bằng dữ liệu giả. Chỉ sửa giao diện web: không migration, không đổi máy chủ, định khoản hay quyền.

Làm từ main `e4222c7` (đã có V13.5), nên số đo ban đầu khác yêu cầu viết trên `5005e0d`.

| Mục | Trước | Sau |
|---|---|---|
| Cảnh báo oxlint | 40 | 0 |
| Chỗ dùng hộp `confirm` của trình duyệt | 10 (8 trong màn, 2 câu hỏi chung ở `unsaved.ts`) | 0 |
| Bảng từ 6 cột chưa có vùng cuộn | 71 | 0 |
| Chunk `index` | 377 kB | 314 kB |

## 1. Ô số

Đã có sẵn từ trước: ô phụ lục hợp đồng nhận số âm; ô số lượng, tỷ giá hỏi lại khi gõ "1.500"; màn nhập dữ liệu bỏ kết quả kiểm tra khi đổi ngày, tài khoản, số OPB, diễn giải. Đợt này thêm ca E2E cho ngày và diễn giải.

Lỗi tìm thấy và đã sửa:

| Chỗ | Lỗi cũ |
|---|---|
| Phụ lục hợp đồng, thêm/bớt số lượng | "-1.500" không được hỏi, gửi thành −1500 |
| Bảo trì trên điện thoại, số giờ | Dấu phẩy bị xóa khi gõ: "1,5" thành 15 giờ |
| Nhóm danh mục, thuế suất mặc định | Như trên: "8,5" thành 85 |
| Sửa hợp đồng có chiết khấu hoặc thuế ba chữ số lẻ | 8,125 nạp lại rồi lưu thành 8125 |
| Kiểm kê kho, ô Thực tế gõ sai | Dòng bị lặng lẽ coi là chưa đếm. Nay báo lỗi và không lập phiếu |
| Hệ số quy đổi của vật tư gõ sai | Lưu thành trống. Nay khóa nút Lưu |
| Thuế suất chỉ tiêu tờ khai GTGT gõ sai | Lưu thành "tất cả thuế suất". Nay báo lỗi |

Ô hỏi lại nay có thêm ở: tỷ lệ %, lãi suất, độ khô, MT chứng thư, số giờ, hệ số, sản lượng, tồn tối thiểu, số lượng kiểm kê, trả hàng, và đơn giá của chứng từ **ngoại tệ**. Đơn giá và số tiền VND không hỏi: ở đó "1.500" luôn là một nghìn năm trăm.

Dán từ Excel: có ô số lượng, thuế suất hoặc đơn giá ngoại tệ dạng "1.500" thì phải chọn một lần cách hiểu dấu chấm cho cả bảng, chưa chọn thì không thêm được dòng.

## 2. Form và hộp hỏi

- Form chứng từ gắn phím tắt một lần khi mở, luôn dùng nội dung mới nhất.
- Đơn hàng: đổi chiều mua/bán bỏ hợp đồng cũ ngay, danh sách hợp đồng về muộn bị bỏ qua.
- Mọi câu hỏi có/không dùng hộp chung. Con trỏ nằm sẵn ở nút **Bỏ qua**, nên bấm Enter theo quán tính không làm mất nội dung. Riêng đóng hoặc tải lại tab trình duyệt vẫn do trình duyệt hỏi, không thay được.

## 3. Bảng, lint, gói

- 71 bảng được bọc `<div className="scroll">`. Trên điện thoại sửa thêm quy tắc CSS để hàng tiêu đề vẫn bám.
- Hằng số và hook tách khỏi tệp giao diện: `nav.ts`, `hooks.ts`, `labels.ts`, `filterstate.ts`, `groupdata.ts`, `appmodules.ts`, `allocation.ts`, `photoupload.ts`, `mobileroute.ts`, `chartcolors.ts`. Không tắt quy tắc lint nào.
- Tổng quan và trang bảo trì tải khi cần.

`web/src/uirules.test.ts` giữ hai quy tắc: bảng từ 6 cột phải có vùng cuộn, không dùng `confirm`/`prompt` của trình duyệt.

## 4. Kiểm thử

- Đơn vị giao diện: 171/171. Build đạt, lint 0.
- E2E: 97/97 qua các lượt chạy theo phần; `e2e/v136.e2e.mjs` có 5 ca mới. Bốn ca lỗi ở lượt đầu do cách dựng test (hai ca trùng cổng, một ca giả lập `window.confirm` cũ, một ca gọi chuyển màn hai lần liền), sửa xong chạy lại đạt.
- Máy chủ: chỉ chạy `ApiTests` vì mã máy chủ không đổi. Chưa thử trên điện thoại thật và dữ liệu thật.
