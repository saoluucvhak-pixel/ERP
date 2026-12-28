# Prompt bàn giao: hoàn tất đợt nâng cấp TSCĐ, sửa chữa, bảo hiểm, khấu hao, giá thành

Em làm tiếp một việc đang dở trên repo `saoluucvhak-pixel/ERP`, nhánh **`claude/project-thread-tzxqab`** (chưa có PR). Trả lời bằng tiếng Việt, gọi người dùng là "chị", xưng "em". Đọc `CLAUDE.md` và `STATUS.md` trước. Yêu cầu gốc của chị chép đầy đủ ở Phần 6; các phần trước cho biết cái gì đã làm và cái gì còn lại. Không làm lại từ đầu.

## 1. Tình trạng lúc bàn giao (28/12/2026, 02:00 giờ Việt Nam)

- Nhánh đã ghép `main` tại `66d2e79` (gồm PR 173 đến 178). Lúc bàn giao `main` chưa có commit mới hơn.
- Máy chủ (hạng mục 1 đến 4): đã viết xong mã, API và migration `Phase61AssetLifecycle` cho cả SQLite và PostgreSQL.
- Giao diện (hạng mục 5): đã viết xong mã, **chưa mở thử trên trình duyệt lần nào**.
- Chưa có kiểm thử tích hợp mới, chưa có E2E mới, chưa có báo cáo, chưa sửa `CLAUDE.md` và `STATUS.md`, chưa mở PR.

| Đã chạy | Kết quả |
|---|---|
| `dotnet build` | 0 lỗi, 0 cảnh báo |
| Test Domain | 218/218 |
| Test tích hợp SQLite có sẵn, hai nhóm liên quan (tài sản, bất biến, migration, sổ; kết chuyển, giá thành, đóng kỳ, chuyển dữ liệu, Trang chủ) | 88/88 và 76/76, chạy trước khi viết giao diện; sau đó máy chủ chỉ sửa một dòng ở `AssetEndpoints.cs` |
| `npm test` trong `web` | 438/438 |
| `npm run build` | đạt, gói lớn nhất 217,57 kB |
| `npm run lint` | đạt, 0 lỗi |

**Chưa chạy:** phần còn lại của test tích hợp SQLite (có `TradeTests`, `ApiTests`), toàn bộ PostgreSQL, toàn bộ E2E. Không ghi các phần này là đã đạt.

## 2. Mã đã có, xem ở đâu

- **Chi phí sửa chữa:** `src/Hak.Application/Assets/AssetRepairCosts.cs` là nơi duy nhất tính chi phí thực tế; `AssetRepairService.cs` (đóng phiếu theo `RepairNature`, cảnh báo bảo hành).
- **Nâng cấp tăng nguyên giá:** `AssetImprovementService.cs`; lịch khấu hao đi qua `AssetService.HistoryAsync` và `Stage`, chung với đánh giá lại.
- **Tạm dừng:** `AssetService.Suspension.cs`, `src/Hak.Domain/Assets/AssetSuspension.cs`.
- **Bảo hiểm, bồi thường, kiểm định, tình trạng 360 độ:** `AssetComplianceService.cs`; nhắc hạn ở `HomeService.cs`.
- **Khấu hao tính thuế:** `AssetTaxService.cs`, đưa số cả năm vào `[B4]`.
- **Chặn giá thành khi chưa khấu hao:** `AssetService.Costing.cs`, `ProductionCostService.cs`, mã lỗi `ErrorCodes.DepreciationPending`.
- **Phân bổ 627:** `src/Hak.Application/Rules/ClosingService.Overhead.cs`, `src/Hak.Domain/Production/OverheadAllocation.cs`.
- **Đối chiếu:** mục thứ 14 `ASSET_REPAIRS` ở `ReconciliationCenterService.Repairs.cs`.
- **API:** `src/Hak.Api/AssetEndpoints.cs` (dưới `/api/assets`), `Phase2Endpoints.cs` (`/api/closing/overhead`).
- **Giao diện mới:** `AssetCare.tsx` (màn `assetcare`, "Bảo hiểm, kiểm định"), `AssetImprove.tsx`, `AssetSuspend.tsx`, `RepairCosts.tsx`, `OverheadAllocation.tsx`, `TaxDepreciation.tsx`, `PickLines.tsx`, `carestate.ts`, `overhead.ts`, `carestate.test.ts`. Đã gắn vào `Assets.tsx`, `AssetJournal.tsx`, `AssetMaintenance.tsx`, `AssetBooks.tsx`, `AssetAllocation.tsx`, `Depreciation.tsx`, `Production.tsx`, `searchcatalog.ts` và các tệp khai màn.

## 3. Cách làm đã chọn (chị chưa xem; ghi vào báo cáo)

1. Nâng cấp không lập bút toán mới: chỉ đưa dòng Nợ tài khoản nguyên giá đã ghi sổ vào thẻ. Hao mòn giữ nguyên; để trống thời gian còn lại thì giữ như cũ. Chỉ hủy được lần cuối, khi chưa khấu hao theo giá mới.
2. Tạm dừng có ngừng trích chỉ dành cho TSCĐ. Thẻ tính tròn tháng: tháng bắt đầu dừng không trích, tháng dùng lại trích đủ. Các lần dừng không được chồng nhau.
3. Nhân công của phiếu sửa: có dòng chứng từ gắn kèm thì lấy theo đó; chưa có thì lấy số khai tay và ghi rõ là khai tay. Vật tư chưa tính giá thì tạm tính theo đơn giá dự toán. Phiếu đã đóng vẫn gắn thêm chứng từ được.
4. "Chi phí sửa cao" là từ 30% nguyên giá. Nhắc hạn mặc định 30 ngày. Nhóm lọc "sắp hết hạn" gồm cả quá hạn.
5. Đối chiếu phiếu sửa: chứng từ nháp hoặc chưa tính giá là Cảnh báo; đã đảo là Chênh lệch.
6. Khấu hao tính thuế: mức nguyên giá tối đa và số tháng tối thiểu do người dùng khai trên thẻ, phần mềm không viết cứng con số. Phần nguyên giá tăng do đánh giá lại chưa xét riêng, có ghi chú trên bảng.
7. Chặn giá thành xét toàn công ty, không riêng đối tượng đang tính.
8. Mỗi kỳ một cách phân bổ 627; chỉ đổi khi chưa có chứng từ chuyển chi phí còn hiệu lực.
9. `ParentAssetId` và `SourceRepairId` không có khóa ngoại ở cơ sở dữ liệu, vì SQLite phải dựng lại bảng và làm mất trigger; `AssetService` tự kiểm tra.

## 4. Việc còn lại

1. **Cập nhật nhánh:** `git fetch origin main` rồi ghép nếu có commit mới. PR 176 (tạm ứng TK 141, migration `Phase60`) còn mở lúc bàn giao. Nếu PR đó vào `main` trước, phần mô hình trong tệp Designer của `Phase61AssetLifecycle` ở cả hai provider phải gồm cả bảng, cột của `Phase60`.
2. **Mở thử giao diện trên trình duyệt:** các hộp thoại mới, bảng tài sản có thêm 7 cột, hàng tab phân hệ Tài sản có thêm một tab phải nằm trên một dòng ở 1366 px (`widths.e2e.mjs`; không đủ chỗ thì dùng `groups` ở `appmodules.ts`).
3. **Điểm nên soát kỹ:**
   - `RepairCosts.tsx`: bỏ gắn một dòng rồi gắn lại, lưu xong hộp phải nhận đúng số mới; phiếu đóng xong phải hiện nút lập thẻ đại tu hoặc ghi tăng nguyên giá.
   - `AssetImprove.tsx`: thẻ theo thời gian (`TimeBased`) đang bị ẩn ô "Số tháng sử dụng còn lại" (biến `timed`), trong khi máy chủ nhận số tháng này để tính ngày kết thúc mới. Bỏ điều kiện ẩn và thử lại; yêu cầu gốc có nêu ngày kết thúc.
   - `AssetBooks.tsx`: lưu thông tin thẻ phải giữ đủ bảo hành và mức thuế.
   - `MobileMaintenance.tsx`: trang báo sự cố trên điện thoại chưa hiện cảnh báo còn hạn bảo hành.
   - Ở danh sách đối chiếu, bấm dòng `ASSET_REPAIRS` phải mở đúng phiếu.
4. **Kiểm thử tích hợp mới**, theo đúng danh sách "Kiểm thử & Hồ sơ nghiệm thu" ở Phần 6, chạy trên cả hai cơ sở dữ liệu. Thêm: mục `ASSET_REPAIRS` có ca gây lệch và ca sạch; migration nâng, hạ, nâng lại giữ dữ liệu; đảo chứng từ phân bổ 627 bị chặn khi còn lần tính giá thành hiệu lực. Mẫu tham khảo: `AssetRevaluationTests.cs`, `ClosingChain137Tests.cs`, `ConstructionHandoverTests.cs`.
5. **E2E mới** (ví dụ `web/e2e/assetlife.e2e.mjs`) theo luồng ở Phần 6. Dùng `openTab`, `pick`, `chooseItem`, `answerConfirms` của `lib.mjs`; không dùng `before` riêng hay chờ cố định.
6. **Chạy toàn bộ:** Domain, tích hợp SQLite, tích hợp PostgreSQL, test web, lint, build, E2E. Test hỏng thì chỉ chạy lại ca hỏng trong lúc sửa. Không bỏ qua hay tắt test.
7. **Hồ sơ:** viết `docs/audit/2026-12-27-asset-lifecycle-insurance-costing.md` (chỉ ghi điều đã chạy thật, kèm Phần 3 ở trên), thêm mục vào "Đang làm dở" của `CLAUDE.md`, cập nhật `STATUS.md` với `AWAITING_REAL_DATA_VALIDATION`.
8. **Mở PR lên `main`** và theo dõi tới khi CI xanh hết. Chị chưa bảo gộp nên không gộp PR.

## 5. Lệnh trên máy cloud Linux

- Cài SDK: `apt-get update && apt-get install -y dotnet-sdk-10.0`; `dotnet tool restore`; `npm --prefix web ci`.
- SQLite: `unset HAK_TEST_PG` rồi `dotnet test tests/Hak.Integration.Tests`.
- PostgreSQL 16 có sẵn: khởi động cụm cổng 5432, tạo role `hak_admin` có quyền superuser, rồi `export HAK_TEST_PG="Host=127.0.0.1;Port=5432;Username=hak_admin;Password=x"` trong từng lệnh. Chia hai phần chạy song song mất khoảng 16 phút.
- E2E: `dotnet build src/Hak.Api`, rồi `E2E_BROWSER_PATH=/opt/pw-browsers/chromium E2E_FILES=e2e/<tên>.e2e.mjs npm --prefix web run e2e`. Nhiều tệp ngăn bằng dấu phẩy; chạy song song phải ở các bản sao thư mục riêng, cổng API cách nhau từ 2.
- Đổi mô hình EF thì sinh migration cho cả `src/Hak.Data` và `src/Hak.Data.Postgres` theo lệnh trong `CLAUDE.md`.

## 6. Yêu cầu gốc của chị (chép lại đầy đủ; bản gốc là tin nhắn đầu tiên của thread "Nâng cấp tài sản cố định và khấu hao")

> Đọc kỹ `CLAUDE.md` và `STATUS.md` trên `main` mới nhất trước khi bắt đầu. Thực hiện đợt nâng cấp toàn diện phân hệ **Tài sản cố định – Sửa chữa/Bảo trì gắn Sổ cái – Bảo hiểm/Bảo hành/Kiểm định – Khấu hao & Phân bổ vào Giá thành sản xuất**.
> 
> Nếu phạm vi lớn, chia thành các commit/đợt logic rõ ràng trên cùng nhánh (hoặc chuỗi PR tuần tự), nhưng mọi bước đều phải giữ toàn bộ test hiện có xanh 100%, sinh đủ migration cho **CẢ HAI provider** (`src/Hak.Data/Migrations` và `src/Hak.Data.Postgres/Migrations` từ `Phase55...` trở đi), giữ nguyên ngân sách gói giao diện Vite mỗi chunk `< 500 kB` (tách màn mới bằng `lazy()`), và không vi phạm bất biến sổ cái.
> 
> ---
> 
> ## Hạng mục 1 — Quản lý Sửa chữa TSCĐ gắn chặt Sổ cái & 3 hướng xử lý sau sửa chữa
> 
> ### 1.1. Chi phí sửa chữa thực tế khớp Sổ kho & Sổ cái (thay cho số gõ tay rời rạc)
> - **Vấn đề hiện tại:** Trong `AssetMaintenance.cs` và `AssetRepairService.cs`:
>   - `ActualMaterialCost` đang tính bằng `QtyIssued * UnitPrice` (đơn giá nhập tay lúc lập dự toán nháp) và cộng cả khi phiếu xuất kho còn Nháp hoặc chưa tính giá xuất kho cuối kỳ.
>   - `ActualLaborCost` chỉ là con số gõ tay khi bấm nghiệm thu, không nối với Hóa đơn mua dịch vụ, Phiếu chi hay Chứng từ kế toán nên chi phí sửa chữa trên thẻ TSCĐ lệch với Sổ cái.
> - **Yêu cầu nâng cấp:**
>   1. **Chi phí vật tư xuất kho thực tế:** Khi `AssetRepairMaterial.StockDocumentId` trỏ tới phiếu xuất kho đã ghi sổ, đọc giá trị xuất kho thực tế từ `StockValuation` + `StockValueAdjustment` của các dòng phiếu xuất đó (nếu phiếu xuất còn Nháp hoặc kho bình quân cuối tháng chưa chạy tính giá thì hiển thị rõ trạng thái *"Tạm tính / Chờ tính giá xuất kho"*; nếu phiếu xuất đã bị đảo/hủy thì không tính vào chi phí thực tế và cho phép xuất lại).
>   2. **Liên kết chứng từ chi phí sửa chữa thuê ngoài / nhân công (`AssetRepairCostSource`):** Cho phép gắn 1 hoặc nhiều dòng bút toán Nợ đã ghi sổ (`JournalLineId` + `Amount` phân bổ cho phiếu sửa chữa `SCTS`, từ Hóa đơn mua dịch vụ / Phiếu chi / Chứng từ tổng hợp — kiểm tra cùng công ty, không gán vượt số tiền của dòng bút toán, tự bỏ hiệu lực nếu chứng từ gốc bị đảo, tương tự cơ chế `AssetCostSource`). Giữ hỗ trợ tương thích ngược cho các phiếu cũ đã đóng trước đợt nâng cấp.
>   3. **Đối chiếu liên phân hệ:** Thêm mục kiểm tra hoặc cảnh báo rõ khi phiếu sửa chữa `Closed` có chi phí nhưng chứng từ xuất kho / hóa đơn gắn kèm chưa ghi sổ hoặc đã bị đảo.
> 
> ### 1.2. Hỗ trợ đủ 3 bản chất kế toán sau khi nghiệm thu sửa chữa TSCĐ
> Khi hoàn tất / đóng phiếu sửa chữa `SCTS`, phân biệt rõ 3 hướng xử lý kế toán:
> 1. **Sửa chữa, bảo dưỡng thường xuyên (`Expense`):** Chi phí ghi nhận thẳng vào chi phí sản xuất kinh doanh trong kỳ (`627 / 641 / 642`) như hiện hành.
> 2. **Sửa chữa lớn / Đại tu phân bổ nhiều kỳ (`Prepaid242`):** Bổ sung trường liên kết `ParentAssetId` (tùy chọn) trên `LongTermAsset` (cho thẻ `AllocationKind.Prepaid` — TK 242) và liên kết với phiếu `SCTS`, để từ một đợt đại tu tập hợp chi phí (`2413 → 242`) lập hoặc gắn thẳng thẻ phân bổ `242` vào đúng TSCĐ gốc. Trên hồ sơ TSCĐ gốc phải thấy cả chi phí đại tu đã/đang phân bổ qua các thẻ `242` con này.
> 3. **Nâng cấp, cải tạo ghi tăng Nguyên giá TSCĐ (`Capitalize` / `AssetImprovement`):**
>    - Cho phép ghi nhận nghiệp vụ **Nâng cấp / Cải tạo làm tăng nguyên giá TSCĐ đang sử dụng** từ dòng bút toán Nợ TK nguyên giá (`211/213`, kết chuyển từ `2413` hoặc mua thẳng `331`) đã ghi sổ (khác với *Đánh giá lại `04-TSCĐ`* đi qua `412/711/811`).
>    - Lưu bản ghi bất biến (khóa sửa/xóa ở cả `LedgerImmutabilityInterceptor` và trigger SQLite + PostgreSQL, khớp `ImmutabilityParityTests`), cập nhật nguyên giá tăng thêm + thời gian sử dụng (hoặc sản lượng / ngày kết thúc) còn lại kể từ kỳ áp dụng, nối vào cùng cơ chế chia đoạn lịch `Stage(...)` đã có ở `Phase53AssetRevaluation`.
>    - Chặn đảo chứng từ nguồn nguyên giá nâng cấp khi bản ghi nâng cấp còn hiệu lực (cho phép hủy đợt nâng cấp khi chưa chạy khấu hao các kỳ sau). Đảm bảo `AssetService.ReconcileAsync`, `BookAsync(asOf)`, Thẻ `S23`, Sổ `S21/S22` và màn `Đối chiếu dữ liệu` khớp tuyệt đối 100% với Sổ cái tại mọi ngày `asOf`.
> 
> ---
> 
> ## Hạng mục 2 — Quản lý Bảo hiểm, Bảo hành & Kiểm định/Đăng kiểm TSCĐ
> 
> 1. **Bảo hành của nhà cung cấp (`Warranty`):**
>    - Bổ sung trên thẻ TSCĐ: hạn bảo hành (`WarrantyUntil`), đơn vị/nhà cung cấp bảo hành (`WarrantyProvider`), điều kiện/ghi chú bảo hành.
>    - Khi lập Yêu cầu sửa chữa (`YCSC`) hoặc Phiếu thi công (`SCTS`) có ngày báo hỏng `<= WarrantyUntil`, trả cảnh báo rõ trên cả API xem trước và giao diện: *"Tài sản còn trong hạn bảo hành đến ngày … — kiểm tra yêu cầu hãng bảo hành trước khi duyệt chi phí"*.
> 2. **Hợp đồng / Đơn bảo hiểm TSCĐ (`AssetInsurancePolicy` + liên kết nhiều-nhiều tới các `LongTermAsset`):**
>    - Quản lý: số đơn/hợp đồng bảo hiểm, doanh nghiệp bảo hiểm (`PartnerId` hoặc tên), loại hình bảo hiểm (cháy nổ bắt buộc, vật chất xe, thiết bị máy móc…), ngày hiệu lực `FromDate` – `ToDate`, số tiền bảo hiểm (mức trách nhiệm), tổng phí bảo hiểm, liên kết tùy chọn tới thẻ phân bổ chi phí trả trước `242` (`PrepaidAssetId`) và chứng từ/hóa đơn gốc, trạng thái hoạt động.
>    - Cho phép gắn phiếu sửa chữa sự cố (`AssetRepair`) với đơn bảo hiểm đang hiệu lực kèm trạng thái/số tiền yêu cầu bồi thường và chứng từ thu/ghi nhận bồi thường (`711`) nếu có.
> 3. **Kiểm định kỹ thuật / Đăng kiểm bắt buộc (`AssetInspectionCert` hoặc gộp chung mô hình Hạn pháp lý định kỳ của TSCĐ):**
>    - Theo dõi hạn đăng kiểm xe cơ giới, kiểm định an toàn nồi hơi / thiết bị áp lực / cầu cân / PCCC: loại giấy phép/kiểm định, số chứng nhận, đơn vị cấp, ngày cấp, ngày hết hạn.
> 4. **Cảnh báo sắp hết hạn & quá hạn:**
>    - Cảnh báo trước hạn (mặc định 30 ngày) và quá hạn cho Bảo hiểm & Kiểm định/Đăng kiểm trên màn TSCĐ và đưa vào danh sách nhắc việc ở Trang chủ / Tổng quan (`HomeService`).
> 
> ---
> 
> ## Hạng mục 3 — Sửa lỗi Tạm dừng Khấu hao & Theo dõi trần Khấu hao Thuế TNDN
> 
> 1. **Sửa lỗi `SuspendedOn` hiện chỉ in trên Thẻ S23 nhưng vẫn trích khấu hao 100%:**
>    - Hiện tại `LongTermAsset.SuspendedOn` không được `AssetService.PlanRunAsync` xét tới nên tài sản đánh dấu tạm dừng vẫn bị trích khấu hao đủ.
>    - Nâng cấp thành lịch sử các đợt **Tạm dừng / Đưa vào hoạt động lại** (`AssetSuspension`: `AssetId`, `FromDate`, `ResumedDate?`, `PauseDepreciation: bool`, `DocumentNo`, `Reason`):
>      - `PauseDepreciation = false` (tạm dừng sửa chữa/bảo dưỡng trong kế hoạch vẫn trích KH theo Thông tư 45): ghi nhận lịch sử trên Thẻ S23 và Nhật ký tài sản, mức trích khấu hao không đổi.
>      - `PauseDepreciation = true` (tạm dừng hoạt động thuộc diện ngừng trích KH): `DepreciationCalculator` và `AssetService.PlanRunAsync` tự động ngừng trích khấu hao trong các ngày/kỳ tạm dừng (và kéo dài tương ứng lịch khấu hao đối với đường thẳng / số dư giảm dần), hiển thị rõ lý do *"Đang tạm dừng ngừng trích khấu hao từ …"* trên bảng `DepreciationPreview`.
>      - Chặn thêm/sửa mốc tạm dừng lùi vào các kỳ đã chạy khấu hao (`DepreciationRuns`) nếu chưa hủy kỳ khấu hao đó.
> 2. **Theo dõi chênh lệch Khấu hao Kế toán vs Khấu hao được trừ Thuế TNDN:**
>    - Bổ sung trường tùy chọn `TaxOriginalCostCap` (ví dụ trần 1,6 tỷ đồng đối với ô tô chở người từ 9 chỗ ngồi trở xuống không kinh doanh vận tải) và/hoặc `TaxUsefulLifeMonths` trên thẻ TSCĐ.
>    - Lập bảng/báo cáo đối chiếu Khấu hao theo kỳ/năm tài chính chỉ rõ: *Khấu hao kế toán đã trích*, *Khấu hao tính thuế TNDN hợp lệ*, và *Phần chênh lệch chi phí khấu hao không được trừ* để kế toán đối chiếu hoặc lấy số sang chỉ tiêu điều chỉnh tăng `[B4]` của hồ sơ quyết toán Thuế TNDN `03/TNDN`.
> 
> ---
> 
> ## Hạng mục 4 — Khép kín luồng Khấu hao → Phân bổ Chi phí sản xuất chung (`627`) → Tính giá thành
> 
> 1. **Chốt chặn quên chạy Khấu hao trước khi Tính giá thành (`ProductionCostService`):**
>    - Trong `ProductionCostService.ComputeAsync` và `RunAsync`: kiểm tra xem trong công ty có thẻ TSCĐ/CCDC nào đang `Active` (chưa phân bổ hết, không đang ngừng trích KH, và thuộc kỳ phải ghi sổ theo `IsBookingPeriod`) mà tài khoản chi phí của thẻ (hoặc dòng `AssetExpenseSplit` hiệu lực trong kỳ) nằm trong tập `ClosingService.ProductionAccountsAsync` (`154*`, `627*`...), nhưng kỳ đó **chưa có `DepreciationRun` đang `Active`** hay không.
>    - Nếu chưa chạy khấu hao kỳ đó: hiện cảnh báo đỏ ở `PreviewAsync` và **chặn không cho ghi sổ `RunAsync` với mã lỗi rõ ràng** (*"Chưa chạy khấu hao TSCĐ / phân bổ CCDC kỳ MM/YYYY cho các tài sản sản xuất… Hãy chạy khấu hao trước khi tính giá thành"*).
>    - Đồng thời ở `SuggestedFixedOverheadAsync`: nếu có thẻ TSCĐ định khoản khấu hao thẳng vào `WipAccountId` (`154x`) mà không đi vòng qua tài khoản trung gian `627`, xét cộng đúng phần khấu hao cố định đó vào gợi ý chi phí sản xuất chung cố định khi tính công suất dưới mức bình thường.
> 
> 2. **Phân bổ Chi phí sản xuất chung (`627`, gồm khấu hao máy móc/nhà xưởng dùng chung `6274`) cho NHIỀU Đối tượng tính giá thành (`1541, 1542...`):**
>    - **Vấn đề hiện tại:** Mỗi `CostObject` có một `WipAccountId` (`154x`) riêng, nhưng `ClosingStep` chỉ kết chuyển được 100% một nhóm tài khoản nguồn (`627*`) vào **đúng 1** tài khoản đích duy nhất. Khi nhà máy có ≥ 2 sản phẩm cùng dùng chung máy móc/nhà xưởng hạch toán trên `6274`, không thể chia động `627` cho nhiều `154x` theo kết quả sản xuất từng kỳ.
>    - **Yêu cầu nâng cấp:**
>      - Bổ sung cơ chế **Phân bổ chi phí sản xuất chung (`627*`) cho nhiều Đối tượng tính giá thành (`CostObject` / `154x`)** trước bước tính giá thành, hỗ trợ chọn tiêu thức phân bổ cho kỳ:
>        1. Theo **sản lượng thành phẩm nhập kho** trong kỳ của từng đối tượng;
>        2. Theo **chi phí nguyên vật liệu trực tiếp (`621`)** của từng đối tượng trong kỳ;
>        3. Theo **chi phí nhân công trực tiếp (`622`)** của từng đối tượng trong kỳ;
>        4. Theo **tỷ lệ % / hệ số nhân công – giờ máy** do kế toán nhập cho kỳ đó.
>      - Dùng thuật toán chia phần dư lớn nhất (`LargestRemainder`) để tổng phân bổ sang các `154x` bằng **chính xác 100% số dư các tài khoản `627x`** không lệch 1 đồng; có bảng **Xem trước phân bổ** + `Fingerprint`, sinh chứng từ kết chuyển chi phí sản xuất (`HAK.CLOSING.COST`), và khóa không cho đảo bút toán phân bổ này khi bất kỳ `ProductionCostRun` nào của kỳ đó còn hiệu lực.
> 
> ---
> 
> ## Hạng mục 5 — Giao diện 360° TSCĐ & Bộ lọc quản trị (`web/src/`)
> 
> 1. **Tổng hợp 360° ngay trên Danh sách TSCĐ & Hồ sơ thẻ (`Assets.tsx`, `AssetJournal.tsx`):**
>    - Hiển thị trực tiếp các chỉ tiêu quản trị quan trọng của từng TSCĐ: *Bộ phận đang giữ*, *Số lần sửa chữa*, *Tổng chi phí sửa chữa thực tế (khớp Sổ cái + đại tu 242)*, *Tỷ lệ % chi phí sửa / Nguyên giá*, và *Trạng thái Bảo hiểm / Bảo hành / Kiểm định* (`Còn hạn` / `Sắp hết hạn` / `Quá hạn` / `Chưa mua`).
>    - Bổ sung bộ lọc nhanh (`chips` trên `SmartFilter`): *"Chưa mua bảo hiểm"*, *"Bảo hiểm / Kiểm định sắp hết hạn"*, *"Đang sửa chữa"*, *"Đang tạm dừng"*, *"Chi phí sửa cao"*.
> 2. **Tổ chức gói giao diện & Tìm kiếm nhanh (`Ctrl+K`):**
>    - Tách các hộp thoại/màn mới (Bảo hiểm & Kiểm định, Nâng cấp TSCĐ, Phân bổ 627 đa sản phẩm) bằng `lazy()` để mọi chunk build ra đều `< 500 kB`.
>    - Khai báo đầy đủ mục mới trong `web/src/searchcatalog.ts` và cập nhật `globalsearch.test.ts`.
> 
> ---
> 
> ## Kiểm thử & Hồ sơ nghiệm thu bắt buộc
> 1. **Unit & Integration Tests (chạy xanh 100% trên CẢ SQLite VÀ PostgreSQL `HAK_TEST_PG`):**
>    - Chi phí sửa chữa lấy đúng giá vốn phiếu xuất kho sau khi tính giá FIFO/Bình quân + dòng hóa đơn dịch vụ gắn kèm; đảo phiếu xuất/hóa đơn thì số chi phí sửa tự cập nhật đúng.
>    - Đại tu gắn thẻ `242` con (`ParentAssetId`) và Nâng cấp tăng nguyên giá (`211`): tính đúng khấu hao đoạn sau, khớp `AssetService.ReconcileAsync`, `ReconciliationCenterService`, `ImmutabilityParityTests` và `DatabaseMove` (SQLite ↔ PostgreSQL).
>    - Tạm dừng TSCĐ có `PauseDepreciation = true` vs `false`; cảnh báo sửa chữa máy còn hạn bảo hành; cảnh báo bảo hiểm/kiểm định sắp hết hạn; tính đúng phần khấu hao vượt trần thuế TNDN (ví dụ xe > 1,6 tỷ).
>    - Chặn tính giá thành khi quên chạy khấu hao kỳ đó; phân bổ `6274` cho ≥ 2 sản phẩm theo sản lượng / NVL không lệch 1 đồng và tính ra đúng giá thành đơn vị từng sản phẩm.
> 2. **Frontend & E2E:**
>    - `npm --prefix web test`, `npm --prefix web run lint` (0 lỗi), `npm --prefix web run build` (mọi chunk `< 500 kB`).
>    - Bổ sung ca kiểm thử Playwright E2E xuyên luồng: *Mua TSCĐ → Mua bảo hiểm gắn thẻ 242 → Hỏng hóc lập SCTS xuất vật tư + gắn hóa đơn sửa chữa → Xem hồ sơ TSCĐ hiện đúng số lần sửa, chi phí sửa khớp sổ & trạng thái bảo hiểm → Chạy khấu hao → Phân bổ 627 cho 2 sản phẩm → Tính giá thành*.
> 3. Ghi báo cáo kiểm chứng trung thực vào `docs/audit/2026-12-27-asset-lifecycle-insurance-costing.md`, cập nhật `CLAUDE.md` và `STATUS.md` (`AWAITING_REAL_DATA_VALIDATION`), mở PR lên `main` và theo dõi đến khi toàn bộ CI trên GitHub xanh 100%.
