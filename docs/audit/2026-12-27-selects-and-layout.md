# Ô tìm tài khoản, đối tượng và bố cục gọn — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION`. Chỉ đổi giao diện: không migration, không đổi API, định khoản, khóa kỳ, phân quyền. Nền: `main` tại `18f7dab`.

> **Sau khi hòa PR 146:** đợt sắp xếp phân hệ (`2026-12-27-navigation-regroup.md`) đã làm cùng việc ở mục 2 và 3 và đi xa hơn, nên thanh bên, nút Nghiệp vụ khác, hộp đổi mật khẩu, điều kiện hiện tab MT / BDMT và từ khóa Ctrl+K lấy theo đợt đó. Đợt này chỉ còn phần chọn tài khoản, đối tượng ở mục 1. Mục 2 đến 4 dưới đây ghi lại bản trước khi hòa.

## 1. Chọn tài khoản, đối tượng

- `AccountSelect`, `PartnerSelect` (`web/src/common.tsx`) dựng trên `ItemSelect`: gõ mã hoặc tên không dấu, mũi tên chọn dòng, `Enter` hoặc `Tab` nhận dòng, `Esc` bỏ phần đang gõ. Rời ô khi chữ gõ chưa khớp đúng một mục thì ô về trống. Các màn gọi giữ nguyên cách gọi.
- Tài khoản hoặc đối tượng đang giữ trên chứng từ vẫn hiện dù đã ngừng dùng. Trước đây ô hiện trống trong khi chứng từ vẫn giữ giá trị đó.
- Bốn chỗ còn viết danh sách riêng: ba chỗ đã chuyển (Sổ Cái, dung sai đối chiếu theo nhà cung cấp, tài khoản trung gian khi nhập tồn kho). Danh sách nhà cung cấp ở Cần đặt hàng giữ nguyên vì phải hiện nhà cung cấp chưa duyệt kèm lý do không chọn được.

Ba lỗi phát hiện và sửa cùng lúc, có từ trước ở ô chọn vật tư:

- Danh mục trên 50 dòng, mục đang chọn nằm ngoài phần hiện được: mở ô rồi bấm `Tab` thì mất lựa chọn. Nay mục đang chọn luôn có trong danh sách và là dòng sáng.
- Trong hộp thoại, `Enter` để nhận dòng cũng bấm luôn nút Lưu. Nay `Enter` ở ô chọn chỉ nhận dòng.
- Ô đang giữ một mục mà danh sách chưa có (dữ liệu còn đang tải, hoặc mục đã bị lọc): mở ô rồi bấm `Tab` thì mất lựa chọn. Nay ô giữ nguyên mục đó.

## 2. Bố cục

| Chỗ | Trước | Sau |
|---|---|---|
| Thanh bên | 16 mục | 14 mục |
| Phân tích tài chính | Phân hệ riêng | Tab của Tổng hợp |
| Số dư ban đầu | Phân hệ riêng | Tab của Hệ thống; Thiết lập ban đầu vẫn có nút mở |
| Đổi mật khẩu của tôi | Trong Quản trị | Thêm nút ở chân thanh bên, có ô nhập lại mật khẩu mới |
| Tab Mua hàng | 10 tab | 7 tab và nút Nghiệp vụ khác (3 mục) |
| Tab Bán hàng | 11 tab | 7 tab và nút Nghiệp vụ khác (4 mục) |
| Kho, tab MT / BDMT | Luôn hiện | Hiện khi có vật tư đo độ khô hoặc còn dòng chờ đo; `Ctrl+K` vẫn mở được |

- Yêu cầu ghi "14 → 12 mục". Thanh bên thực có 16 mục (tính cả Tổng quan và Quản lý chu trình), bỏ hai mục còn 14.
- Nút Nghiệp vụ khác hiện tên màn đang mở. Mọi cách chuyển màn đều hỏi trước khi bỏ nội dung nhập dở.
- Số việc chờ trên nút là tổng của các mục bên trong. Máy chủ hiện chưa đếm việc chờ cho bốn màn này (`HomeService.WorkQueueAsync`), nên số chưa hiện ra khi dùng thật. Muốn có số phải bổ sung ở máy chủ; đợt này không đổi API.
- Màn Quản trị vẫn giữ khối đổi mật khẩu, vì quản trị hệ thống dùng khi chưa vào công ty nào.

## 3. Đồng bộ Ctrl+K

Chỉ mục trỏ theo màn nên lấy đúng phân hệ mới; thêm từ khóa cho nhãn mới. "Việc cần làm" có thêm ô Phân tích tài chính và Số dư ban đầu. Test đối chiếu chỉ mục với phân hệ, tab, báo cáo vẫn đạt.

## 4. Kiểm tra

| Phép kiểm tra | Kết quả |
|---|---|
| `npm test` | 337/337 đạt (trước đợt này 332) |
| `npm run lint` | 0 lỗi, 0 cảnh báo |
| `npm run build` | Đạt. Gói lớn nhất 217,9 kB, dưới ngưỡng 500 kB |
| Gói `index` | 111,8 kB lên 119,8 kB (nén 37,6 kB) |
| E2E, chia ba phần chạy song song | 173/173 đạt (trước đợt này 166, thêm 7 ca ở `v152.e2e.mjs`) |

- Gói `index` tăng 8 kB, chủ yếu vì ô tìm nằm trong `common.tsx`, tệp được tải ngay từ đầu.
- Các ca E2E cũ chuyển sang gõ tìm rồi chọn (`pick`, `picked`, `openTab` trong `e2e/lib.mjs`); không bỏ ca nào, không nới kiểm tra số liệu. `v145` đổi danh sách tab của Hệ thống theo bố cục mới.
- Lần chạy E2E đầy đủ đầu tiên có ba ca hỏng, đều do kịch bản còn theo giao diện cũ hoặc thiếu mã đối tượng; sửa xong chạy lại toàn bộ.
- Chưa chạy test máy chủ tại chỗ vì không sửa mã máy chủ. Chưa thử trên dữ liệu thật.
- Bảng nhập dòng chứng từ ở màn 1280 vẫn phải cuộn ngang khi có cột Mã LCTT.
- CI trên GitHub bắt được hàng tab Bán hàng xuống hai dòng ở màn 1280 vì máy đó dùng phông rộng hơn. Đã thu chữ tab còn 13 px ở màn 901–1400 và cho ca E2E thử thêm một phông rộng.

Sau khi hòa `main` có PR 149 (sổ nhật ký đặc biệt): hai ô chọn tài khoản của màn đó cũng chuyển sang ô tìm; 340/340 test giao diện, lint 0, gói `index` 122,9 kB, các ca E2E của hai đợt (9 ca) đạt. Tệp E2E của đợt này đổi tên thành `v152.e2e.mjs`. Bộ E2E đầy đủ và test máy chủ của bản đã hòa do GitHub chạy.

Rà lại trước khi gộp: thêm ca E2E cho ô đang giữ mục không có trong danh sách (hỏng trên mã cũ, đạt trên mã mới); Sổ Cái giữ tên tài khoản đang xem dù đã ngừng dùng.

Hòa PR 146: các màn mới (Khấu hao, Nhóm danh mục, Thiết lập…) dùng chung ô tìm; ca E2E của đợt này chuyển sang `v154.e2e.mjs` (`v152`, `v153` là của PR 146), bỏ ba ca về bố cục và mật khẩu vì PR 146 đã có ca tương đương.

Bản sau khi hòa: 355/355 test giao diện, lint 0, bản dựng đạt, E2E 194/194 tại máy.
