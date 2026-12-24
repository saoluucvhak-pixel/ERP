# Báo cáo kiểm thử — sửa và nâng cấp theo prompt tổng thể (22/12/2026)

Trạng thái chung: `AWAITING_REAL_DATA_VALIDATION`. Mọi kiểm thử dùng dữ liệu giả, bộ giả lập hóa đơn điện tử, không dùng ngân hàng thật. Không có migration, không đổi chính sách kế toán, công thức, quyền, sổ bất biến hay khóa kỳ. Bản đồ dữ liệu: `data-flow.md`.

Từ dùng ở cột trạng thái: **Đã sửa** (có ca kiểm thử đỏ trên mã cũ, xanh trên mã mới), **Đã có kiểm soát** (đọc mã và có ca kiểm thử chứng minh, giữ nguyên), **Chưa tái hiện**, **Bị chặn**, **Chờ kế toán xác nhận**.

## Tóm tắt cho kế toán

Năm thay đổi giảm nhập lại nhiều nhất (đếm số ô phải gõ hoặc chọn lại cho chứng từ một dòng, cách đếm ở `data-flow.md`):

1. Đơn hàng → phiếu kho: nút **Lập phiếu nhập / Lập phiếu xuất** ở dòng đơn đã xác nhận. 6 ô (phiếu nhập 7 ô) còn 0.
2. Phiếu kho → hóa đơn: nút **Lập hóa đơn** ở dòng phiếu kho đã ghi sổ. 4 ô còn 0, và nay lập được **một phần**: phiếu 100, lập 40 thì lần sau hiện 60.
3. Hợp đồng → đơn hàng: nút **Lập đơn hàng** ở hồ sơ hợp đồng, rồi **Lấy các dòng cam kết còn lại**. 4 ô còn 0.
4. Công nợ → phiếu thu/chi: tích khoản nợ rồi bấm **Lập phiếu thu** hoặc **Lập phiếu chi**. 4 ô còn 0; tích nhiều khoản thì ra một phiếu gộp.
5. Công nợ ngoại tệ → thu/chi ngoại tệ: tích khoản rồi bấm **Thu / chi ngoại tệ**. 3 ô còn 0.

Các nút khác: **Lập thẻ** ở đề nghị mua tài sản đã duyệt; **Mở <số chứng từ>** ngay trong thông báo sau khi lập; **Gửi lại n ảnh** khi báo sự cố mà ảnh lỗi; **Chạy lại tự khớp** khi sao kê đã nhập nhưng bước khớp lỗi. Các nút này chỉ mở form đã điền sẵn; người dùng vẫn phải lưu, người khác vẫn phải duyệt.

Điều dễ thấy khi dùng: đổi kỳ, tài khoản, đối tượng, tệp hoặc tỷ giá thì bảng cũ biến mất và phải bấm Xem lại. Đây là chủ ý, để không xuất hoặc ghép nhầm số của điều kiện trước.

## Ma trận mã việc

SQLite và PostgreSQL: ✓ = ca backend liên quan đạt trong lần chạy toàn bộ của đợt này. "—" = chỉ thuộc giao diện, kiểm bằng E2E (API chạy SQLite).

| Mã | Trạng thái | Tệp / hàm | Trường kế thừa | Bước còn nhập | Test | SQLite | PostgreSQL | Tồn đọng |
|---|---|---|---|---|---|---|---|---|
| P0-01 | Đã sửa | `ReportEngine.tsx`, `ReportService.SnapshotAsync` | — | Lý do chốt | freshness P0-01; `Snapshot_IsRefused_WhenTheLedgerChanged…` | ✓ | ✓ | |
| P0-02 | Đã sửa | `ImportData.tsx` | — | Chọn tệp | freshness P0-02 | — | — | |
| P0-03 | Đã sửa | `Reports.tsx` | — | Chọn cặp ghép | freshness P0-03 | — | — | |
| P0-04 | Đã sửa | `Banking.tsx` | — | Tệp sao kê | freshness P0-04 | — | — | |
| P0-05 | Đã sửa | `Fx.tsx`, `FxPaymentService` | — | Tỷ giá | freshness P0-05; `SupplierPayment_FromForeignCash…` | ✓ | ✓ | |
| P0-06 | Đã sửa | `Vat.tsx`, `SpecialJournals.tsx` và các màn cùng kiểu (`fresh.ts`) | — | — | freshness P0-06; `fresh.test.ts` | — | — | |
| P0-07 | Đã sửa | `PaymentDiscount.tsx`, `Payroll.tsx`, `Banking.tsx` | — | Chọn lại dòng hợp lệ | freshness P0-07 | — | — | |
| P1-01 | Đã sửa | `OrderFlow`, `ProductionOrders`, `Dashboard`, `Periods`, `opentarget.ts` | ID hồ sơ | — | chain, lists: P1-01 | ✓ | ✓ | |
| P1-02 | Đã sửa | `UpdateAccountFullAsync`, `CreateItemAsync` | — | — | `MultiStepWrites_AreAtomic…` | ✓ | ✓ | |
| P1-03 | Đã sửa | `done.ts` và các màn lập chứng từ | ID chứng từ vừa tạo | — | lists P1-03 (2 ca) | — | — | |
| P1-04 | Đã sửa | `Trade.tsx`, `mergeById.ts` | Trạng thái điều chỉnh | — | lists P1-04; `mergeById.test.ts` | — | — | |
| P1-05 | Đã sửa | `App.tsx`, `CashDocs.tsx` | Khoản nợ, số còn lại | TK tiền | handoff P1-05 (2 ca) | — | — | |
| Mục 2 | Đã sửa | `InvoiceService.SourcesAsync`, `BusinessDocumentService.OpenItemsAsync` | Xem `data-flow.md` | Số hóa đơn | handoff Mục 2 (2 ca); `InvoiceSources_*`; `OpenItemsForDocument…` | ✓ | ✓ | |
| Mục 3 | Đã sửa | `navIntents.ts`, `orderLines.ts`, `stockLines.ts`, `DeliverableAsync` | Xem `data-flow.md` | Kho, ngày, lượng thực | chain (3 ca); `Deliverable_MatchesTheLimit…` | ✓ | ✓ | |
| Mục 4: sao kê | Đã sửa | `Banking.tsx` | ID sao kê | — | lists Mục 4 | — | — | |
| Mục 4: gửi lặp | Đã có kiểm soát | `IdempotencyMiddleware`, `api.ts` | — | — | `IdempotencyReplayAuthTests`; E2E retry | ✓ | ✓ | |
| Mục 4: truy vấn | Đã sửa | `UninvoicedAsync` | — | — | `Uninvoiced_UsesAConstantNumberOfQueries…` | ✓ | ✓ | |
| Mục 5 | Đã có kiểm soát | `AccountingEngine`, `OrderService`, `InvoiceService`, `SettlementService` | — | — | Bộ test sẵn có; không gỡ chặn nào | ✓ | ✓ | |
| 6.1 | Đã sửa | `Overview.tsx`; kế hoạch tiền giữ nguyên | Chiều công nợ | — | groups 6.1; `Acceptance32_CashPlan…` | ✓ | ✓ | |
| 6.2 | Đã sửa | `OrderFlowService.DocumentsAsync` | — | — | `Acceptance32_OrderWithThreeDeliveries…` | ✓ | ✓ | |
| 6.3 lịch vay | Đã sửa | `Loans.tsx` | — | Xác nhận khi sinh lại | groups 6.3 | — | — | |
| 6.3 ngoại tệ | Đã sửa | `Reports.tsx`, `Fx.tsx` | Khoản nguyên tệ | TK tiền, tỷ giá | groups 6.3; `ForeignReceivable_TwoPartials…` | ✓ | ✓ | |
| 6.3 tạm ứng, quỹ, vốn | Đã có kiểm soát | `AdvanceService`, `CashCountService`, `EquityService` | — | — | Thêm 2 ca, mở rộng 1 ca | ✓ | ✓ | |
| 6.4 | Đã sửa | `ReorderService`, `Procurement.tsx` | Đơn đang mở, lượng chưa nhận | NCC, giá | groups 6.4; `Supplier_Approval…` | ✓ | ✓ | Hóa đơn mua ngoại tệ chưa vào hàng chờ thanh toán |
| 6.5 | Đã có kiểm soát | `ServiceAcceptanceService`, hợp đồng, chiết khấu | — | — | `Acceptance32_Service100…`, bộ test sẵn có | ✓ | ✓ | |
| 6.6 | Đã sửa | `StockService.DocumentValuesAsync`, `Inventory.tsx` | Giá trị xuất theo sổ kho | — | groups 6.6; `MonthlyAverage_*` | ✓ | ✓ | |
| 6.7 | Đã sửa | `ProductionOrders.tsx` | Đối tượng giá thành khi chỉ có một | Chọn khi có nhiều | groups 6.7 | ✓ | ✓ | |
| 6.8 thẻ | Đã sửa | `AssetCycleService.CreateAssetAsync` | Tên, loại | Mã, TK, nguồn nguyên giá | groups 6.8; `AssetCard_FromApprovedRequest…` | ✓ | ✓ | |
| 6.8 ảnh | Đã sửa | `MobileMaintenance.tsx` | Phiếu đã lập | — | groups 6.8 | — | — | |
| 6.9 | Đã có kiểm soát | `PayrollService`, `PayrollPaymentService` | — | — | `PayrollQueue…`, `SameVersionAfterReversal…` | ✓ | ✓ | |
| 6.10 | Đã sửa | `Vat.tsx`, `VatEndpoints` | Nguyên văn tệp | — | groups 6.10 | — | — | |
| 6.11, 6.12 | Đã có kiểm soát | `SpecialJournals`, `PeriodCloseChecklistService`, `ReportService` | — | — | Bộ test sẵn có | ✓ | ✓ | |
| 6.13 | Đã sửa | `OpeningVouchersAsync`, `ImportData.tsx` | Số OPB, ngày, phần còn gán | Tệp thẻ | groups 6.13; `ImportTests` | ✓ | ✓ | |
| 6.14 | Đã sửa | `App.tsx` | — | Xác nhận bỏ nội dung | groups 6.14 | — | — | Cảnh báo tên gần trùng: đã làm 24/12/2026 |
| Mục 8 | Đạt | — | — | — | `Acceptance32_FullCycleAcrossPeriods…` | ✓ | ✓ | |

### Lỗi do kịch bản nghiệm thu tìm ra thêm

- Hồ sơ đơn hàng lặp lại phiếu thu gộp, mỗi hóa đơn một dòng. Nay một phiếu một dòng, số tiền là tổng phần đã phân bổ.
- Nhập hóa đơn điện tử thiếu phần chi tiết thuế suất (lược đồ cho phép thiếu) hoặc sai định dạng thì máy chủ báo "Lỗi hệ thống". Nay thiếu chi tiết vẫn nhập được; sai định dạng thì nêu chỗ sai và không nhập gì.
- "Phải thu" ở Tổng quan mở nhầm công nợ phải trả.

### Kịch bản xuyên kỳ, hai công ty trùng mã

`Acceptance32_FullCycleAcrossPeriods_ForTwoCompaniesWithTheSameCodes`: số dư đầu → mua 100 tấn → sản xuất 50 MT, xuất hai đợt và hủy một phiếu → bán 40 MT → thu, lệnh chi → sao kê tự khớp → khấu trừ GTGT → kết chuyển → khóa ba kỳ → báo cáo. Hai công ty dùng cùng mã tài khoản, đối tượng, vật tư và số hóa đơn, khác quy mô 1 và 3. Người lập, người duyệt, người xem là ba tài khoản riêng.
Khớp số tính tay: tồn kho, tiền, công nợ, thuế, lãi. Tổng Nợ = Có; tồn đầu + nhập − xuất = tồn cuối từng tháng; chi tiết = sổ cái; bảng kê thuế = sổ; ghi vào kỳ đã khóa bị từ chối; dùng tài khoản công ty kia bị từ chối.

## Số truy vấn đo được

`UninvoicedAsync`, số câu lệnh SQL với 1 / 100 / 1.001 dòng phiếu kho:

| | Trước | Sau |
|---|---|---|
| SQLite | 3 / 201 / 2.003 | 4 / 4 / 4 |
| PostgreSQL | chưa đo bản cũ | 4 / 4 / 4 |

## Lệnh đã chạy

| Lệnh | Kết quả |
|---|---|
| `dotnet test` toàn bộ, SQLite (chia 3 phần chạy song song) | 643/643: 126 domain + 517 tích hợp. Chạy trước khi thêm lượng "đã đặt chưa nhận" (`ReorderService`); sau đó chạy lại 11 ca API và danh mục cần đặt: đạt |
| `dotnet test tests/Hak.Integration.Tests`, PostgreSQL 16 | 517/517 trên mã máy chủ cuối cùng. Lần đầu 515 đạt, 2 ca (`EveryWebApiCall…`, `ExampleFiles_MatchSchema`) hỏng vì chạy từ thư mục tạm nên không tìm thấy tệp của repo; chạy lại đúng thư mục: đạt |
| `npm --prefix web test` | 113/113 |
| `npm --prefix web run build` | Đạt |
| Lint (`oxlint`) | 0 lỗi, 37 cảnh báo; bản trước đợt này 36, thêm 1 ở `Orders.tsx` |
| `npm --prefix web run e2e`, sáu tệp chung một CSDL | 52/52: ui 20, freshness 7, handoff 5, chain 4, lists 5, groups 11. Lần đầu trên GitHub hỏng 1 ca kiểm kê cũ vì dùng chung vật tư với ca mới; ca đó nay có vật tư riêng |
| E2E mới chạy trên mã cũ (`e8bd09f`) | freshness 7, handoff 4 ca đầu, chain, lists và groups 11/11 đều đỏ đúng lỗi cần bắt; ca handoff thứ 5 đỏ trên bản ngay trước khi sửa |

Trong lúc chạy E2E khi máy đang tải nặng, ca "phiếu 100, lập 40" hỏng một lần: ngay sau khi lưu, danh sách nguồn chưa tải lại nên vẫn chọn được số cũ (60 thay vì 35). Đây là lỗi thật, máy chủ vẫn chặn vượt; nay ô chọn nguồn khóa tới khi tải lại xong và có ca kiểm thử riêng.

## Chưa xác minh và rủi ro còn lại

- Chưa đối chiếu dữ liệu thật; chưa thử trên máy của kế toán; chưa nối ngân hàng hay nhà cung cấp hóa đơn điện tử thật.
- E2E chỉ chạy với SQLite trên Chromium.
- "Hai máy cùng lúc" kiểm bằng hai phiên trong test và phiên bản dòng, chưa đo tải trên mạng LAN.
- Hóa đơn mua ngoại tệ chưa nằm trong hàng chờ thanh toán và kế hoạch tiền (có từ trước); trả qua màn Ngoại tệ.
- Danh mục cần đặt chỉ hiện lượng đã đặt chưa nhận, không tự trừ đề xuất.
- Hợp đồng ghi thuế suất 0 không phân biệt được "0%" với "chưa khai", nên ô thuế để trống cho người lập quyết định.
- Quay lại bản cũ: không có migration nên chỉ cần cài lại bản trước; dữ liệu không phải chuyển đổi.
