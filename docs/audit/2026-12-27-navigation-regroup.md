# Sắp xếp lại phân hệ, thanh điều hướng và nhóm tab — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Chỉ đổi giao diện web: không sửa API, không migration, không đổi định khoản, khóa kỳ hay quyền ở máy chủ.

Làm trên `main` 7ce6e06 (sau `43a21de` hai PR: 143 và 144), nên phần tách Danh mục và Hệ thống của PR 143 được dùng tiếp.

## Thanh bên

| Phân hệ | Màn |
|---|---|
| Tổng quan | Tổng quan · Quản lý chu trình (Việc cần làm) |
| Quỹ & Ngân hàng | Thu / Chi tiền · Ngân hàng · Tạm ứng · Kiểm kê quỹ; sơ đồ có lối tắt Thu, chi ngoại tệ |
| Mua hàng, Bán hàng | sáu việc chính là tab trực tiếp, phần còn lại ở nút Nghiệp vụ khác |
| Kho · Sản xuất · Tài sản, CCDC · Tiền lương · Thuế | như cũ |
| Tổng hợp & Tài chính | chứng từ, sổ, cân đối · vay, vốn, ngoại tệ · kỳ kế toán, báo cáo, phân tích (sơ đồ chia ba luồng) |
| Danh mục | tài khoản · đối tượng · kho, vật tư · tài khoản ngân hàng · nhóm · nhập Excel/CSV |
| Thiết lập & Quản trị | Thiết lập · Số dư ban đầu · Quản trị |

Chân thanh bên: Giao diện · Tùy chọn in · **Đổi mật khẩu của tôi** · Đổi công ty · Đăng xuất.

## Chỗ phải tự chọn

1. Yêu cầu ghi "11 phân hệ" nhưng danh sách đánh số có 12; làm theo danh sách. `Quản lý chu trình` không có trong danh sách nên thành tab thứ hai của Tổng quan, nội dung giữ nguyên.
2. Tổng hợp & Tài chính có 11 màn, dàn hết thì tràn ở laptop. Ba nút nhóm: Sổ nhật ký, Vay, vốn, ngoại tệ, Báo cáo, phân tích.
3. Ở danh mục dọc của Thiết lập, các mục có dấu ↗ (tài khoản, kho và vật tư, ngân hàng, số dư ban đầu, nhập Excel) mở màn riêng của nó, không dựng bản thứ hai của cùng một màn. Giữ thêm mục Thiết lập ban đầu (danh sách tám việc).
4. Đổi mật khẩu phải nhập lại mật khẩu mới hai lần. Vì màn Quản trị không còn phần này, tab Quản trị chỉ hiện với quản trị hệ thống và người có quyền xem nhật ký kiểm toán. Quyền ở máy chủ giữ nguyên.
5. Tab MT / BDMT cũng hiện khi còn dòng chờ kết quả đo hoặc khi không tải được danh mục vật tư, để không giấu việc.

## Quy tắc cho lần sửa sau

- Màn mới: khai ở `web/src/appmodules.ts` và `App.tsx` (`SCREENS`, `LAUNCHER`), quyền ở `screenaccess.ts`. Mỗi màn thuộc đúng một phân hệ, trừ các màn hai chiều mua, bán.
- Hàng tab phải nằm trên một dòng ở 1366 px kể cả khi có số việc chờ (`e2e/regroup`). Không đủ chỗ thì thêm vào `groups`, không thu chữ.
- Nhóm chỉ còn một màn theo quyền thì tự thành tab thường (`tabStrip`).
- Mục mới ở Thiết lập khai ở `SETUP_MENU` (`setupsteps.ts`); test kiểm danh mục dọc khớp với phần được vẽ.
- Trong E2E, bấm tab bằng `openTab(page, tên)` của `lib.mjs`: hàm tự mở nút nhóm khi màn đã được gom.

## Kiểm thử

- `npm test`: 307/307. `npm run lint` (oxlint): 0 lỗi, 0 cảnh báo. `npm run build`: đạt; gói `index` 96 kB, gói lớn nhất 218 kB (`react`), các màn vẫn tải riêng bằng `lazy()`.
- E2E: chạy đủ mọi tệp, 157/158 ca đạt. Ca còn lại đo hàng tab Mua hàng ở 1366 px khi bốn tab đều có số việc chờ: hàng tab rớt xuống dòng thứ hai. Đã thu khoảng cách giữa các tab, chạy lại cả tệp đạt 6/6, và chạy lại `widths`, `ui` đạt 24/24.
- Các bước bấm tab trong `ui`, `v143`, `v145`, `widths` đổi theo bố cục mới; không bỏ ca nào, không nới phép kiểm số liệu.
- Máy chủ không đổi nên không chạy lại bộ test .NET ở máy; CI của PR chạy đủ.
- Chưa thử trên máy và dữ liệu của công ty. Ở 1280 px khi mọi tab đều có số việc chờ, hàng tab có thể xuống dòng thứ hai (không mất tab nào).

## Bổ sung: chi phí trả trước ở chỗ dễ thấy

Chức năng phân bổ chi phí trả trước đã có sẵn trong thẻ CCDC nhưng tên không hiện ở thanh bên, sơ đồ hay Thêm nhanh. Theo yêu cầu tiếp theo của chị, ba loại thẻ được tách hẳn thành ba tab:

- Form chi phí trả trước dùng nhãn riêng (ngày bắt đầu, số tháng phân bổ) và không điền sẵn 60 tháng.
- Form lập thẻ và thông báo kết quả nằm ở đầu màn, không còn ở dưới danh mục.
- Phân hệ Tài sản, CCDC có năm tab: Tài sản cố định (`assets`), Công cụ dụng cụ (`tools`), Chi phí trả trước (`prepaid`), Khấu hao, phân bổ (`depreciation`), Mua sắm, bàn giao, kiểm kê (`assetcycle`). Danh mục, sổ tại ngày, xuất Excel, form lập thẻ của mỗi tab chỉ có thẻ loại đó.
- Chạy khấu hao, phân bổ vẫn một lần cho cả kỳ, một bút toán, nên ở tab chung. Cách tính và định khoản không đổi.
- Thẻ cũ chưa xác nhận loại nằm ở tab Công cụ dụng cụ; tab Chi phí trả trước nhắc số thẻ này. Đổi loại thì thẻ chuyển tab.
- Máy chủ: số việc chờ đếm theo từng tab, bảng kiểm đóng kỳ trỏ tới tab Khấu hao, phân bổ; nhập đầu kỳ từ tệp ghi "Chi phí trả trước" thì thẻ vào đúng tab, ghi "CCDC" thì chờ xác nhận loại như trước.
- Kiểm thử: `web/e2e/prepaid.e2e.mjs`, `web/src/cardkinds.test.ts`.

- Hàng tab phải vừa một dòng cả với phông rộng: CI dùng phông rộng hơn Segoe UI nên Mua hàng, Bán hàng từng rớt dòng; từ 1500 px trở xuống chữ tab là 13 px. Kiểm bằng `v147` chạy với DejaVu Sans.

## Bảng chứng từ đã lập ở màn nhập liệu (27/12/2026)

Chị hỏi mọi màn nhập liệu đã có bảng chứng từ cũ chưa. Rà lại: phần lớn đã có, còn thiếu ở thu chi (chỉ 10 phiếu, phải chọn quỹ; quá 200 chứng từ trong 60 ngày thì hiện nhầm phiếu cũ thay vì phiếu mới nhất), thu chi ngoại tệ, bù trừ công nợ, chiết khấu thanh toán, kiểm kê kho.

- `PastVouchers` (`web/src/PastVouchers.tsx`): mới nhất trước, lọc và tìm ở máy chủ, xem định khoản tại chỗ nên không mất phần đang nhập.
- `GET /vouchers` nhận thêm `newest`, nhiều loại trong `type`, và `madeBy` (`VoucherSearch.MadeBy`: `fxpay`, `offset`, `paydiscount-sales`, `paydiscount-purchase`). Quyền xem giữ nguyên `voucher.view`.
- Phiếu kiểm kê nhận theo đầu diễn giải `StockService.CountDescription` (`GET /stock-documents/page?counted=true`); phiếu bị sửa đầu diễn giải thì không còn trong bảng này, vẫn có ở tab Phiếu kho. Không migration.
- Kiểm thử: `web/e2e/past.e2e.mjs`, `ApiTests`, `FxTests`, `SettlementTests`, `TradeTests`, `InventoryTests`.
- Chưa làm: danh sách hóa đơn đã có nhưng chưa có ô tìm và lọc theo ngày.
