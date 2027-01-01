# ERP 15, phát hiện 2 và 3: phản hồi cũ ghi đè số của ngày mới

Nguồn: báo cáo rà soát ERP 15 trên main 8d28612 (Open Code Review), kiểm lại trên main 2bacb1d.

## Lỗi
- Vốn góp, tab Chủ sở hữu (`Equity.tsx`) và Nợ khó đòi đã xử lý (`BadDebts.tsx`) tải theo ngày bằng `setRows(await get(...))`. Đổi 02/04 rồi 03/04 nhanh, phản hồi 02/04 về sau ghi đè số 03/04, trong khi tên tệp và tiêu đề xuất Excel vẫn tính theo 03/04. Nút xuất vẫn bấm được lúc đang tải. Lỗi của ngày cũ về muộn cũng hiện đè lên màn.
- Rà cùng mẫu trên các màn khác: tab Góp / rút vốn (theo khoảng ngày của bộ lọc) và Tuổi nợ tạm ứng (theo ngày xem sổ) cũng để phản hồi cũ ghi đè.

## Sửa
- Dùng `useFresh` sẵn có (`web/src/fresh.ts`) cho cả bốn chỗ: mỗi lần tải gắn với ngày (hoặc khoảng ngày) đang chọn; đổi ngày thì bỏ số cũ ngay, phản hồi và lỗi của lần tải cũ bị bỏ im lặng.
- Vốn góp, nợ khó đòi: lần tải giữ cả ngày lẫn dòng; tên tệp, tiêu đề xuất lấy ngày của chính lần tải đó; nút Xuất Excel tắt khi đang tải hoặc tải lỗi (`ready`).
- Đổi công ty đã dựng lại toàn bộ màn (`App.tsx`, khóa `company.id`), nên không cần thêm công ty vào khóa. Không đổi máy chủ, không migration.

## Kiểm
`web/e2e/erp15-dongbo.e2e.mjs` (CI e2e), giả lập API với ngày chậm 700 ms, ngày nhanh 10 ms:
- vốn góp: 02/04 rồi 03/04, số 200 của 02/04 không ghi đè 300; tệp Excel tên theo 03/04, tiêu đề "Tính đến ngày 03/04", có 300, không có 200; lỗi của ngày cũ về muộn không hiện;
- nợ khó đòi: dòng, tiêu đề, tên tệp cùng ngày 03/04; đang tải thì nút xuất tắt;
- tuổi nợ tạm ứng: phản hồi ngày cũ không thay ngày mới.
Chưa thử bản in thật và đối chiếu tổng với sổ chi tiết trên máy chủ thật.
