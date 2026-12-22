# Sửa bốn lỗi kho và giá vốn — 22/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Kế toán trưởng duyệt sửa theo đề xuất ngày 22/12/2026. Không migration.

| Mã | Mức | Lỗi | Cách sửa | Test |
|---|---|---|---|---|
| BIZ-03 | P1 | Kho bình quân cuối tháng: đảo phiếu xuất sang tháng sau khi tháng gốc chưa tính giá → hàng về kho có số lượng, không có giá trị; giá vốn thừa (ví dụ 4 tấn = 400.000); tháng sau nữa bị chặn tính giá. | `StockService.ReverseDocumentAsync` từ chối `CostingPending` khi ngày đảo khác kỳ với phiếu chưa có giá trị, kèm hướng xử lý. Tháng gốc đã tính giá thì trước nay đã bị chặn (`PeriodCosted`). | `MonthlyAverage_UncostedIssue_CannotBeReversedInAnotherMonth`, `ImmediateCosting_IssueCanStillBeReversedInAnotherMonth` |
| INV-01 | P1 | Phát hiện khi sửa BIZ-03: đảo phiếu xuất **trong cùng tháng** (chưa tính giá) để lại hai dòng không có giá trị; mọi tháng sau báo "còn nghiệp vụ kỳ trước chưa tính giá", báo cáo vẫn đếm là chờ tính giá. | Khi đảo cùng kỳ, chốt giá trị 0 cho cả hai dòng (số lượng và giá trị đều triệt tiêu). | như trên |
| BIZ-07 | P2 | Báo cáo tồn MT/BDMT trừ dăm trả nhà cung cấp theo bình quân kho và chờ chứng thư, trong khi hóa đơn trả hàng theo tỷ lệ dòng gốc (chốt 16/10). | `DrynessService.SupplierReturnBdmtAsync` + `DrynessCalculator.ProRata` dùng chung với hóa đơn; dòng này không còn trong danh sách chờ đo. Phiếu lập tay lấy BDMT của hóa đơn trả hàng khi đã gắn. Đã có kết quả đo thì vẫn dùng kết quả đo. Không ảnh hưởng sổ cái. | `PurchaseReturn_OfWoodChips_*` |
| UI-17 | P2 | Kiểm kê: đổi ngày sau khi lấy tồn vẫn dùng tồn ngày cũ; phiếu thừa và thiếu gửi hai lệnh, lỗi giữa chừng rồi bấm lại thì trùng. | Khóa lập phiếu / in cho tới khi lấy lại tồn (giữ số thực tế đã nhập); `POST /stock-documents/count-adjustment` lập cả hai trong một giao dịch. | `StockCount_*`, E2E |
| UI-18 | P2 | Quá 1.000 phiếu kho: không thay được kết quả đo phiếu cũ, thiếu phiếu để lập hóa đơn / biên bản kiểm nghiệm, đếm sai phiếu nháp. | `GET /stock-documents/page` nhận `type`, `status`, `partnerId`; `web/src/stockdocs.ts`; kết quả đo mang `documentId`. | `stockdocs.test.ts`, E2E |

## Dữ liệu cũ
Không tự sửa dữ liệu đã có. Phiếu xuất đã từng đảo sang tháng khác khi chưa tính giá, hoặc cặp xuất – đảo cùng tháng lập trước bản này, vẫn còn dòng chưa có giá trị và cần xử lý riêng nếu gặp.

## Kiểm chứng
- BIZ-03 và BIZ-07: test đỏ trước khi sửa, xanh sau khi sửa. UI-17, UI-18: lỗi xác nhận bằng đọc mã, có E2E và unit test giữ hành vi mới.
- Backend: 126/126 domain. Tích hợp SQLite 492 test: lần chạy đủ đạt 491, ca còn lại phát hiện INV-01; sau khi sửa INV-01 chạy lại 24/24 test kho và độ khô. Toàn bộ SQLite và PostgreSQL chạy lại trên CI của PR.
- Frontend 79/79, build đạt, lint 0 lỗi / 26 cảnh báo có sẵn, E2E 19/19.
