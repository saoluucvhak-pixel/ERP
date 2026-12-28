# Nâng cấp TSCĐ: sửa chữa theo sổ cái, bảo hiểm, bảo hành, kiểm định, tạm dừng, khấu hao thuế, phân bổ 627, giá thành — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Nhánh `claude/project-thread-tzxqab`, PR #180. Migration `Phase62AssetLifecycle` cho SQLite và PostgreSQL, sinh lại sau `Phase61TaxBudget` (PR 181), tức sau cả `Phase60AdvanceSettlements` (PR 176) và `Phase55StockControls` (PR 179). Không thêm quyền mới.

Báo cáo này chỉ ghi điều đã chạy thật. Số kết quả kiểm thử ở mục 5.

## 1. Đã làm theo yêu cầu

| Hạng mục | Nội dung | Mã chính |
|---|---|---|
| 1.1 | Chi phí vật tư lấy giá xuất kho thực tế (`StockValuation` + điều chỉnh); phiếu xuất nháp hoặc chưa tính giá là "tạm tính"; phiếu xuất đã đảo không tính | `AssetRepairCosts.cs` |
| 1.1 | Gắn nhiều dòng Nợ đã ghi sổ vào phiếu sửa chữa (`AssetRepairCostSource`), không vượt số của dòng, chứng từ đảo thì tự bỏ hiệu lực; phiếu cũ giữ số khai tay | `AssetRepairCosts.cs`, `AssetRepairService.cs` |
| 1.1 | Mục đối chiếu thứ 14 `ASSET_REPAIRS` | `ReconciliationCenterService.Repairs.cs` |
| 1.2 | Đóng phiếu theo ba hướng `Expense`, `Prepaid242`, `Capitalize`; thẻ 242 con có `ParentAssetId`, `SourceRepairId` | `AssetRepairService.cs`, `AssetService.cs` |
| 1.2 | Nâng cấp tăng nguyên giá từ dòng Nợ 211, 213 đã ghi sổ, bản ghi bất biến, chia đoạn lịch chung với đánh giá lại, chặn đảo chứng từ nguồn | `AssetImprovementService.cs`, `AccountingEngine.cs` |
| 2 | Bảo hành trên thẻ và cảnh báo khi lập yêu cầu, phiếu sửa chữa; đơn bảo hiểm nhiều tài sản, gắn thẻ 242, yêu cầu bồi thường; giấy kiểm định; nhắc trước 30 ngày và quá hạn ở màn TSCĐ và Trang chủ | `AssetComplianceService.cs`, `HomeService.cs` |
| 3.1 | Lịch sử tạm dừng, có và không ngừng trích; chặn ghi lùi vào kỳ đã chạy khấu hao | `AssetService.Suspension.cs`, `AssetSuspension.cs` |
| 3.2 | Khấu hao tính thuế TNDN theo mức nguyên giá tối đa, số tháng tối thiểu khai trên thẻ; đưa phần không được trừ vào `[B4]` | `AssetTaxService.cs` |
| 4.1 | Chặn tính giá thành khi chưa chạy khấu hao kỳ đó, mã `DEPRECIATION_PENDING`; gợi ý chi phí chung cố định cộng khấu hao ghi thẳng 154 | `ProductionCostService.cs`, `AssetService.Costing.cs` |
| 4.2 | Phân bổ 627 cho nhiều đối tượng theo sản lượng, vật liệu, nhân công hoặc hệ số nhập tay; chia phần dư lớn nhất; xem trước có dấu; lập chứng từ `HAK.CLOSING.COST` | `ClosingService.Overhead.cs`, `OverheadAllocation.cs` |
| 5 | Cột 360 độ và năm nhóm lọc nhanh trên danh sách TSCĐ; hộp thoại bảo hiểm, kiểm định, nâng cấp, tạm dừng, chi phí sửa chữa, phân bổ 627, khấu hao thuế, tách bằng `lazy()`; mục Ctrl+K | `web/src/` |

## 2. Sửa trong phiên làm tiếp (28/12/2026)

1. **Hòa main sau PR 176.** Không có xung đột chữ. `AccountingEngine.cs` giữ cả phần chặn đảo nguồn nâng cấp (nhánh này) lẫn `AdvanceService.OnVoucherPostedAsync` (PR 176); không đổi cách hạch toán nào. Migration cũ của nhánh bị bỏ, `Phase61AssetLifecycle` sinh lại trên nền main mới cho cả hai provider (tệp Designer và ModelSnapshot có đủ bảng, cột của `Phase60`), rồi chép lại phần viết tay: chuyển ngày đình chỉ cũ thành lần tạm dừng, trigger bất biến, `Down` của SQLite bằng `DROP COLUMN` để không dựng lại bảng thẻ tài sản. `dotnet ef migrations has-pending-model-changes` báo không còn thay đổi ở cả hai.
2. **Lỗi chỉ có trên PostgreSQL:** mục đối chiếu `ASSET_REPAIRS` so `ClosedAt` với mốc ngày không ghi múi giờ, PostgreSQL từ chối. Nay mốc là UTC.
3. **Tính giá thành xét khấu hao trước khi xét phần chưa chuyển.** Trước đây quên khấu hao thì báo "chưa chuyển 627" trước; người dùng chuyển xong lại bị báo thiếu khấu hao rồi phải chuyển lần nữa.
4. **Chi phí sửa chữa:** bỏ gắn một dòng trên hộp thoại rồi gắn lại ngay trước khi lưu thì trước đây dòng không hiện lại (máy chủ coi phần phiếu đang giữ là đã gán). Danh sách chứng từ nay trả thêm `Held` là phần phiếu đang giữ; màn trừ phần này khi dòng vừa bỏ gắn.
5. **Nâng cấp thẻ theo thời gian (`TimeBased`):** ô "Số tháng sử dụng còn lại" bị ẩn trong khi máy chủ nhận số này để tính ngày kết thúc mới. Nay hiện cho mọi phương pháp. Câu hướng dẫn trên hộp thoại sửa thành "tính từ kỳ ghi ở bảng xem trước (kỳ đầu tiên chưa chạy khấu hao)", đúng với cách máy chủ đang tính.
6. **Trang báo sự cố trên điện thoại** hiện cảnh báo còn hạn bảo hành, như màn bảo trì trên máy tính.
7. **Hòa main sau PR 183, 179, 182, 181.** PR 181 (thuế, ngân sách) vào main trước nên giữ `Phase61`; migration của nhánh này đổi thành `Phase62AssetLifecycle`, sinh lại trên nền main có `Phase55StockControls` và `Phase61TaxBudget` cho cả hai provider, chép lại phần viết tay. Xung đột chữ chỉ ở tài liệu, `ci.yml` (hai bên cùng nới 60 phút), `screenaccess.ts`, `AssetMaintenance.tsx`, `appmodules.ts` (giữ màn của cả hai bên; nhóm "Nghiệp vụ khác" của Tài sản gồm lịch phân bổ, bảo hiểm kiểm định, đánh giá lại). `AccountingEngine.cs` tự hòa; phần của nhánh này (chặn đảo nguồn nâng cấp) không đổi. Test hạ về migration ngay trước rồi nâng lại nay tìm theo hậu tố `AssetLifecycle`, không cố định số thứ tự.

Đã soát lại, không phải sửa: `AssetBooks.tsx` lưu thông tin thẻ gửi đủ bảo hành và mức thuế; phiếu đóng theo hướng đại tu hoặc nâng cấp hiện nút lập thẻ 242 hoặc ghi tăng nguyên giá; dòng `ASSET_REPAIRS` mở đúng phiếu (`assetcycle`, `assetRepair`).

## 3. Cách làm tự chọn, chị chưa xem

1. Nâng cấp không lập bút toán mới: chỉ đưa dòng Nợ tài khoản nguyên giá đã ghi sổ vào thẻ. Hao mòn giữ nguyên; để trống thời gian còn lại thì giữ như cũ. Chỉ hủy được lần cuối, khi chưa khấu hao theo giá mới. Khấu hao theo giá mới tính từ kỳ đầu tiên chưa chạy chứa ngày nâng cấp (tròn tháng, như đánh giá lại).
2. Tạm dừng có ngừng trích chỉ dành cho TSCĐ. Thẻ tính tròn tháng: tháng bắt đầu dừng không trích, tháng dùng lại trích đủ. Các lần dừng không được chồng nhau.
3. Nhân công của phiếu sửa: có dòng chứng từ gắn kèm thì lấy theo đó; chưa có thì lấy số khai tay và ghi rõ là khai tay. Vật tư chưa tính giá thì tạm tính theo đơn giá dự toán. Phiếu đã đóng vẫn gắn thêm chứng từ được.
4. "Chi phí sửa cao" là từ 30% nguyên giá. Nhắc hạn mặc định 30 ngày. Nhóm lọc "sắp hết hạn" gồm cả quá hạn.
5. Đối chiếu phiếu sửa: chứng từ nháp hoặc chưa tính giá là Cảnh báo; đã đảo là Chênh lệch.
6. Khấu hao tính thuế: mức nguyên giá tối đa và số tháng tối thiểu do người dùng khai trên thẻ, phần mềm không viết cứng con số. Phần nguyên giá tăng do đánh giá lại chưa xét riêng, có ghi chú trên bảng.
7. Chặn giá thành xét toàn công ty, không riêng đối tượng đang tính.
8. Mỗi kỳ một cách phân bổ 627; chỉ đổi khi chưa có chứng từ chuyển chi phí còn hiệu lực.
9. `ParentAssetId` và `SourceRepairId` không có khóa ngoại ở cơ sở dữ liệu, vì SQLite phải dựng lại bảng và làm mất trigger; `AssetService` tự kiểm tra.
10. Hạ migration `Phase61` xóa các bảng mới (tạm dừng, nâng cấp, bảo hiểm, kiểm định, chi phí sửa chữa gắn kèm). Nâng lại thì chỉ ngày đình chỉ còn trên thẻ được chuyển lại thành lần tạm dừng (không ngừng trích). Đây là giới hạn của việc hạ phiên bản, không xảy ra khi dùng bình thường.

## 4. Kiểm thử mới

Tích hợp (`tests/Hak.Integration.Tests`), chạy trên cả SQLite và PostgreSQL:

| Ca | Nội dung |
|---|---|
| `AssetLifecycleTests.RepairCost_FollowsStockAndInvoice_ReversalsShowInReconciliation_WarrantyWarns` | Kho FIFO 2,5 + 3,5 triệu: phiếu xuất nháp tạm tính 5 triệu theo dự toán, ghi sổ thì 6 triệu; hóa đơn 4 triệu thay số khai tay 0,9 triệu; gán vượt bị từ chối; `ASSET_REPAIRS` sạch; đảo hóa đơn thì chi phí còn 6 triệu và đối chiếu báo chênh lệch 4 triệu mở đúng phiếu; đảo phiếu xuất thì vật tư không còn tính và có thêm dòng chênh lệch; cảnh báo bảo hành đến hết ngày hạn |
| `…InsuranceAndInspection_AlertBeforeAndAfterExpiry` | Đơn còn 25 ngày, đơn quá 5 ngày, giấy đăng kiểm còn 5 ngày; giấy còn dài không nhắc; đổi số ngày nhắc; thẻ chưa có đơn là "Chưa mua"; gia hạn thì đơn mới thay đơn cũ |
| `…Suspension_PauseOrNot_AndNoBackdatingIntoDepreciatedPeriods` | Dừng vẫn trích giữ 1 triệu mỗi tháng; dừng ngừng trích tháng 3, 4 bằng 0, dùng lại tháng 5 trích đủ, lịch kéo dài hai tháng; chặn lùi vào kỳ đã chạy, chặn chồng lần dừng, chặn hủy lần đã có kỳ chạy theo nó; sổ tài sản khớp sổ cái |
| `…Improvement_RaisesCostFromNextPeriod_LedgerTiesOut_SourceLockedUntilVoided` | 60 triệu đã khấu hao 2 triệu, nâng cấp 12 triệu còn 48 tháng: không thêm chứng từ, tháng 3 trích 1.458.333, tháng 4 1.458.334; sổ tài sản khớp sổ cái ngày 4, 5, 31/3; chặn đảo chứng từ nguồn; hủy được sau khi hủy kỳ chạy; trigger chặn sửa, xóa ở cơ sở dữ liệu |
| `…Overhaul_ClosedAsPrepaid_ChildCardShowsOnParent` | Phiếu đại tu 24 triệu đóng theo hướng 242: đối chiếu nhắc thiếu thẻ, lập thẻ con thì hết nhắc; hồ sơ 360 độ của TSCĐ gốc: chi phí đại tu 24 triệu, đã phân bổ 2 triệu, 4% nguyên giá; thẻ con không gắn vào thẻ không phải TSCĐ |
| `…TaxDepreciation_CapOnCarCost_SplitsDeductibleAndNot` | Xe 2,4 tỷ, mức 1,6 tỷ, 3 tháng: trích 60 triệu, được trừ 40 triệu, không được trừ 20 triệu; thẻ không khai mức thì được trừ toàn bộ |
| `…LifecycleData_MovesToTheOtherDatabase_AndSurvivesMigrationDownAndUp` | Chuyển dữ liệu sang cơ sở dữ liệu kia đủ dòng các bảng mới, trigger còn; hạ về `Phase60` rồi nâng lại: thẻ giữ nguyên, ngày đình chỉ cũ lại thành lần tạm dừng, trigger có lại |
| `ClosingChain137Tests.Overhead627_SplitAcrossTwoProducts_ToTheDong_AfterDepreciation` (theo sản lượng và theo vật liệu) | Quên khấu hao thì xem trước nêu thẻ, tính giá thành bị từ chối `DEPRECIATION_PENDING`; 6274 10 triệu + 6277 1.000.001 chia 3 : 7 thành 3.300.000 và 7.700.001, chia 40 : 60 thành 4.400.000 và 6.600.001; 627 về 0; dấu xem trước sai bị từ chối; không đổi cách chia khi đã có chứng từ; giá thành từng sản phẩm đúng; còn lần tính giá thành của kỳ thì không đảo chứng từ phân bổ; hủy hết thì đảo được và bỏ cách chia được |
| `ImmutabilityParityTests` | Có sẵn từ phiên trước, gồm các bảng mới |

E2E `web/e2e/assetlife.e2e.mjs` trên một công ty riêng: mua TSCĐ, thẻ 242 phí bảo hiểm, lập đơn bảo hiểm trên màn Bảo hiểm, kiểm định; phiếu sửa chữa xuất vật tư, gắn hóa đơn sửa chữa và đóng phiếu trên hộp thoại chi phí; danh sách TSCĐ hiện chi phí sửa 6 triệu và "Sắp hết hạn", lọc "Chưa mua bảo hiểm" thì ẩn; quên khấu hao thì giá thành bị từ chối; chạy khấu hao; phân bổ 627 trên màn Giá thành; tính giá thành hai sản phẩm; chặn đảo chứng từ phân bổ.

## 5. Kết quả đã chạy

Máy làm việc là Linux trên đám mây, .NET SDK 10.0.116, PostgreSQL 16.16; E2E chỉ chạy trên GitHub vì máy này không có trình duyệt.

| Đã chạy | Ở đâu | Kết quả |
|---|---|---|
| `dotnet build` | máy, GitHub | 0 lỗi, 0 cảnh báo |
| Test lõi (`Hak.Domain.Tests`) | máy, GitHub | 218/218 |
| Test tích hợp SQLite, toàn bộ | máy | 1.095/1.098 ở lần đầu: 3 ca đếm số mục đối chiếu còn ghi 14 trong khi nay có 15 mục (thêm tạm ứng của PR 176 và phiếu sửa chữa của đợt này). Sửa số rồi chạy lại 3 ca: đạt. |
| Test tích hợp SQLite, toàn bộ | GitHub (`fae0e5a`) | 1.098/1.098, nhưng bước bị hủy vì chạm giới hạn 40 phút ngay sau khi test xong; main cũng đã chạy 39 phút 27 giây ở `d34c47f`. Nâng giới hạn của bước này lên 60 phút. |
| Test tích hợp PostgreSQL, toàn bộ | máy, PostgreSQL 16 | 1.098/1.098 (332 TradeTests, 766 còn lại) |
| Test tích hợp PostgreSQL, ba phần | GitHub, PostgreSQL 18 (`fae0e5a`) | đạt cả ba |
| `npm test` | máy, GitHub | 439/439 |
| `npm run lint` | máy, GitHub | 0 lỗi |
| `npm run build` | máy, GitHub | đạt, gói lớn nhất 217,57 kB |
| E2E toàn bộ | GitHub (`fae0e5a`) | 228/228, gồm ca mới `assetlife` |
| Bộ cài Windows (`installer-test`) | GitHub | đạt cả bốn kịch bản |

Lần chạy E2E đầu trên GitHub báo 3 lỗi, đã sửa: ca mới đọc số chứng từ từ kết quả ghi sổ (API trả bản không có số), hàng tab Tài sản dài hơn 87 px ở 1366 px (gom Bảo hiểm, kiểm định và Đánh giá lại TSCĐ vào nút "Nghiệp vụ khác"), ca `v153` còn đếm 14 mục đối chiếu.

## 6. Còn lại

- Đối chiếu với dữ liệu thật của chị: thẻ TSCĐ có phiếu sửa chữa cũ, đơn bảo hiểm, giấy kiểm định, một kỳ giá thành có hai sản phẩm trở lên.
- Chị xem các cách làm ở mục 3.
- Chưa gộp: chờ chị bảo gộp.
