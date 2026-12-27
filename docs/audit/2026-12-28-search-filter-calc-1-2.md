# Tìm kiếm, bộ lọc, tính toán: đợt 1 và 2 — 28/12/2026

Chị duyệt đợt 1 và 2 ngày 28/12/2026 theo các đề xuất của báo cáo khảo sát (Claude Doc "Khảo sát tìm kiếm, bộ lọc, tính toán HAK Accounting"). Các đợt 3 đến 8 chưa được duyệt.
Nhánh `claude/tim-kiem-bo-loc-dot-1-2` (làm tiếp từ `claude/project-thread-d5iu8w`, đã hòa `main` tại `f943566`, có PR 176 và PR 183). PR 183 chặn đơn kế thừa giảm giá lần hai khi vật tư đã có chiết khấu trong hợp đồng, nên ca chênh lệch giá dùng hợp đồng không chiết khấu: đơn 2.000.000 giảm 10% ra −10% (cách cũ ra 0%). Không có migration, không đổi định khoản, số dư, phương pháp tính thuế, dữ liệu lịch sử, phân quyền.

## Quyết định áp dụng (chị duyệt theo đề xuất)

- Giá trị đơn trừ vào hợp đồng: **sau chiết khấu, trước thuế**, làm tròn như hóa đơn.
- Giá trị để kiểm hạn mức tín dụng: làm tròn như hóa đơn, **gồm thuế**.
- Ô tìm nhận số âm và so theo đúng dấu của số trên danh sách.

## Lỗi đã sửa và ca kiểm tra

Số trong ngoặc là số lỗi của báo cáo khảo sát.

| Lỗi | Sửa ở | Ca kiểm tra |
|---|---|---|
| (1, 2) Hợp đồng bỏ qua chiết khấu của đơn; chênh lệch giá so giá chưa chiết khấu | `Hak.Domain/Trade/LineMoney.cs`, `ContractService` | `ContractTests.CallOff_IsMeasuredAfterDiscount_BeforeTax_LikeTheInvoice` |
| (10) Hạn mức tín dụng lệch hóa đơn 1 đồng | `SalesOrderCheckService` dùng `LineMoney` | `TradeTests.Credit_OrderValue_IsRoundedLikeTheInvoice` (9.005, CK 10%, thuế 10%: 8.914 như hóa đơn, cách cũ 8.915) |
| (14) Số tạm tính phiếu nhập làm tròn khác hóa đơn | `web/src/stockLines.ts` dùng `lineAmount` | `stockLines.test.ts` |
| (8) Bảng dữ liệu so, xếp số lớn qua số thực | `datatable.ts` dùng `compareDecimal`, `matchesQuery` nhận chuỗi | `datatable.test.ts`, ca chung `tests/search-cases.json` (999.999.999.999.999,9999; 9.007.199.254.740.993) |
| (3) Ô tìm hiểu sai `> 500tr`, `> = 5tr`, số âm, `!=`, `≥`, khoảng | `ListSearch.cs`, `filter.ts` (cùng quy tắc) | `tests/search-cases.json` chạy ở cả `ListSearchTests` và `filter.test.ts` |
| (19) Máy chủ không bỏ dấu ü, ñ; khoảng ngày ngược không báo | `VnText.cs`; `SmartFilter` báo khi Từ ngày sau Đến ngày | ca chung; `listpages.test.ts` |
| (7) `>500tr` không ra dòng ở đơn hàng, chứng từ, phiếu kho | `TradeEndpoints` (/orders), `VoucherSearch`, `StockService.DocumentAmountsAsync`; gợi ý ở 4 màn | `ListPagingEndpointTests` |
| (4, 5) "Tải thêm" kẹt hoặc sót dòng khi danh sách đổi | Máy chủ: `ListCursor`, `ListPages.PageAsync`, tham số `after`, kết quả `next`. Giao diện: `listpages.ts`, `serverlist.ts`, `ListTail.tsx`, `PastVouchers.tsx`, phiếu kiểm kê, `stockdocs.ts` | `ListPagingEndpointTests` (5 danh sách, thêm một dòng và một dòng rời bộ lọc giữa hai lần tải; SQLite và PostgreSQL), `listpages.test.ts` |
| (6) Bộ lọc nhớ dùng chung giữa người dùng, công ty | khóa `hak.filter.<người dùng>.<công ty>.<màn>` (`filterKey`), mã người dùng lấy từ `/me` trước khi vào màn (`App.tsx`, `session.userId`) | `v135.test.ts` |
| (9) Bộ lọc đã lưu có điều kiện không còn vẫn áp | `applySaved` báo ô không còn trên màn; khóa hợp lệ ngoài ô chọn khai bằng `keys` (`account` ở màn Chứng từ) | `v135.test.ts` |
| (16) Ô chọn hợp đồng khi lập đơn cắt ở 500 | `/contracts?usable=true`, `ContractService.UsableAsync` | `ContractAlertsScaleTests` |
| (17) Danh sách bị cắt không báo | Báo cáo thực hiện hợp đồng bỏ trần 500; danh sách 5.000 dòng báo qua `useListFilter` và `AssetMaintenance` (`cappedNote`) | `ContractAlertsScaleTests`, `listpages.test.ts` |
| (18) Ngày cắt từ UTC, việc trước 7 giờ sáng lùi một ngày | `localDay` thay `.slice(0, 10)` ở `Einvoice.tsx`, `RebateAmendments.tsx`, `Admin.tsx`, `ReportEngine.tsx`, `TaxDossiers.tsx`, `PrintTemplates.tsx` | chưa có ca riêng (hàm `localDay` đã có ca) |

Thêm: tìm phiếu kho theo số tiền khi thiếu quyền xem chứng từ thì báo rõ "cần quyền xem chứng từ, bỏ điều kiện số tiền để tìm theo chữ" (400), không báo thiếu quyền chung (403). Các vai trò dựng sẵn đều có quyền xem chứng từ nên chưa có ca kiểm tra.

## Quy tắc rút ra

1. `filter.ts` và `ListSearch.cs` cùng một quy tắc; sửa một bên thì sửa cả hai và thêm ca vào `tests/search-cases.json`.
2. Tiền một dòng mua, bán (hợp đồng, hạn mức, tìm theo số tiền, số tạm tính) đi qua `LineMoney` ở máy chủ và `lineAmount` ở web, đúng thứ tự của hóa đơn.
3. Danh sách phân trang ở máy chủ: thứ tự luôn kết thúc bằng khóa (`Id`), tải tiếp bằng `after` = `next`; màn Chứng từ lật trang theo số trang nên giữ `skip`. Danh sách mới thì trả `next` và gọi qua `useServerList`.
4. Dữ liệu nhớ trên máy (bộ lọc) theo người dùng và công ty: `filterKey`, `savedKey`.

## Ngoài phạm vi, đã biết

- Hợp đồng có đơn giá theo BDMT nhưng lượng theo MT chưa được quy đổi khi trừ vào hợp đồng.
- Đợt 3 đến 8 chưa được duyệt.
- Danh sách đề nghị tạm ứng (`/advances/page`, PR 176) vẫn tải thêm theo số thứ tự.
