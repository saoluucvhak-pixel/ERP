# ERP 25, phát hiện 1, 2 và 4: khoản công nợ để chọn không theo ngày đang nhập

Nguồn: báo cáo rà soát ERP 25 trên main a6f17cc (Open Code Review), kiểm lại trên cùng main: cả ba lỗi còn.

## Lỗi
- Quyết toán tạm ứng (`Advances.tsx`): danh sách khoản phải trả (trả hộ nhà cung cấp) và khoản lương phải trả (trừ lương) lưu theo khóa tài khoản và đối tượng, không có ngày. Đổi ngày quyết toán vẫn hiện số của ngày cũ và không gọi lại máy chủ; khoản đã chọn theo ngày cũ vẫn được gửi.
- Tải lỗi (mạng) thì lưu mảng rỗng như đã tải: không thử lại được, và màn báo "nhân viên chưa có khoản lương" như thể hết nợ.
- Chuyển nợ thành vốn (`Equity.tsx`): danh sách khoản công nợ chỉ thay khi tải thành công; đổi ngày mà tải lỗi thì vẫn chọn được khoản của ngày trước. Đổi chủ sở hữu hay loại (góp / rút) không bỏ khoản đã chọn.
- Máy chủ không kiểm ngày ghi sổ của khoản được chọn so với ngày quyết toán, ngày góp; khoản phải trả của quyết toán tạm ứng và khoản công nợ của góp vốn chỉ được bộ kiểm chứng từ soát lúc gửi duyệt, ghi sổ, không soát lúc lưu.

## Sửa
- `web/src/openitems.ts`: bộ tải khoản còn mở theo đủ bộ điều kiện (loại nghiệp vụ, công ty, tài khoản, đối tượng, ngày). Trạng thái đang tải, lỗi, có số; lỗi không tự tải lại mà có Thử lại; phản hồi về muộn của lần tải cũ bị bỏ; lựa chọn chỉ được coi là hợp lệ khi đúng danh sách của bộ điều kiện đang hiện đã tải xong và còn chứa nó (`verified`). `OpenItemState.tsx` vẽ dòng trạng thái dưới ô chọn.
- Quyết toán tạm ứng: đổi ngày quyết toán bỏ khoản phải trả, khoản lương đã chọn; ô chọn tắt khi chưa tải xong; lưu thì chặn khoản chưa xác minh, chỉ rõ dòng. Đóng hộp hay mở khoản khác thì bỏ số đã tải.
- Góp / rút vốn: cùng bộ tải; đổi chủ sở hữu, loại, ngày, tài khoản đối ứng đều bỏ khoản đã chọn; lưu xong thì tải lại số còn mở.
- Máy chủ: `AdvanceService.CheckSupplierTargetsAsync` (khoản phải trả: đúng TK, đúng nhà cung cấp, dòng Có, ghi sổ không sau ngày quyết toán, còn mở đủ, cộng các dòng cùng chọn một khoản); `CheckPayrollLineAsync` thêm kiểm ngày; `EquityService.CheckSettleTargetAsync` (đúng TK đối ứng, đúng chủ sở hữu, đúng chiều, không sau ngày góp/rút, không ngoại tệ, còn mở đủ). Bộ kiểm chứng từ vẫn soát lại số còn mở lúc ghi sổ, nên hai đợt lập song song chỉ ghi sổ được một. Không migration.

## Kiểm
- `web/src/openitems.test.ts`: đổi ngày hai chiều (31/03 còn 100, 01/04 còn 50), lỗi mạng rồi Thử lại, đổi công ty và loại nghiệp vụ, hai phản hồi đảo thứ tự, lỗi về muộn, bỏ danh sách khi đóng hộp.
- `tests/Hak.Integration.Tests/AdvanceTests.Erp25.cs`, `EquityTests.Erp25.cs`: khoản ghi sổ sau ngày, khác nhà cung cấp, cộng vượt số mở bị từ chối lúc lưu; hai khoản tạm ứng cùng trả một khoản phải trả chỉ ghi sổ được một; khoản lương ghi sau ngày quyết toán bị từ chối; chuyển nợ thành vốn kiểm ngày và số còn mở.
- `web/e2e/erp25-congno.e2e.mjs` (CI e2e): quyết toán trừ lương và chuyển nợ thành vốn, chặn mạng khi đổi ngày, Thử lại, về ngày cũ phải chọn lại.
Chưa thử trên trình duyệt với dữ liệu thật; máy làm việc không có .NET nên phần máy chủ chỉ kiểm qua CI.
