# Prompt bàn giao: nâng cấp thuế, phân bổ và ngân sách

Bạn làm tiếp một đợt nâng cấp đang dở của HAK ERP (`saoluucvhak-pixel/ERP`). Phần máy chủ đã viết xong, giao diện chưa có dòng nào. Trả lời người dùng bằng tiếng Việt, gọi "chị", xưng "em".

Đọc `CLAUDE.md` và `STATUS.md` trước. Yêu cầu gốc của chị nằm nguyên văn ở mục 7 và là tiêu chuẩn nghiệm thu.

## 1. Điểm bắt đầu

- Nhánh: `claude/project-thread-ruf5ri`, đã đẩy lên GitHub, chưa có PR. Nếu không được đẩy lên nhánh này thì tạo nhánh mới từ nó.
- Nhánh đã gồm `main` tại 66d2e79 (có PR 178).
- PR 176 (tạm ứng 141, nhánh `feat/advances-141-upgrade`) lúc bàn giao còn mở và có migration `Phase60AdvanceSettlements`. Chị đã chọn gộp PR đó khi kiểm tra đạt hết.
- Đợt song song "Nâng cấp tài sản cố định và khấu hao" cũng thêm migration, sửa bảng kiểm đóng kỳ và phân bổ 627. Ai vào `main` sau thì người đó nối lại migration.

Việc đầu tiên: `git fetch origin main`, hòa vào nhánh. Các tệp trùng với PR 176: `AccountingEngine.cs`, `ReconciliationCenterService.Reports.cs`, `PeriodCloseChecklistService.cs`, `VatService.cs`, `HakDbContext.cs`, hai `HakDbContextModelSnapshot.cs`, `TradeTests.cs`.

## 2. Đã làm

| Phần | Nơi |
|---|---|
| Mô hình | `src/Hak.Domain/Management`, `src/Hak.Domain/Tax/SectorTaxes.cs`, `src/Hak.Data/ManagementModel.cs` |
| Bộ phận, lãi lỗ theo bộ phận | `Management/CostCenterService.cs` |
| Ngân sách, duyệt, so sánh, cảnh báo hoặc chặn | `Management/BudgetService.cs` |
| Lịch phân bổ hai chiều | `Management/DeferredScheduleService.cs`; mục `DEFERRED_SCHEDULE` ở `PeriodCloseChecklistService` (mã màn `deferred`) |
| Thuế tài nguyên, phí thu hộ | `Tax/ResourceTaxService.cs`; dòng phí `IsPassThroughFee` ở `InvoiceService`, `EInvoiceXml`, `VatService` |
| Phân bổ GTGT dùng chung | `Tax/VatOffsetService.Apportionment.cs` |
| Gợi ý B4 | `Tax/CitService.Suggestions.cs` |
| Thuế nhà thầu, TNCN đầu tư vốn | `Tax/WithholdingTaxService.cs` |
| API | `src/Hak.Api/ManagementEndpoints.cs`, `SectorTaxEndpoints.cs`, `VatEndpoints.cs` |
| Migration | `Phase61TaxBudget` ở cả `Hak.Data` và `Hak.Data.Postgres`; trigger PostgreSQL ở `ImmutabilityTriggers.ManagementStatements()` |
| Test | `tests/Hak.Domain.Tests/SectorTaxTests.cs`, `tests/Hak.Integration.Tests/TaxBudgetTests.cs` |

Sáu vai trò tài khoản tùy chọn mới: `PASSTHROUGH_FEE_PAYABLE`, `RESOURCE_TAX_PAYABLE`, `VAT_NON_DEDUCTIBLE_EXPENSE`, `TAX_PENALTY_EXPENSE`, `FCT_VAT_PAYABLE`, `FCT_CIT_PAYABLE`.

**Đã kiểm chứng:** bản dựng 0 lỗi, 0 cảnh báo; test domain 225/225; 12 ca `TaxBudgetTests` đều đạt trên SQLite và PostgreSQL 16, gồm hạ rồi nâng lại migration (11 ca đạt ở lượt chạy chung, ca migration đạt khi chạy lại sau khi sửa câu SQL của chính ca đó). Bộ lọc `ImmutabilityParity|VatTests` đạt trên SQLite.

**Chưa kiểm chứng:** toàn bộ test tích hợp sau khi hòa PR 178, các API mới gọi qua HTTP, test frontend và E2E trên nhánh này. Mốc cũ trước PR 178 để đối chiếu: domain 216, tích hợp 1.052, frontend 427, E2E 224.

## 3. API cho giao diện

Enum trả về và nhận vào dạng chữ. Tên trường xem ở các `record` đầu mỗi service. Nút "ghi" phải gửi `fingerprint` của lần xem trước; bản ghi sửa được phải gửi `rowVersion`.

- `/api/cost-centers`: GET, POST, PUT `/{id}`, GET `/pnl?from&to&costCenterId`.
- `/api/budgets`: GET, POST, PUT `/{id}`; POST `/{id}/submit|return|approve|cancel` với `{rowVersion, reason}`; GET, PUT `/control` với `Warn|Block|Off`; GET `/actual?fiscalYearId&throughPeriod&budgetId&costCenterId`; POST `/check {date, lines[{accountId, amount, costCenterId}]}`.
- `/api/deferred`: GET, POST `/schedules`; GET `/sources?direction&accountId`; POST `/schedules/{id}/cancel`; GET `/preview?periodId`; GET, POST `/runs {periodId, fingerprint}`; POST `/runs/{id}/reverse {reason}`.
- `/api/resource-tax`: `/sources`, `/rates`, `/rates/{id}/void`, `/entries`, `/entries/{id}/void`, `/month?periodId`, `/year?year`, `/voucher {periodId, fingerprint}`, `/declare`, `/fees?from&to`, `/fees/declare`.
- `/api/withholding-tax`: `/terms`, `/terms/{id}/void`, `/preview`, `/vouchers {input, fingerprint}`, `/listing?from&to`, `/declare`, `/investment-pit?from&to`, `/investment-pit/declare`.
- `/api/tax/cit-suggestions?year`, kèm `/thresholds`, `/thresholds/{id}/void`, `/no-invoice`.
- `/api/vat/offset`: GET có thêm `annual`, trả thêm `apportionment`, `problems`, `fingerprint`. **POST nay bắt buộc `fingerprint`**, mà `web/src/Vat.tsx` chưa gửi, nên nút "Tạo chứng từ khấu trừ" đang hỏng cho tới khi sửa. GET `/api/vat/input-lines?from&to`, POST `/api/vat/input-lines/mark {lineIds, kind: SharedInputVat|ExemptInputVat|null, note}`.
- `/api/reports/account-ledger` có thêm `costCenterId` (tính cả bộ phận con). Dòng chứng từ, dòng chứng từ thu chi, dòng hóa đơn có `costCenterId`. `/api/items` có `isPassThroughFee`, `liabilityAccountId`; tạo mặt hàng dịch vụ nhận `isPassThroughFee`, `liabilityAccountCode`.

## 4. Việc còn lại, theo thứ tự

1. **Hòa `main`, nối migration.** Khi hòa migration khác, giữ thân tệp `Phase61TaxBudget.cs` (có trigger viết tay, `DROP COLUMN` thuần cho SQLite), chỉ làm mới snapshot và tệp Designer để gồm cả bảng, cột của migration đứng trước. Nếu phải sinh lại thì chép lại phần viết tay. Migration `Phase61` phải đứng sau migration mới nhất của `main`; tệp mới hơn thì đổi mốc thời gian. Xong thì chạy lại ca `Migration_DownAndUpAgain_KeepsOldData` trên cả hai loại dữ liệu và kiểm `dotnet ef migrations has-pending-model-changes`.
2. **Sửa `Vat.tsx`:** gửi `fingerprint`, thêm lựa chọn quyết toán cả năm, bảng đánh dấu thuế dùng chung, bảng doanh thu chịu thuế, không chịu thuế, tỷ lệ, số không được khấu trừ.
3. **Màn mới:**
   - Danh mục "Bộ phận" ở phân hệ `catalogs` (nội dung ở `Masters.tsx`).
   - "Kết quả theo bộ phận" và "Ngân sách" (lập, gửi duyệt, trả lại, duyệt, hủy, so sánh, chế độ cảnh báo hoặc chặn).
   - "Lịch phân bổ", mã màn `deferred`, theo mẫu `Depreciation.tsx`; mở từ bảng kiểm đóng kỳ đúng kỳ (`closecheck.ts`).
   - "Thuế tài nguyên, phí thu hộ" và "Thuế nhà thầu, đầu tư vốn" ở phân hệ Thuế.
4. **Bổ sung vào màn đang có:** gợi ý B4, ngưỡng tiền mặt và đánh dấu chi không hóa đơn ở `TaxIncome.tsx` hoặc `TaxCitExtras.tsx` (chỉ gợi ý, người dùng tự chọn đưa vào); tạo mặt hàng phí thu hộ; ô bộ phận trên dòng chứng từ, thu chi, hóa đơn; lọc bộ phận ở sổ chi tiết; cảnh báo vượt ngân sách khi lập chứng từ; gợi ý sáu vai trò ở `rolehints.ts`.
5. **Khai màn mới** ở `App.tsx` (`SCREENS`, `LAUNCHER`), `appmodules.ts`, `screenaccess.ts`, `searchcatalog.ts`. Quyền đặt đúng như lời gọi `Require`, `RequireAny` trong service. Hàng tab phải nằm trên một dòng ở 1366 px, thiếu chỗ thì gom vào `groups`.
6. **Test:** unit test frontend cho phần tính toán và khai báo mới; E2E trên công ty mới cho mỗi màn; một ca HTTP cho API mới.
7. **Chạy đủ:** `dotnet test` trên SQLite và PostgreSQL, `npm --prefix web test`, lint, build, E2E.
8. **Tài liệu:** `docs/audit/<ngày>-tax-budget.md`, mục đầu `STATUS.md` với nhãn `AWAITING_REAL_DATA_VALIDATION`, mục "Đang làm dở" của `CLAUDE.md` kèm "Quy tắc rút ra".
9. **Mở PR và theo dõi CI. Không tự gộp:** chị chưa yêu cầu gộp đợt này.

## 5. Điều dễ sai

- Không viết cứng tài khoản, thuế suất, đơn giá hay ngưỡng, kể cả làm giá trị điền sẵn trên màn. Thiếu nguồn thì để trống kèm lý do, không trả 0.
- Bút toán do các service này sinh ra là chứng từ nháp hoặc chứng từ hệ thống qua `AccountingEngine`, không lập bút toán ở nơi khác.
- Dùng `AccountSelect`, `PartnerSelect`, `ItemSelect`, `MoneyInput`, `QtyInput`, `askForm`, `ExportButton`, `useFresh`, `useAction`; hàm và hằng số không đặt chung tệp `.tsx` với component; đường dẫn API không lồng chuỗi mẫu. Có test kiểm các quy tắc này.
- Lint 0, build 0 cảnh báo, mỗi gói giao diện dưới 500 kB, không ghi chữ "Công báo" trên báo cáo.
- Không bỏ qua, không tắt test để lấy xanh. Không đẩy đè lên nhánh người khác.

## 6. Môi trường máy cloud

- .NET: `apt-get update && apt-get install -y dotnet-sdk-10.0`, rồi `dotnet tool restore` trước khi gọi `dotnet ef`. Hai lệnh tạo migration cho hai project ghi ở `CLAUDE.md`.
- PostgreSQL 16 có sẵn: khởi động cụm cổng 5432, tạo role thử nghiệm như `CLAUDE.md`, xuất `HAK_TEST_PG` trong từng lệnh. Chạy SQLite thì `unset HAK_TEST_PG`.
- Build một lần rồi chia test tích hợp thành nhiều phần `--no-build` chạy song song.
- E2E: `E2E_BROWSER_PATH=/opt/pw-browsers/chromium`, chọn tệp bằng `E2E_FILES=e2e/<tên>.e2e.mjs`.

## 7. Yêu cầu gốc của chị (nguyên văn)

Đọc kỹ `CLAUDE.md` và `STATUS.md` trước khi bắt đầu. Trước khi sửa code hoặc tạo migration, bắt buộc chạy `git fetch origin main` và đồng bộ trên `origin/main` mới nhất để nối tiếp đúng `HakDbContextModelSnapshot.cs` hiện hành.

Tuân thủ tuyệt đối các nguyên tắc của HAK: ACID transaction, bất biến sổ cái, `decimal`, không hard-code mã tài khoản hay thuế suất pháp lý cứng (mọi tài khoản qua `AccountRoleMapping` / cấu hình danh mục, mọi đơn giá/thuế suất tài nguyên do người dùng khai báo), kiểm tra quyền backend, `RequireDistinctApprover`, `RowVersion`/`Fingerprint`, UI tiếng Việt 100%.

Hãy thực hiện trọn vẹn 5 hạng mục nâng cấp nghiệp vụ chuyên sâu sau (cả Backend, Migration, API, Web UI và Test):

### 1. Đặc thù Ngành Nước: Khoản Phí/Lệ phí thu hộ trên Hóa đơn bán & Tờ khai Thuế Tài nguyên (`InvoiceService`, `EInvoiceXml`, `Tax`)
- **Phí thu hộ không tính vào Doanh thu & không chịu thuế GTGT trên Hóa đơn bán (ví dụ: Phí bảo vệ môi trường đối với nước thải, Tiền dịch vụ môi trường rừng):**
  - Mở rộng `CommercialInvoiceLine` / `Item`: cho phép khai báo mặt hàng/dòng phí thuộc loại **Khoản thu hộ / Phí nhà nước (`IsPassThroughFee = true`)** gắn tài khoản phải trả thu hộ (`LiabilityAccountId` hoặc vai trò `PASSTHROUGH_FEE_PAYABLE`), không chịu thuế GTGT (`VatRate = null`).
  - Khi ghi sổ hóa đơn bán có dòng phí thu hộ: ghi `Nợ AR_TRADE` (tổng thanh toán gồm tiền nước + GTGT + phí thu hộ) / `Có SALES_REVENUE` (tiền nước) / `Có VAT_OUTPUT` (thuế GTGT) / `Có Tài khoản thu hộ` (phí nước thải/môi trường).
  - Đảm bảo dòng phí thu hộ không bị cộng nhầm vào doanh thu bán hàng trên BCTC và không lệch khi đối soát 3 nguồn GTGT (`VatService.ReconcileAsync` tách riêng phần phí thu hộ khỏi doanh thu tính thuế GTGT) cũng như xuất đúng cấu trúc XML hóa đơn điện tử (`EInvoiceXml`).
- **Sổ theo dõi sản lượng khai thác & Tờ khai Thuế Tài nguyên (`ResourceTaxService`):**
  - Cho phép khai báo Danh mục nguồn tài nguyên khai thác (nước mặt, nước dưới đất...) với sản lượng khai thác thực tế kỳ này ($m^3$), sản lượng nước thương phẩm, giá tính thuế tài nguyên đơn vị và thuế suất do đơn vị cấu hình theo quyết định của UBND tỉnh.
  - Tự động tính số thuế tài nguyên phát sinh trong kỳ, sinh chứng từ nháp hạch toán chi phí thuế tài nguyên (ghi Nợ tài khoản chi phí sản xuất/giá thành do người dùng chọn / ghi Có vai trò `RESOURCE_TAX_PAYABLE`), tích hợp vào `TaxObligationService` và bảng tổng hợp số liệu phục vụ tờ khai tháng `01/TAIN` & quyết toán năm `02/TAIN`.

### 2. Phân bổ Thuế GTGT đầu vào dùng chung & Gợi ý tự động Chi phí không được trừ TNDN (`VatOffsetService` & `CitService`)
- **Phân bổ GTGT đầu vào dùng chung cuối kỳ/cuối năm (`VatOffsetService`):**
  - Hiện tại `VatOffsetService` khấu trừ 100% thuế GTGT đầu vào. Hãy bổ sung bước kiểm tra doanh thu trong kỳ từ hóa đơn bán đã ghi sổ: nếu trong kỳ vừa có **doanh thu chịu thuế GTGT (gồm cả 0%)** vừa có **doanh thu không chịu thuế GTGT (`VatRate == null`, không tính các dòng phí thu hộ)**, hệ thống cho phép đánh dấu thuế GTGT đầu vào dùng chung và tự động tính tỷ lệ được khấu trừ `= Doanh thu chịu thuế / Tổng doanh thu`.
  - Phần GTGT đầu vào không được khấu trừ tự động sinh dòng bút toán kết chuyển vào tài khoản chi phí/giá vốn (vai trò `VAT_NON_DEDUCTIBLE_EXPENSE`) trong chứng từ khấu trừ thuế cuối kỳ, có bảng xem trước minh bạch kèm `Fingerprint`.
- **Trợ lý quét tự động gợi ý Khoản điều chỉnh tăng lợi nhuận trước thuế (`CitService` - Chỉ tiêu `B4`):**
  - Thêm chức năng `SuggestAdjustmentsAsync(ctx, year)` trên màn hình Thuế TNDN (chỉ gợi ý để kế toán chọn đưa vào `CitAdjustments`, tuyệt đối không tự ý ghi đè):
    1. Hóa đơn mua hàng/dịch vụ có tổng thanh toán từ ngưỡng thanh toán không dùng tiền mặt trở lên (ngưỡng do người dùng cấu hình theo thời kỳ, ví dụ `5.000.000` đồng từ `01/07/2025` hoặc `20.000.000` đồng trước đó) nhưng được tất toán bằng tài khoản tiền mặt (`CashKind.Cash`).
    2. Các bút toán chi phí ghi trên tài khoản được gắn thẻ/vai trò tiền phạt vi phạm hành chính, chậm nộp thuế (`TAX_PENALTY_EXPENSE`) hoặc các khoản chi không có hóa đơn đã đánh dấu.

### 3. Phân hệ Thuế Nhà thầu nước ngoài (`FCT - Foreign Contractor Tax`) & Thuế TNCN Đầu tư vốn
- Xây dựng `WithholdingTaxService`:
  - Cho phép gắn điều khoản Thuế nhà thầu (phương pháp `NET` — doanh nghiệp nộp thay, hoặc `GROSS` — khấu trừ từ tiền trả nhà thầu; tỷ lệ % GTGT trên doanh thu tính thuế và tỷ lệ % TNDN trên doanh thu tính thuế do kế toán nhập theo hợp đồng) khi thanh toán/ghi nhận hóa đơn dịch vụ, bản quyền, phần mềm nước ngoài.
  - Tự động tính doanh thu Gross-up chuẩn công thức thuế nhà thầu, sinh chứng từ nháp hạch toán thuế nhà thầu phải nộp (`FCT_VAT_PAYABLE`, `FCT_CIT_PAYABLE`) và phần thuế GTGT nhà thầu nộp thay được khấu trừ đầu vào (`VAT_INPUT`), kèm bảng kê phục vụ tờ khai `01/NTNN`.
  - Liên thông số thuế TNCN khấu trừ từ chia cổ tức cá nhân (`EquityService` — `DIVIDEND_PIT_PAYABLE`) vào bảng kê tờ khai khấu trừ thuế đầu tư vốn (`06/TNCN`) và `TaxObligationService`.

### 4. Lịch phân bổ tự động Doanh thu chưa thực hiện & Chi phí trả trước phi vật chất (`DeferredScheduleService`)
- Xây dựng bộ quản lý hợp đồng/khoản phân bổ nhiều kỳ (`DeferredSchedule` + `DeferredScheduleRun`, áp dụng cho cả hai chiều: **Doanh thu nhận trước phân bổ dần vào doanh thu** và **Chi phí trả trước dịch vụ như bảo hiểm, thuê phần mềm, cấp quyền khai thác nước phân bổ dần vào chi phí**):
  - Khai báo nguồn chứng từ gốc (`JournalLineId`), tổng số tiền, ngày bắt đầu, số kỳ/ngày kết thúc, phương pháp phân bổ (theo tháng tròn hoặc theo số ngày thực tế trong kỳ), tài khoản chờ phân bổ và tài khoản nhận doanh thu/chi phí (kèm `CostCenterId` nếu có).
  - Chạy phân bổ cuối kỳ sinh chứng từ hệ thống/nháp tương tự `DepreciationRun`, có hủy lần chạy ngược thứ tự kỳ và tích hợp mục nhắc xác nhận vào `PeriodCloseChecklistService` nếu còn khoản đang hiệu lực chưa phân bổ trong kỳ.

### 5. Quản trị theo Trung tâm chi phí / Bộ phận (`CostCenter`) & Kiểm soát Ngân sách (`BudgetService`)
- **Chiều quản trị `CostCenter` (Bộ phận / Nhà máy nước / Trạm bơm / Chi nhánh):**
  - Thêm danh mục `CostCenter` (`Code`, `Name`, `ParentId`, `IsActive`) và trường tùy chọn `CostCenterId` trên `VoucherLine` / `JournalLine` (giữ `null` cho toàn bộ dữ liệu cũ, không phá vỡ bất kỳ test hay báo cáo hiện hành nào).
  - Lên **Báo cáo Kết quả hoạt động (Doanh thu – Chi phí – Lãi/Lỗ) theo Trung tâm chi phí** và bộ lọc `CostCenterId` trên sổ chi tiết doanh thu/chi phí.
- **Kế hoạch Ngân sách (`Budget` & `BudgetLine`):**
  - Cho phép lập dự toán ngân sách theo Năm/Kỳ cho từng Tài khoản chi phí (hoặc cặp Tài khoản + `CostCenter`), có luồng duyệt phiên bản ngân sách.
  - Cung cấp báo cáo **Thực hiện so với Ngân sách (`Actual vs. Budget`, tỷ lệ % sử dụng, số vượt dự toán)** và cảnh báo mềm (hoặc chặn theo cấu hình công ty) khi lập chứng từ chi phí vượt ngân sách kỳ/năm.

### Yêu cầu kiểm thử & bàn giao
- Viết đầy đủ unit test + integration test cho: hóa đơn bán có phí nước thải thu hộ (đối soát GTGT & XML HĐĐT không lệch), tính thuế tài nguyên nước, phân bổ GTGT đầu vào dùng chung khi có doanh thu không chịu thuế, quét hóa đơn mua trả tiền mặt vượt ngưỡng cho `03/TNDN`, tính thuế nhà thầu Gross/Net, phân bổ doanh thu nhận trước nhiều kỳ + checklist đóng kỳ, và báo cáo P&L theo `CostCenter` + so sánh `Budget vs Actual`.
- Migration chạy sạch cả `Up` và `Down` trên SQLite & PostgreSQL.
- Chạy `dotnet test`, `npm --prefix web test`, `npm --prefix web run build` xanh 100%, cập nhật `STATUS.md` và `CLAUDE.md`.
