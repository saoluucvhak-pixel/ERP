## ERP-28: TSCĐ, CCDC, chi phí trả trước (migration Phase81) — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION` — chị giao nâng cấp theo đề bài ERP-28. Thông tin thẻ lưu phiên bản theo ngày hiệu lực; chi phí khấu hao tách theo trung tâm và từng thẻ; đối chiếu có chi tiết thẻ, bút toán chưa gắn thẻ, cầu nối đầu kỳ đến cuối kỳ; khấu hao tháng ghi giảm vào số gợi ý định phí; bảo hiểm, kiểm định xét ngày bắt đầu. **Đổi hành vi:** sửa thông tin thẻ đã ghi tăng cần quyền duyệt và lý do.

Chi tiết, phần chưa làm: `docs/audit/2027-01-01-erp28-asset-history-reconcile-insurance.md`.

## ERP 27 nhóm 3: cảnh báo và bảng giải trình tỷ giá — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION`. Hướng dẫn hủy rồi chạy lại khi thêm loại tiền hoặc đổi tỷ giá; bảng giải trình thêm phần giữ nguyên, phần được đánh giá, lũy kế, chiết khấu, làm tròn; danh sách chỉ đọc các dấu hiệu sai trong dữ liệu cũ. Không migration, không bút toán tự động.

Chi tiết: `docs/audit/2027-01-01-erp27-3-canh-bao-bao-cao.md`.

## ERP 27 nhóm 1: phần nợ đã dự phòng giữ đúng giá trị khi đánh giá lại ngoại tệ — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION`. Phần giữ nguyên tự mang sang mọi lần đánh giá sau với đúng giá trị ghi sổ gốc; thu một phần thì mặc định trừ theo tỷ lệ, kế toán đổi được; hồ sơ cũ thiếu cơ sở thì phải xác minh trước khi ghi. Không migration, không sửa bút toán cũ.

Chi tiết: `docs/audit/2027-01-01-erp27-1-phan-giu-nguyen.md`.

## Tạm ứng: chi vượt sang 3388, trừ lương bắt buộc chọn khoản lương — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chị chốt ngày 30/12/2026 (giữ điểm 1, 4; đổi điểm 2, 3 của báo cáo tạm ứng). Chi vượt ghi Có TK vai trò mới `ADVANCE_EXCESS_PAYABLE` (3388), chi bổ sung Nợ 3388 (định khoản `CP-ADVX`, `BP-ADVX`); trừ lương phải chọn khoản lương phải trả. Không migration, không quyền mới; chứng từ cũ giữ nguyên. Công ty đang dùng phải khai vai trò rồi bấm "Khai định khoản" một lần.

Chi tiết: `docs/audit/2026-12-27-advances-settlement-upgrade.md`, mục "Chị chốt 30/12/2026".

## ERP 27 nhóm 2: kiểm soát tài khoản tiền khi thu, chi ngoại tệ — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION`. Máy chủ từ chối tài khoản không phải tiền, ngừng dùng hoặc tổng hợp từ lúc xem trước đến lúc ghi sổ, kể cả nháp cũ; sửa lỗi chặn nhầm khi chiết khấu và lỗ tỷ giá dùng chung tài khoản. Không migration.

Chi tiết: `docs/audit/2027-01-01-erp27-2-thanh-toan-ngoai-te.md`.

## Gắn bộ phận cho lương, xuất kho, giá vốn (migration Phase78) — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh duyệt quy tắc 1 ngày 30/12/2026. Hồ sơ lương có bộ phận theo ngày hiệu lực; kho có bộ phận mặc định của phiếu xuất; lệnh sản xuất, phiếu sửa chữa, dòng phiếu kho chọn được bộ phận; giá vốn hàng bán chuyển sang bộ phận của dòng hóa đơn bán. Chỉ chứng từ mới.

Chi tiết: `docs/audit/2026-12-30-cost-center-defaults.md`.

## Chi phí trực tiếp theo hợp đồng bán (migration Phase77) — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh duyệt phương án A ngày 30/12/2026. Ô "Hợp đồng bán" trên dòng chứng từ chi phí và dòng hóa đơn mua dịch vụ (hàng qua kho không gắn); Lãi lỗ theo hợp đồng trừ chi phí trực tiếp trước khi chia chi phí chung. Chỉ chứng từ mới, không đổi định khoản.

Chi tiết: `docs/audit/2026-12-30-contract-direct-cost.md`.

## N2, N3 của đợt rà soát 27/12 — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh duyệt N2 ngày 30/12/2026. Chọn nguyên giá tài sản không nhận chứng từ đảo (máy chủ cũng từ chối); năm danh sách chạm 5.000 dòng thì báo; danh sách chỉ nạp đơn, đối tượng, kho, vật tư cần dùng; thứ tự có khóa phụ. Không migration, không đổi hạch toán.

Chi tiết: `docs/audit/2026-12-30-review-n2-n3.md`.

## Bảng tồn đọng khi thanh lý hợp đồng (mục 41 khảo sát) — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh giao ngày 30/12/2026. Thanh lý hiện các việc dở (đơn mở, phiếu kho nháp, chưa nhận / giao, chưa lập hóa đơn, hóa đơn còn nợ, mốc chưa thanh toán); còn việc dở thì cần quyền duyệt chứng từ và lý do, ghi nhật ký. Không đóng đơn, không xóa công nợ, không migration, không quyền mới.

Chi tiết: `docs/audit/2026-12-30-contract-close-41.md`.

## Chi phí mua sau khi vật tư đã xuất ghi theo nơi nhận hàng — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh duyệt phương án B ngày 30/12/2026, thay quyết định 15/10/2026 cho phần đã xuất vào sản xuất, sửa chữa. Chênh giá hóa đơn mua, hóa đơn điều chỉnh, chiết khấu thương mại mua của phần đã xuất: lệnh còn chạy vào dở dang của lệnh, sửa chữa vào chi phí phiếu, hàng đã bán vào giá vốn; lệnh đã chốt thì giá vốn và chặn đảo chứng từ nguồn. Không migration, chỉ chứng từ mới.

Chi tiết: `docs/audit/2026-12-30-issued-cost-destination.md`.

## Tỷ lệ thực hiện hợp đồng theo từng dòng (mục 40 khảo sát) — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh giao ngày 30/12/2026. Hợp đồng khung số lượng có dòng khác đơn vị không cộng chung tỷ lệ; mỗi dòng hiện phần nháp, đã xác nhận, đã nhận / giao, đã lập hóa đơn; cảnh báo hạn mức theo dòng dùng nhiều nhất. Không migration, không đổi hạch toán, không đổi cách kiểm hạn mức.

Chi tiết: `docs/audit/2026-12-30-contract-lines-40.md`.

## Khóa đổi, bỏ hợp đồng của đơn đã phát sinh (mục 38 khảo sát) — 30/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh giao ngày 30/12/2026. Đơn đã có phiếu kho, lệnh xuất, nghiệm thu hoặc hóa đơn thì sửa nháp không đổi sang hợp đồng khác, không bỏ hợp đồng; đơn chưa phát sinh và đơn cũ chưa gắn hợp đồng vẫn sửa, gán được (gán vẫn kiểm cam kết). Không migration, không quyền mới, không đổi hạch toán.

Chi tiết: `docs/audit/2026-12-30-contract-lock-38.md`.

## Đợt 4: theo dõi lô, số sê-ri, giá thực tế đích danh (migration Phase76) — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh yêu cầu ngày 29/12/2026, chọn lô hết hạn chỉ cảnh báo. Vật tư bật theo dõi lô (mã, ngày sản xuất, hạn dùng) hoặc số sê-ri trước nghiệp vụ đầu tiên; nhập bắt buộc ghi lô, xuất tự chọn lô hạn gần nhất khi để trống, tồn lô không âm; số sê-ri duy nhất, có tình trạng và lịch sử; giá thực tế đích danh khai trên vật tư, đi qua chuyển kho và chi phí mua phân bổ; kiểm kê theo lô; báo cáo tồn lô, sắp hết hạn. Vật tư thường giữ nguyên cách tính giá.

Chi tiết: `docs/audit/2026-12-29-dot4-lots-serials-specific-identification.md`.

## Đợt 3: lịch trả nợ nâng cao, vốn hóa lãi vay, trần lãi vay TNDN (migration Phase75) — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh yêu cầu ngày 29/12/2026. Lịch trả nợ gốc đều hoặc niên kim, kỳ ân hạn chỉ trả lãi, kỳ trả lãi riêng; vốn hóa lãi vay vào công trình (tài khoản, tỷ lệ, khoảng ngày do người dùng chọn, dừng sau ngày hoàn thành), tự phân loại vào S52, đảo khi hủy; đánh dấu vay bên liên kết, trần lãi vay trên EBITDA khai theo thời kỳ kèm căn cứ, gợi ý vượt trần vào B4 và chuyển phần còn hạn vào B12.

Chi tiết: `docs/audit/2026-12-29-dot3-loans-capitalization-interest-cap.md`.

## Đợt 2: phế liệu thu hồi, định mức nhiều cấp, giá thành phân bước — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh yêu cầu ngày 29/12/2026. Phiếu nhập phế liệu thu hồi của lệnh (Có dở dang, trừ khỏi giá thành, không vào sản lượng); chặn vòng lặp định mức ở mọi cấp; nổ định mức nhiều cấp so tồn khả dụng; công đoạn trước phải tính giá thành trước công đoạn nhận bán thành phẩm, hủy ngược lại, chênh lệch của bán thành phẩm đã xuất vào dở dang công đoạn sau. Không có migration.

Chi tiết: `docs/audit/2026-12-29-dot2-scrap-multilevel-bom-step-costing.md`.

## Đợt 1: điều chỉnh giá vốn sau xuất cho lệnh sản xuất, phiếu sửa chữa (migration Phase74) — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — anh yêu cầu ngày 29/12/2026. Chi phí mua phân bổ cho vật tư đã xuất vào dở dang của lệnh đang chạy (hoặc chi phí sửa chữa) nay cộng vào thẻ giá thành, vật tư trả lại được, cảnh báo dở dang và chi phí vật tư của phiếu sửa chữa; hoàn thành lệnh thì 154 về 0. Phần đã vào giá vốn (chênh giá hóa đơn mua theo quyết định 15/10/2026, lệnh đã chốt) không cộng; cảnh báo nêu số lệnh. Cột mới `issue_cost_adjustments.account_id`.

Chi tiết: `docs/audit/2026-12-29-dot1-issue-cost-to-production-repair.md`.

## Mốc hợp đồng từ chứng từ thu chi, lãi lỗ theo hợp đồng (migration Phase73) — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chị duyệt quyết định 24 đến 26 ngày 29/12/2026. Ghi nhận mốc thanh toán từ số chứng từ đã ghi sổ (đã xác minh, chia nhiều mốc, phiếu đảo thì thôi tính); số nhập tay hiện chưa xác minh. Báo cáo lãi lỗ theo hợp đồng bán, chia chi phí chung theo tiêu thức chọn, đơn chỉ có số hợp đồng gõ tay chờ gán. Không sinh bút toán.

Chi tiết: `docs/audit/2026-12-29-contract-payments-profit.md`.

## Quyết định cuối của khảo sát: hợp đồng, đối chiếu, tỷ giá — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chị duyệt nhóm 1 đến 4 ngày 29/12/2026. Giá trị cam kết hợp đồng làm tròn như hóa đơn; thiếu sao kê, bút toán kho, vay, nguyên giá thiếu chứng từ gốc là Cảnh báo, khóa kỳ cần lý do; dấu bảng kiểm gồm chứng từ; chỉ đánh giá lại khoản mục tiền tệ (nhãn `KMTT` cho TK vay chưa có khế ước); lần đánh giá lại đã cũ cần lý do, chạy bổ sung cùng ngày; liệt kê phiếu chi ngoại tệ lệch giá bình quân do ghi lùi ngày. Không migration, không đổi hạch toán.

Chi tiết: `docs/audit/2026-12-29-survey-decisions-1-4.md`.

## Đề nghị mua vật tư, hàng hóa (migration Phase72) — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chị duyệt cách làm và cách 1 (không thêm quyền) ngày 29/12/2026. Phiếu `DNMH`: lập, gửi duyệt, duyệt một cấp khác người lập, từ chối có lý do về nháp; lập đơn mua nháp từng phần (một dòng chia nhiều đơn, tổng đặt không vượt số đề nghị); mỗi dòng hiện đã đặt, đã nhập, đã lập hóa đơn; hóa đơn hiện đã trả, còn nợ. Không ghi Nhật ký, không đổi hạch toán. Bổ sung cùng ngày: mẫu in phiếu đề nghị (mẫu nội bộ `DNMH`, sửa được ở Mẫu in) và nhóm "Đề nghị mua hàng" trong tìm nhanh Ctrl+K.

Chi tiết: `docs/audit/2026-12-29-purchase-requests.md`.

## Rà soát nhập liệu giai đoạn 3: lịch sử lô nhập, đối chiếu số dư ban đầu, bảng phụ thuộc cuối kỳ — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — lịch sử lô nhập chứng từ ở màn Nhập Excel/CSV (người nhập, thời gian, tệp, số dòng, tổng Nợ, số chứng từ theo trạng thái, lần nhập lỗi kèm danh sách lỗi tải về được; mở lô xem từng chứng từ với dòng nguồn); nút tải lỗi ở kết quả kiểm tra; đối chiếu số dư ban đầu tại ngày cắt ở màn Số dư ban đầu (cùng ngày cắt, đã ghi sổ; TK trung gian tồn kho về 0, chỉ ra kho tính hai lần; ngoại tệ có nguyên tệ; công nợ, kho, tài sản và trả trước, tạm ứng, vay, quỹ so sổ cái). Bảng "Thứ tự việc cuối kỳ" ở màn Kỳ kế toán (11 bước theo phụ thuộc, dữ liệu đổi sau lần chạy, bước phải chạy lại, chỉ đọc). Kịch bản khấu hao 2 triệu chia 80/20 rồi 3/1 và kiểm thử xuyên suốt mua, bán, trả hàng, thu nhiều hóa đơn, chi phí đến muộn, khóa mở kỳ. Migration `Phase71ImportBatchHistory`. Không quyền mới, không đổi hạch toán. Chưa có đề nghị mua vật tư, hàng hóa (chỉ có đề nghị mua sắm tài sản).

# STATUS — theo Definition of Done (master prompt §48)

## Rà soát toàn bộ phần mềm — 29/12/2026

`AWAITING_REAL_DATA_VALIDATION` — kết chuyển và khấu trừ thuế GTGT bù cho kỳ trước không còn tính hai lần khi kỳ sau đã gồm phần đó; kiểm kê kho không điều chỉnh một chênh lệch hai lần; 61 đường ghi báo rõ trường thiếu thay cho lỗi 500; sửa bố cục ô đánh dấu, nút, lời chỉ dẫn ở màn trống. Không migration, không đổi cách hạch toán.

Chi tiết, kết quả kiểm tra: `docs/audit/2026-12-29-full-review.md`.

## Giá vốn GV01 đến GV05 (migration Phase70) — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chị duyệt quyết định 19 đến 22 ngày 27/12/2026 và bảng mới ngày 28/12/2026. Trả hàng nhiều lần nhận lại đúng giá gốc; đối chiếu giữa tháng tách chênh do tính giá bình quân tháng; bảng kiểm khóa kỳ đếm phiếu, dòng, đơn vị; cước, chênh giá mua ghi sau khi bán hiện trên S35 và phân tích tiêu thụ qua bảng `issue_cost_adjustments`. Không đổi bút toán, phương pháp tính giá.

Chi tiết: `docs/audit/2026-12-28-cost-of-goods-gv.md`.
## Tìm, cộng theo số tiền dùng tổng Nợ lưu sẵn (migration Phase69) — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chị duyệt migration 28/12/2026. Cột `vouchers.total_debit_stored` (bản sao tổng Nợ, không đổi sổ), interceptor giữ khớp, trigger khóa khi đã ghi sổ ở cả hai CSDL. Tìm `>500tr` SQLite 100k 831 → 25 ms, PG 10k 112 → 3 ms; dòng Cộng 933 → 133 ms. Test `VoucherTotalsTests` và bất biến 6 trong `LedgerInvariants` đạt trên SQLite và PostgreSQL.

Chi tiết: `docs/audit/2026-12-28-amount-search.md`.

## Hồi quy toàn bộ: đợt 8 — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — bản ghép main (đợt 4, 5) với đợt 6 (PR 189) và đợt 7 (PR 190): build đạt, domain 237/237, tích hợp SQLite 1154/1154 và PostgreSQL 16 1154/1154, web 490/490, lint và build web đạt; e2e đạt trên CI của từng PR.

Chi tiết: `docs/audit/2026-12-28-regression-8.md`.
## Hiệu năng tìm kiếm: đợt 7 — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — đo ở 10.000 và 100.000 chứng từ trên SQLite và PostgreSQL; tìm `tk:`, `kh:` lọc bớt ở CSDL trước khi so (1,2 đến 1,6 giây còn 2 đến 237 ms với tìm cụ thể); không thêm chỉ mục, không migration; tìm theo số tiền 0,7 đến 0,8 giây ở 100.000 chứng từ, muốn nhanh hơn cần cột tổng lưu sẵn (để sau, xin duyệt riêng).

Chi tiết: `docs/audit/2026-12-28-perf-7.md`.

## Tìm kiếm: đợt 4, tìm nhanh toàn hệ thống — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Ctrl+K tìm cả chứng từ, hóa đơn, đối tượng, vật tư, tài khoản theo quyền xem hiện có (không tìm dữ liệu lương), mở thẳng đúng hồ sơ; số hiệu tài khoản có từ khóa và chỉ khớp từ đầu (lỗi 12); tô đậm chữ khớp; nhóm hay dùng; gợi ý khi gõ sai. Không migration, không quyền mới.

Chi tiết: `docs/audit/2026-12-28-search-4.md`.

## Đánh giá lại ngoại tệ, dự báo lấy tỷ giá từ bảng tỷ giá — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chọn ngân hàng lấy tỷ giá trong Bảng tỷ giá; màn đánh giá lại điền sẵn tỷ giá mua cho số dư Nợ, tỷ giá bán cho số dư Có, tiền gửi lấy tỷ giá của ngân hàng mở tài khoản, thiếu ngày thì lấy ngày gần nhất trước và báo; dự báo ưu tiên bảng tỷ giá. Migration `Phase64FxQuoteBank`. Tài khoản hạch toán, cách hủy không đổi. Chi tiết: `docs/audit/2026-12-28-data-entry-review.md`.

## Tính toán đợt 5: công thức báo cáo, phần lẻ giá vốn, làm tròn tỷ lệ — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chỉ tiêu báo cáo không tính được để trống thay vì 0, tràn số báo lỗi ở chỉ tiêu, công thức lồng tối đa 64 cấp và 1.000 phép tính; giá vốn một phiếu xuất chia nhiều hóa đơn cộng dồn rồi lấy hiệu, phần lẻ vào hóa đơn cuối (chỉ đổi báo cáo, không đổi sổ); 14 chỗ hiển thị tỷ lệ làm tròn chung qua `MoneyMath.Round`.

Chi tiết: `docs/audit/2026-12-28-calc-5.md`.

## Tổng của toàn bộ kết quả lọc: đợt 6 — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — hóa đơn, chứng từ, lệnh thanh toán, đề nghị tạm ứng có dòng Cộng của mọi dòng khớp bộ lọc do máy chủ cộng, không theo trang; nguyên tệ mỗi loại tiền một dòng; Excel, bản in tạm ứng lấy đủ dòng, dòng Cộng cùng số với màn hình.

Chi tiết: `docs/audit/2026-12-28-totals-6.md`.

## Tìm kiếm, bộ lọc: đợt 3 — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — ô tìm hiểu OR, NOT (-từ), ngoặc, trường `kh:`, `tk:`, `vt:`, `so:`; tài khoản và đối tượng xét trên cùng một dòng chứng từ; danh sách không nhận trường thì báo rõ; ngày nhanh hôm qua, tuần trước, 7 và 30 ngày qua, cả tháng này; dòng "Đang lọc" diễn giải từng điều kiện; bộ lọc đã lưu đổi tên, nhân bản, ghim, đặt mặc định (vẫn lưu trên máy, chị chốt); nút Thử lại khi tải danh sách lỗi. Không migration, không quyền mới, không đổi định khoản. Đợt 4 đến 8 chưa được duyệt.

Chi tiết: `docs/audit/2026-12-28-search-filter-3.md`.

## Rà soát nhập liệu giai đoạn 2: đơn vị tính, bảng tỷ giá, tình trạng tích hợp — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — danh mục đơn vị tính (vật tư mới phải dùng mã trong danh mục, vật tư cũ giữ chữ cũ tới khi xác nhận gộp, hệ số theo từng vật tư); bảng tỷ giá theo ngày, ngân hàng, loại, hóa đơn bán gợi ý tỷ giá mua, hóa đơn mua gợi ý tỷ giá bán; trang tình trạng tích hợp ở Quản trị. Migration `Phase63UnitsFxQuotes` (SQLite và PostgreSQL), không quyền mới, không đổi hạch toán.

Chi tiết: `docs/audit/2026-12-28-data-entry-review.md`, phần giai đoạn 2.

## Thuế ngành, phân bổ GTGT dùng chung, thuế nhà thầu, lịch phân bổ, bộ phận và ngân sách — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — phí thu hộ trên hóa đơn bán (không vào doanh thu, không chịu GTGT); thuế tài nguyên theo nguồn khai thác, biểu giá do đơn vị khai, tổng hợp 01/TAIN, 02/TAIN; phân bổ thuế GTGT đầu vào dùng chung theo tỷ lệ doanh thu, quyết toán cả năm; gợi ý khoản điều chỉnh B4 (chỉ gợi ý); thuế nhà thầu NET, GROSS, bảng kê 01/NTNN, 06/TNCN; lịch phân bổ doanh thu nhận trước, chi phí trả trước theo kỳ; bộ phận trên dòng chứng từ, kết quả theo bộ phận; ngân sách có luồng duyệt, so sánh thực hiện, cảnh báo hoặc chặn. Migration `Phase61TaxBudget` (SQLite và PostgreSQL) sau `Phase60AdvanceSettlements`; sáu vai trò tài khoản tùy chọn mới, không quyền mới.

Chi tiết: `docs/audit/2026-12-28-tax-budget.md`.

## Tìm kiếm, bộ lọc, tính toán: đợt 1 và 2 — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — hợp đồng trừ giá trị đơn sau chiết khấu, trước thuế; hạn mức tín dụng và số tạm tính phiếu nhập làm tròn như hóa đơn; ô tìm hiểu đúng `> 500tr`, `> = 5tr`, số âm, `!=`, `≥`, khoảng, chữ có dấu ü, ñ; tìm theo số tiền ở đơn hàng, chứng từ, phiếu kho; "Tải thêm" theo dòng cuối không sót, lặp dòng khi danh sách đổi; bộ lọc nhớ tách theo người dùng và công ty; bộ lọc đã lưu có điều kiện không còn thì báo; báo danh sách chạm trần 5.000, khoảng ngày ngược; ngày theo giờ máy thay vì UTC. Không migration, không quyền mới, không đổi định khoản. Đợt 3 đến 8 chưa được duyệt.

Chi tiết: `docs/audit/2026-12-28-search-filter-calc-1-2.md`.

## Rà soát nhập liệu đợt 1: chống sai số liệu — 28/12/2026

`AWAITING_REAL_DATA_VALIDATION` — sửa dự thảo hợp đồng lưu được trở lại và giữ đủ loại tiền, tỷ giá, ngày ký, tiền thuế, ghi chú dòng, % mốc; chặn hai người cùng sửa; đơn hàng có ô ngày giao dự kiến, loại tiền, chiết khấu, đơn kế thừa lấy loại tiền của hợp đồng, không giảm giá lần hai; danh mục loại tiền dùng chung; nút ghi nhận hóa đơn bán đã phát hành bên ngoài; nút kiểm tra bộ báo cáo; lối tắt Hợp đồng mua, bán. Không migration, không quyền mới, không đổi hạch toán. Giai đoạn 2, 3 của prompt rà soát chưa làm.

Chi tiết: `docs/audit/2026-12-28-data-entry-review.md`.

## Kiểm soát tiền, kho, dự phòng, vốn — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — đối chiếu sao kê, lệnh chi, kiểm kê quỹ bằng ngoại tệ; khớp sao kê nhiều dòng; chuyển kho giữa các kho bình quân cuối tháng; chặn xuất hàng đang giữ; biên bản kiểm kê kho; xóa nợ ngoại tệ, sổ nợ khó đòi đã xử lý, trích lập và hoàn nhập dự phòng; chặn chia cổ tức vượt lợi nhuận; góp vốn bằng ngoại tệ, tài sản. Migration `Phase55StockControls` (SQLite và PostgreSQL), không quyền mới. Trên bản đã gộp `main` đến PR 176: 1113/1113 tích hợp trên SQLite và trên PostgreSQL 16, 218/218 domain, 435/435 giao diện, lint 0; E2E chạy trên CI.

Chi tiết: `docs/audit/2026-12-27-cash-stock-allowance-controls.md`.

## TSCĐ: sửa chữa theo sổ cái, bảo hiểm, bảo hành, kiểm định, tạm dừng, khấu hao thuế, phân bổ 627, giá thành — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chi phí sửa chữa theo giá xuất kho và chứng từ gắn kèm, ba hướng xử lý sau sửa chữa (chi phí, đại tu 242 gắn TSCĐ gốc, nâng cấp tăng nguyên giá); bảo hành, đơn bảo hiểm, giấy kiểm định có nhắc hạn; tạm dừng có và không ngừng trích; khấu hao tính thuế TNDN sang [B4]; chặn giá thành khi chưa khấu hao; phân bổ 627 cho nhiều đối tượng; mục đối chiếu `ASSET_REPAIRS`; danh sách TSCĐ 360 độ. Migration `Phase62AssetLifecycle` (SQLite và PostgreSQL, sau `Phase61TaxBudget`), không quyền mới. PR #180.

Chi tiết: `docs/audit/2026-12-27-asset-lifecycle-insurance-costing.md`.

## Sửa bảy nghiệp vụ ghi sổ theo Thông tư 99 và 133 — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chiết khấu thương mại mua hàng chia tồn kho và giá vốn; hóa đơn ngoại tệ có ứng trước ghi hai tỷ giá; ứng trước ngoại tệ không đánh giá lại; lương và cổ tức ghi đủ bên Có 334, 332; vật tư sản xuất qua 621 và đánh giá lại ngoại tệ thẳng 515, 635 ở năm theo TT99; cảnh báo hàng đại lý mới ghi một vế. Chỉ áp dụng cho chứng từ lập mới. Migration `Phase55InvoiceAdvanceDifference`, không quyền mới.

Chi tiết: `docs/audit/2026-12-27-tt99-entries-fixes.md`.

## Tạm ứng, hoàn ứng TK 141: quyết toán nhiều đợt, số liệu theo sổ cái tại ngày — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — sửa số liệu xem lùi ngày, đếm quá hạn, mẫu 04-TT; quyết toán nhiều đợt (nộp lại, giữ lại, trừ lương 334, chi bổ sung ngay hoặc sau), dòng có hóa đơn GTGT đầu vào (1331, lên bảng kê thuế) và dòng trả nhà cung cấp (331); chi bằng phiếu chi 02-TT, báo nợ hoặc UNC theo định khoản mặc định mới; RowVersion, đính kèm, hàng việc, bảng kiểm đóng kỳ, mục `ADVANCES` ở Trung tâm đối chiếu. Migration `Phase60AdvanceSettlements` (SQLite và PostgreSQL), không quyền mới. Công ty đang dùng cần bấm "Khai định khoản" ở Hạch toán tự động một lần. PR #176.

Chi tiết: `docs/audit/2026-12-27-advances-settlement-upgrade.md`.

## Lương trên HAK, giảm trừ TNCN, bàn giao công trình XDCB — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — lập và tính bảng lương ngay trên phần mềm (tham số bảo hiểm theo ngày hiệu lực, hồ sơ lương, công, làm thêm giờ, thuế TNCN); chứng từ lương tách nhân công trực tiếp, phân xưởng, công trình và trừ tạm ứng theo từng người; giảm trừ từ thiện, hưu trí tự nguyện vào quyết toán TNCN; bàn giao công trình 241 thành thẻ tài sản. Migration `Phase55NativePayroll` (SQLite và PostgreSQL), không quyền mới. Test: 216/216 lõi, 1.052/1.052 trên SQLite và trên PostgreSQL (có thử nâng, hạ, nâng lại phiên bản), 427/427 giao diện, 224/224 E2E.

Chi tiết: `docs/audit/2026-12-27-payroll-pit-construction.md`.

## Hạch toán hàng đại lý, ký gửi từ bảng 01-BH — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — bên giao: hàng gửi 157 qua phiếu xuất kho, hóa đơn bán, giá vốn, hoa hồng 641; bên nhận: tiền phải trả 331, hoa hồng 511. Phần mềm chỉ lập nháp. Migration `Phase54Consignment` (SQLite và PostgreSQL), không quyền mới.

Chi tiết: `docs/audit/2026-12-27-consignment.md`.

## Hạch toán đánh giá lại TSCĐ từ biên bản 04-TSCĐ — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chốt biên bản rồi chọn lý do, xem trước, lập chứng từ nháp (412, hoặc 711, 811); ghi sổ xong thẻ và khấu hao mới đổi; hủy hạch toán thì trở lại giá trị cũ. Migration `Phase53AssetRevaluation` (SQLite và PostgreSQL), không quyền mới. 1024/1024 tích hợp trên SQLite, 199/199 domain, 408/408 giao diện, luồng trình duyệt đạt. 

Chi tiết: `docs/audit/2026-12-27-asset-revaluation.md`.

## Nhập số liệu cho 12 mẫu chứng từ còn lại — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — năm màn nhập tay và nhập từ Excel cho 02 đến 06-LĐTL, 04-VT, 06-VT, 07-TT, 08b-TT, 04-TSCĐ, 01-BH, 02-BH; phần chi tiết của 01-LĐTL nhập trên màn, từ Excel hoặc trong gói lương JSON. Cả 33 mẫu Phụ lục I nay in và xuất Excel được số thật. Chỉ ghi nhận số liệu, không lập bút toán. Migration `Phase52FormRecords` (SQLite và PostgreSQL), không quyền mới. 1004/1004 tích hợp trên SQLite và PostgreSQL, 400/400 giao diện, E2E đạt. Hạch toán đánh giá lại tài sản và hàng đại lý làm ở đợt sau (chị đã chốt phương án).

Chi tiết: `docs/audit/2026-12-27-form-records.md`.

## Gia cố bảo mật, độ tin cậy và CI — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — số thập phân cùng một giới hạn ở SQLite và PostgreSQL; giới hạn dung lượng gửi lên; chặn đổi nơi lưu dữ liệu từ internet; tắt mã xác thực thì đóng phiên khác; nhắc tải lại khi máy chủ có bản mới; bản dựng 0 cảnh báo. Không migration. Chưa thử việc xóa tệp khóa tạm trên Windows.

Chi tiết: `docs/audit/2026-12-27-hardening-and-ci-fixes.md`.

## Mẫu chứng từ Phụ lục I Thông tư 99 — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — in và xuất Excel 21 mẫu có số liệu: 01 đến 06-TT, 08a-TT, 09-TT, 01-VT, 02-VT, 03-VT, 05-VT, 07-VT, 01-LĐTL, 07-LĐTL, 08-LĐTL, 01-TSCĐ, 02-TSCĐ, 03-TSCĐ, 05-TSCĐ, 06-TSCĐ. In trống được đủ 33 mẫu, trong đó 12 mẫu chỉ in trống vì chưa có dữ liệu nguồn. Sửa nút Gửi duyệt, Duyệt của phiếu sửa chữa tài sản. Không migration, không quyền mới, không đổi hạch toán. 982/982 tích hợp SQLite, 982/982 tích hợp PostgreSQL 16, 199/199 domain, 392/392 frontend, 211/211 E2E, lint 0.

Chi tiết: `docs/audit/2026-12-27-tt99-voucher-forms.md`.

## Đổi kết nối PostgreSQL trên giao diện, chạy như dịch vụ Windows — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Quản trị → Nơi lưu dữ liệu đổi được mật khẩu, địa chỉ PostgreSQL, chỉ nhận đúng dữ liệu đang dùng; có tệp sửa tại máy khi phần mềm không mở được. Bộ cài thêm lựa chọn chạy như dịch vụ Windows. Không migration. Chưa thử khởi động lại máy thật và IP tĩnh thật.

Chi tiết: `docs/audit/2026-12-27-connection-and-windows-service.md`.

## Rà soát toàn bộ trước phát hành — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — công ty mới chưa khai tài khoản vẫn xem được việc chờ và kế hoạch tiền; ngày sai năm báo rõ lý do; ô vừa gõ không bị xóa khi dữ liệu về muộn; bảng trống và thông báo lỗi dễ đọc hơn. Không migration.

Chi tiết: `docs/audit/2026-12-27-release-review.md`.

## Tám mẫu sổ chi tiết S35, S36, S37, S51, S52, S61, S62, S63 — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — màn Sổ chi tiết theo mẫu ở Tổng hợp & Tài chính: xem, in, xuất Excel; khai công trình và phân loại chi phí xây dựng; theo dõi thuế GTGT được hoàn, miễn giảm. Phụ lục III đã đủ mẫu sổ, còn mẫu chứng từ Phụ lục I. Migration `Phase51DetailBooks` (SQLite và PostgreSQL), không quyền mới.

Chi tiết: `docs/audit/2026-12-27-detail-book-forms.md`.

## Truy cập từ xa: mã xác thực lần hai, HTTPS, mở ra internet — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Quản trị → Truy cập từ xa: chỉ máy này, mạng nội bộ hoặc internet; chứng chỉ tự mua hoặc Let's Encrypt tự gia hạn, cho tên miền và IP tĩnh; bắt buộc mã xác thực khi mở ra internet. Chưa thử với IP tĩnh và router thật.

Chi tiết: `docs/audit/2026-12-27-remote-access.md`.

## Chọn và chuyển nơi lưu dữ liệu SQLite ↔ PostgreSQL — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Quản trị → Nơi lưu dữ liệu: thử kết nối, chuyển trọn dữ liệu cả hai chiều, so khớp từng bảng trước khi dùng; sai thì hoàn tác, dữ liệu cũ giữ nguyên; máy mới cài chọn "Nối tới dữ liệu chung"; thư mục tệp đính kèm dùng chung. Không migration. Chưa đo với dữ liệu lớn.

Chi tiết: `docs/audit/2026-12-27-database-move.md`.

## Đọc XML tờ khai đối chiếu với tệp HTKK thật — 27/12/2026

Đã kiểm bằng bảy tệp thật: 01/GTGT (TT89), 05/KK, 05/QTT kèm 05-1, 03/TNDN kèm 03-1A và 03-2 (TT80). Sửa phiên bản tờ khai, `[C7]`, `[E]`, `[G]`, `[I]`, phụ lục chuyển lỗ, bảng kê một người. Còn `AWAITING_REAL_DATA_VALIDATION`: 05-2, 05-3, 03-3A, 03-8, 05/KK và quyết toán năm theo TT89. 909/909 tích hợp trên SQLite, 174/174 domain; không đổi giao diện, cơ sở dữ liệu. Chưa chạy lại PostgreSQL ở máy thử.

Chi tiết: `docs/audit/2026-12-27-htkk-xml.md`.

## Đối chiếu dữ liệu liên phân hệ — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — một màn ở Tổng hợp & Tài chính rà 13 mục giữa sổ cái, sổ chi tiết, kho, hóa đơn, thuế, lương và báo cáo; chỉ ra chứng từ gây lệch và mở thẳng tới chỗ xử lý; xuất Excel biên bản. Chỉ đọc, không migration, không quyền mới. Domain 197/197; tích hợp 922/922 trên SQLite và 922/922 trên PostgreSQL 16 (16 ca `Reconcile_*`); frontend 350/350; lint 0; E2E 186/186 sau khi gộp `main` có ô tìm Ctrl+K (lần gộp này không đổi mã máy chủ); gói tải đầu 118 kB (màn này thêm 0,6 kB, phần còn lại từ `main`), gói lớn nhất 218 kB. Bổ sung sau khi vào `main`: đối chiếu tại một ngày (`asOf`), cột đếm chứng từ lệch, từ khóa "đối chiếu liên màn hình" ở ô tìm; 17/17 ca `Reconcile_*` trên SQLite và PostgreSQL 16, E2E của màn 5/5, frontend 354/354. Chi tiết: `docs/audit/2026-12-27-reconciliation-center.md`.

## Bộ lọc các danh sách và cấu trúc nhóm danh mục — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — đơn hàng, hóa đơn, phiếu kho, lệnh thanh toán lọc và tìm ở máy chủ; các danh sách nhập liệu khác có bộ lọc chung; nhóm tài sản tách theo TSCĐ, CCDC, chi phí trả trước; nhóm vật tư có mặc định đơn vị tính và tài khoản; nhập nhóm từ Excel. Migration `Phase50GroupStructure`. Chi tiết: `docs/audit/2026-12-27-filters-and-groups.md`.

## Sắp xếp lại phân hệ, thanh điều hướng và nhóm tab — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — mười hai phân hệ; Mua hàng, Bán hàng và Tổng hợp & Tài chính có nút nhóm trên hàng tab; Thiết lập có danh mục dọc ba phần và kỳ kê khai GTGT; đổi mật khẩu ở chân thanh bên; tab đo độ khô chỉ hiện khi có hàng cần đo. Không đổi quyền ở máy chủ, dữ liệu, không migration; API chỉ thêm tham số lọc danh sách. 307/307 frontend, lint 0, gói `index` 96 kB; E2E 157/158 ở lần chạy đủ bộ, ca còn lại đạt sau khi sửa lỗi nó tìm ra. Chi tiết: `docs/audit/2026-12-27-navigation-regroup.md`. Bổ sung cùng đợt: TSCĐ, công cụ dụng cụ, chi phí trả trước thành ba tab riêng (số việc chờ ở máy chủ đếm theo từng tab); 309/309 frontend, 72 ca máy chủ liên quan và 49 ca E2E liên quan đạt. Bảng chứng từ đã lập ở thu chi, ngoại tệ, bù trừ, chiết khấu thanh toán, kiểm kê kho.

## Sổ nhật ký đặc biệt theo mẫu S03a1 đến S03a4 — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Sổ thu tiền, chi tiền, mua hàng, bán hàng trên màn hình, bản in, Excel. Trả hàng mua và đảo hóa đơn về đúng sổ của chứng từ gốc. Không migration, không quyền mới. 906/906 tích hợp trên SQLite và 160/160 E2E chạy trước khi đổi cách ghi phí ở sổ thu, chi; sau khi đổi chạy lại 176/176 domain, 321/321 frontend, lint 0, các ca của sổ trên SQLite, PostgreSQL và trình duyệt. Sau khi hòa `main` có PR 148 (ô tìm mở đúng sổ theo mẫu): 335/335 frontend, lint 0, các ca E2E liên quan đạt. Bộ đầy đủ của bản cuối do GitHub chạy.

Chi tiết: `docs/audit/2026-12-27-special-journal-forms.md`.

## Ô tìm tài khoản, đối tượng — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chọn tài khoản, khách hàng, nhà cung cấp bằng cách gõ mã hoặc tên không dấu. Chỉ đổi giao diện, không migration, không đổi API. Bố cục phân hệ và hàng tab theo đợt sắp xếp phân hệ bên dưới.

Chi tiết: `docs/audit/2026-12-27-selects-and-layout.md`.

## Ô tìm chức năng Ctrl+K — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — gõ tên hoặc chữ viết tắt để mở thẳng màn, tab, mẫu báo cáo, mục thiết lập; lọc theo quyền; nhớ 6 mục gần nhất theo công ty; hỏi trước khi rời form đang nhập dở. Chỉ đổi giao diện, không migration. Sau khi hòa `main` có PR 147: 332/332 frontend, lint 0, E2E 166/166; gói `index` thêm 3,4 kB. Chưa chạy lại test máy chủ vì không sửa mã máy chủ. Chi tiết `docs/audit/2026-12-27-global-search.md`.

## Nhật ký chung, Sổ Cái theo mẫu; bảng dữ liệu báo cáo; bỏ chữ Công báo — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Sổ Nhật ký chung (S03a) và Sổ Cái (S03b) trên màn hình, bản in, Excel; phân hệ Bảng dữ liệu gồm tám màn có bộ lọc thông minh; mọi báo cáo không còn hiện chữ Công báo. Không migration, không quyền mới. 901/901 tích hợp trên SQLite, 174/174 domain, 318/318 frontend, lint 0. PostgreSQL chạy 49 ca chọn lọc, đạt; chưa chạy đủ bộ ở đợt này. 159/159 E2E: một ca mới sai ở lần chạy đủ bộ vì so số cố định, đã sửa ca thử và chạy lại cả nhóm chứa ca đó.

Chi tiết: `docs/audit/2026-12-26-ledger-forms-review.md`, `docs/audit/2026-12-26-report-data-tables.md`.

## Sổ tài sản, công nợ ngoại tệ, tiền vay theo Phụ lục III TT99 — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — sổ và thẻ tài sản cố định, sổ tại nơi sử dụng, sổ thanh toán bằng ngoại tệ, sổ chi tiết tiền vay theo mẫu S21, S22, S23, S32, S33, S34; khai thông tin ghi trên thẻ và số biên bản bàn giao. Migration `Phase49AssetProfile` (SQLite và PostgreSQL). 887/887 tích hợp trên SQLite, 887/887 trên PostgreSQL 16, 171/171 domain, 296/296 frontend, 149/149 E2E, lint 0. Chưa so với sổ in từ FAST, kế toán trưởng chưa xem bản in. Chi tiết `docs/audit/2026-12-26-ledger-forms-review.md`.

## Sửa sẵn trước đợt rà soát phát hành — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — đếm việc chờ của Phê duyệt bán hàng, Hóa đơn điện tử, Chiết khấu thương mại; mã sai trên đường dẫn trả 400 thay vì 500; nâng EF Core 10.0.16 và JsonSchema.Net 9.7.3. Không migration.

Chi tiết: `docs/audit/2026-12-27-pre-release-fixes.md`.

## Tách phân hệ Danh mục và Hệ thống — 27/12/2026

`AWAITING_REAL_DATA_VALIDATION` — thanh bên có hai mục riêng: **Danh mục** (hệ thống tài khoản, đối tượng, kho và vật tư, tài khoản ngân hàng, nhóm danh mục, nhập từ Excel/CSV) và **Hệ thống** (Thiết lập, Quản trị). Chỉ đổi giao diện: không đổi API, quyền, dữ liệu, không migration. Sửa kèm: thông báo "Đã cập nhật" ở hai màn danh mục hiện trước khi bảng tải lại. 286/286 frontend, lint 0, toàn bộ E2E đạt (hai ca hỏng ở lần chạy đủ bộ đã sửa và chạy lại đạt); máy chủ không đổi ở phần này. Sau khi hòa với `main` có PR 144: 300/300 frontend, E2E 152 ca đạt (một ca sửa bộ chọn nút rồi chạy lại), 38 ca tích hợp liên quan trên SQLite và 16 ca trên PostgreSQL 16; đủ bộ tích hợp do CI của PR 143 chạy. Chi tiết: phần bổ sung của `docs/audit/2026-12-26-setup-and-formula-review.md`.

## Thiết lập công ty và soạn công thức báo cáo — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — kiểm tra và chạy thử công thức ngay khi soạn mẫu; nhân bản, sửa, xóa bản nháp bộ kết chuyển; tab Thiết lập ban đầu với tám việc; lọc tài khoản chưa gắn nhãn báo cáo; xem và chạy bộ test quy tắc hạch toán mẫu. Không migration, không quyền mới. 881/881 tích hợp trên SQLite, 881/881 trên PostgreSQL 16, 174/174 domain, 284/284 frontend, lint 0. E2E 139/140 ở lần chạy đủ bộ, ca còn lại đạt sau khi sửa lỗi nó tìm ra. Chi tiết: `docs/audit/2026-12-26-setup-and-formula-review.md`.

## Sổ kế toán dùng hằng ngày theo Phụ lục III TT99 — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — sổ quỹ, tiền gửi, công nợ, vật tư, thẻ kho, cân đối số phát sinh theo mẫu S06, S07, S07a, S08, S10, S11, S12, S31, S38; bảng tổng hợp theo đối tượng. Cùng đợt: khai quy đổi BDMT, nút giữ thêm hàng. Không migration. 877/877 tích hợp trên SQLite, 171/171 domain, 290/290 frontend, 146/146 E2E, lint 0; PostgreSQL 16 chỉ chạy nhóm đóng kỳ, chuyển lãi lỗ, cả năm (49/49) và ca sổ mới (6/6), không chạy đủ bộ. Chưa so với sổ in từ FAST.

## Khai định khoản thu, chi cho công ty mới; rà ô nhập liệu; bảng kiểm chuyển lãi, lỗ — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — Thiết lập có phần khai định khoản phiếu thu, chi, báo nợ, báo có và gợi ý tài khoản cho vai trò; lỗi thiếu thiết lập có nút mở chỗ khai; ô số lượng tách hàng nghìn, các ô đọc sai số đã sửa; bảng kiểm đóng kỳ có mục chuyển 4212 sang 4211. Không migration, không quyền mới. 871/871 tích hợp trên SQLite, 171/171 domain, 276/276 frontend, 140/140 E2E, lint 0; PostgreSQL 16 chỉ chạy nhóm đóng kỳ, giá thành, định khoản. Chi tiết: `docs/audit/2026-12-26-cash-rules-setup.md`, `docs/audit/2026-12-26-input-standards.md`, `docs/audit/2026-12-26-year-result.md`.

## Báo mẫu báo cáo cũ, lấy bản mới làm bản nháp — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — màn Báo cáo theo mẫu báo mẫu có bản mới kèm phần mềm, xem chỗ khác nhau, lấy về làm bản nháp; mẫu đã xác minh giữ nguyên cho tới khi bản nháp được xác minh. Không migration, không quyền mới. 865/865 tích hợp trên SQLite; PostgreSQL 16 mới chạy 5/5 ca của phần này; 171/171 domain, 263/263 frontend, lint 0. E2E 134/135 ở lần chạy đủ bộ; ca còn lại (`v136`, bảng rộng 1280 px) đo khi bảng chưa tải dòng, lỗi cả trên `main`, đã sửa test và chạy lại đạt 6/6 lần. Chi tiết: `docs/audit/2026-12-26-outdated-report-forms.md`.

## Chuyển lãi, lỗ đầu năm 4212 sang 4211 — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — khung gợi ý ở màn Kỳ kế toán, lập chứng từ nháp ngày đầu năm từ số dư năm trước đã khóa, không chuyển hai lần, bản nháp lệch số thì không ghi sổ được. Không migration. 849/849 tích hợp trên SQLite, 849/849 trên PostgreSQL 16, 170/170 domain, 260/260 frontend, 134/134 E2E, lint 0. Bảng biến động vốn ở B09 đã loại bút toán chuyển khỏi cột tăng, giảm (`docs/audit/2026-12-26-b09-equity-421.md`; công ty đã nạp mẫu cũ phải nhập lại mẫu). Chi tiết: `docs/audit/2026-12-26-year-result.md`.

## Chuẩn nhập liệu trên các form — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — ô tìm vật tư không dấu; phím tắt Ctrl+S, Insert, Esc ở bảy màn; cảnh báo chưa lưu ở mười màn; tổng tạm tính trước khi lưu; dán Excel cho hợp đồng và định mức; nhắc nghi trùng đơn hàng, hóa đơn điều chỉnh; ô tiền tách nghìn khi rời ô, không tự xóa ký tự. Không migration. 840/840 tích hợp trên SQLite, 840/840 trên PostgreSQL 16, 170/170 domain, 258/258 frontend, 133/133 E2E, lint 0. Chi tiết: `docs/audit/2026-12-26-input-standards.md`.

## Bốn nâng cấp trên nền Go-Live — 25/12/2026

`AWAITING_REAL_DATA_VALIDATION` — gói giao diện chính còn 93 kB; dán số đếm kiểm kê; nhắc nghi trùng ở hóa đơn, phiếu kho; tách chi phí sản xuất chung cố định dưới công suất vào giá vốn; CKTM mua bổ sung xét cả vật tư xuất thẳng vào chi phí sản xuất, thành tài sản, và xét lại lúc ghi chứng từ. Migration `Phase48OverheadCapacity` (SQLite và PostgreSQL). 838/838 tích hợp trên SQLite, 838/838 trên PostgreSQL 16, 170/170 domain, 243/243 frontend, 126 ca E2E đạt (2 ca chạy lại sau khi sửa cách chờ), lint 0. Chi tiết: `docs/audit/2026-12-25-four-upgrades.md`.

## Vá bốn điểm còn mở sau Go-Live — 25/12/2026

`AWAITING_REAL_DATA_VALIDATION` — gói giao diện lớn nhất 218 kB, bản dựng hỏng nếu vượt 500 kB; CKTM mua bổ sung xét cả hàng đã chuyển kho; chuyển 621, 622, 627 sang 154 trước khi tính giá thành; đổi sang FIFO bị chặn khi lớp dựng lại lệch sổ; kiểm thử hai người thao tác cùng lúc; FullChain nối B09, phát hành, chuyển năm. Sửa lỗi thuyết minh đếm cả phần đảo kết chuyển. Không migration. 815/815 tích hợp trên SQLite, 815/815 trên PostgreSQL 16, 170/170 domain, 236/236 frontend, 122/122 E2E, lint 0. Chi tiết: `docs/audit/2026-12-25-four-gaps.md`.

## Đảo kết chuyển sau giá thành, đổi kho sang FIFO — 26/12/2026

`AWAITING_REAL_DATA_VALIDATION` — không đảo được bút toán kết chuyển có chi phí sản xuất khi giá thành còn hiệu lực; kho bình quân từng có hóa đơn đến muộn đổi được sang FIFO khi hết hàng. Không migration. Chi tiết: `docs/audit/2026-12-26-closing-reversal-fifo.md`.

## Chuẩn bị vận hành chính thức (Go-Live) — 25/12/2026

`AWAITING_REAL_DATA_VALIDATION` — phát hành bộ báo cáo chính thức; phân bổ chi phí mua vào giá hàng; sửa nháp hóa đơn thay thế, điều chỉnh, trả hàng; dán Excel và nhắc nghi trùng; khóa phụ lục thuế khi duyệt; phụ lục 03-3A, 03-8; diễn tập trọn một năm; đo tải tới 40 người trên PostgreSQL; chênh giá hóa đơn mua đi theo hàng sang kho nhận, thẻ ghi theo quý chia chi phí theo từng tháng (GV-B, KH-B, chị chọn 25/12/2026). Chi tiết: `docs/audit/2026-12-25-go-live.md`.

## Prompt V13.7: giá vốn, giá thành, khấu hao, đánh giá lại ngoại tệ, kết chuyển — 25/12/2026

`AWAITING_REAL_DATA_VALIDATION` — đảo phiếu FIFO về đúng lớp; giá thành về từng phiếu; khấu hao không vượt cơ sở, sổ tài sản tại ngày; tỷ giá riêng từng ngân hàng và phần nợ đã dự phòng (TT99); 413 lãi về 515, lỗ về 635. Migration `Phase43CostEvidence`, `Phase44ClosingLossTarget` (cả hai provider). 759/759 SQLite, 759/759 PostgreSQL 16, 233/233 frontend, 117/117 E2E. GV-B, KH-B làm ở đợt Go-Live. **Chưa làm:** tự tách chi phí chung cố định dưới công suất. Chi tiết: `docs/audit/2026-12-25-v13-7-costing-fx-closing.md`.

## Phần bổ sung V13.6: logo, tùy chọn in riêng, in và xuất đúng phần đã chọn, tỷ giá tới chỉ tiêu báo cáo — 25/12/2026

`AWAITING_REAL_DATA_VALIDATION` — logo gắn với mẫu đã duyệt; tùy chọn giấy theo từng người; chứng từ đã chọn được đọc lại trước khi in, xuất; bảng giải trình tỷ giá chỉ tới chỉ tiêu B01, B02, B03, B09. Migration `Phase42PrintLogos` (cả hai provider). 719/719 tích hợp trên SQLite, 719/719 trên PostgreSQL 16, 233/233 frontend, E2E 113/114 rồi 29/29 khi chạy lại hai tệp liên quan. Bước kết chuyển 413 sang 515, 635 nay được tính vào B02 (chị chốt 25/12/2026). Chi tiết: mục "Phần bổ sung" của `docs/audit/2026-12-24-v13-6-print-export-fx.md`.

## Mẫu in, Excel, bảng giải trình tỷ giá (prompt V13.6) — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — phiếu in tiền thật và tên lúc ghi sổ; bộ báo cáo in theo hình thức mẫu Công báo của TT 99, TT 133; thư viện mẫu in có duyệt; Excel nhiều trang; bảng giải trình chênh lệch tỷ giá khớp sổ. Migration `Phase41PrintTemplates`. Chi tiết, phần chưa kiểm tra: `docs/audit/2026-12-24-v13-6-print-export-fx.md`.

## Kiểu giao diện kính mờ và bảng màu — 24/12/2026

Ba kiểu kính với ba ảnh nền, tám bảng màu phẳng, sáng, tối, theo máy; chọn ở nút "Giao diện", lưu theo máy; bản in không đổi. Không migration, không đổi API. Chi tiết: `docs/audit/2026-12-24-glass-themes.md`.

## Nhóm 3: reverse proxy, tệp đính kèm, kế hoạch tiền ngoại tệ, mẫu TT99 còn thiếu, phụ lục thuế — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chỉ tin `X-Forwarded-*` từ proxy đã khai; tệp đính kèm ghi tạm rồi mới xác nhận, tệp mồ côi vào thư mục cách ly; kế hoạch tiền quy đổi theo tỷ giá hiện hành; đủ bộ mẫu TT99 giữa niên độ và không hoạt động liên tục; phụ lục 03-1A, 03-2, 05-1, 05-2, 05-3 và so XML có phụ lục. Không migration. Chưa thử với tệp HTKK thật. Chi tiết: `docs/audit/2026-12-24-backend-tax-group3.md`.

## Ô số, form, bảng, lint, cỡ gói giao diện — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — ô số hai cách hiểu kể cả số âm, tỷ lệ, số giờ, đơn giá ngoại tệ, dán từ Excel; bỏ hết hộp `confirm` của trình duyệt; 71 bảng rộng có vùng cuộn; lint 0; chunk `index` 314 kB. Không migration. Chi tiết: `docs/audit/2026-12-24-input-tables-lint.md`.

## Prompt V13.5: sửa sai theo trạng thái, nhập nhanh, bộ lọc, số mẫu — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — sửa nháp, thu hồi, nhân bản, ngừng dùng danh mục; xem trước lệnh hàng loạt; Enter, dán từ Excel, lưu bộ lọc, tìm không dấu, nhắc nghi trùng; tuổi nợ tách khoản chưa có hạn và đến hạn hôm nay. Không migration. **Chưa làm:** phân bổ chi phí mua vào giá hàng, sửa nháp hóa đơn thay thế hoặc điều chỉnh, lọc OR. Chi tiết và số liệu kiểm thử: `docs/audit/2026-12-24-v13-5-edit-undo-input.md`.

## Phần còn thiếu của prompt V13: ngoại tệ trong kế hoạch tiền, đổi mật khẩu lần đầu, BC01, BC05, BC06, hạn chuyển lỗ — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — hàng chờ thu và kế hoạch tiền tính cả hóa đơn, khế ước ngoại tệ (sửa ba lỗi có từ trước); người dùng mới và người vừa được đặt lại mật khẩu phải tự đổi; mẫu B01a-DN cho báo cáo quý; nhãn báo cáo của tài khoản có ngày áp dụng; in trọn bộ báo cáo tài chính; hạn chuyển lỗ 5 năm đã so với văn bản gốc. Migration `Phase40FirstPassword` (cả hai provider). 156/156 domain; 644/644 tích hợp trên SQLite và 644/644 trên PostgreSQL 16; 155/155 frontend; 85/85 E2E. **Chưa làm:** mẫu B02a, B03a, B09a. Chi tiết: `docs/audit/2026-12-24-v13-remaining.md`.

## Prompt V13.3: số lịch sử hóa đơn, Tổng quan theo niên độ, loại bộ báo cáo, sản xuất nhiều đợt, thanh toán từng phần — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — RS01–RS05 và điểm 6–12 của lần rà V13.2. Nháp thay thế không còn giải phóng lượng của hóa đơn gốc; bộ báo cáo có loại bộ, phần lời và kỳ so sánh riêng, mọi bộ chốt là bản nội bộ. Migration `Phase39ReportPackages` (cả hai provider). 774/774 SQLite, 152/152 frontend, 82/82 E2E. **Chưa làm:** quy trình phát hành báo cáo tài chính. Chi tiết: `docs/audit/2026-12-24-v13-3-fixes.md`.

## Chặn đảo phiếu nhập còn hóa đơn mua — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — phiếu nhập, phiếu trả nhà cung cấp chỉ đảo được sau khi đã đảo các hóa đơn mua đã ghi sổ của phiếu. Không migration. Chi tiết: `docs/audit/2026-12-24-v13-2-fixes.md` mục 6.

## Năm lỗi rà theo prompt V13.2 — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chốt trọn bộ báo cáo phải khớp số đã xem; đảo số dư đầu kỳ không sinh phát sinh hay dòng tiền giả; hóa đơn mua từng phần của phiếu nhập đã ghi sổ; phiếu nhập nháp còn dòng chưa có hóa đơn phải xác nhận; chặn đảo chứng từ là nguồn nguyên giá của thẻ đã ghi tăng. Migration `Phase38InvoiceReceiptValue` (cả hai provider). 744/744 SQLite, 147/147 frontend, 77/77 E2E. Chi tiết và phần chưa sửa: `docs/audit/2026-12-24-v13-2-fixes.md`.

## Bộ TT133, chế độ theo năm tài chính, chuyển chế độ — 23/12/2026

`AWAITING_REAL_DATA_VALIDATION` — mục 12, 15, 16 của prompt V13 (LT20): danh mục tài khoản và mẫu DNN trích từ Công báo, bộ số liệu mẫu chạy ở cả TT133 và TT99, chế độ gắn với năm tài chính, hồ sơ chuyển chế độ có mô phỏng, nạp bộ mẫu theo chế độ. Mẫu ở trạng thái nháp, chờ kế toán trưởng xác minh. Migration `Phase37RegimeChange` (cả hai provider). 730/730 SQLite, 592/592 PostgreSQL 16, 144/144 frontend, 75/75 E2E. Chi tiết `docs/audit/2026-12-23-v13-tt133.md`.

## Hồ sơ thuế, TNDN, TNCN, sổ nghĩa vụ thuế — 23/12/2026

`AWAITING_REAL_DATA_VALIDATION` — phần thuế còn thiếu của prompt V13 (TH03, TH04, TH05, 14.2): danh mục mẫu theo kỳ tính thuế, hồ sơ có soát – duyệt – ghi nhận nộp, bảng tính TNDN và TNCN, sổ nghĩa vụ nối chứng từ nộp, đọc tệp XML để đối chiếu. Mã và công thức mẫu đã so với văn bản gốc, chờ kế toán trưởng xác nhận; không tạo XML để nộp. Migration `Phase36TaxDossiers` (cả hai provider). Domain 138/138; tích hợp 570/570 trên SQLite và 570/570 trên PostgreSQL 16; frontend 139/139; E2E 74/74; build đạt, lint không lỗi. Chi tiết: `docs/audit/2026-12-23-v13-tax.md`.

## Hóa đơn mua ngoại tệ trong hàng chờ thanh toán, cảnh báo tên gần trùng — 24/12/2026

`AWAITING_REAL_DATA_VALIDATION` — hai việc còn sót của prompt V13. Không migration. Chi tiết và số liệu kiểm thử: `docs/audit/2026-12-24-v13-leftovers.md`.

## Prompt V13: hai cách mở ERP, vai trò, phép tính, khóa sổ, báo cáo — 23/12/2026

`AWAITING_REAL_DATA_VALIDATION` — phần của prompt V13 chưa có trong PR 120: mở trực tiếp hoặc bằng tài khoản, vai trò kho / bảo trì vào đúng việc, xem trước khấu hao – ngoại tệ – ghép công nợ – kết chuyển, khóa sổ có lý do từng mục, chốt bộ báo cáo cùng mốc sổ, rà phân loại, thuyết minh bằng lời, tên sản phẩm WATER ACCOUNTING OFFLINE ERP. Sáu migration Phase30–35 (SQLite + PostgreSQL). **Chưa làm tại thời điểm đó:** bộ TT133 và chuyển đổi chế độ, hồ sơ TNDN / TNCN, quy trình duyệt tờ khai, sổ nghĩa vụ thuế, XML; ba ứng dụng HAK tham chiếu chưa đối chiếu; phần Windows chưa chạy thử. Chi tiết, kết quả kiểm thử và các câu chờ kế toán trưởng: `docs/audit/2026-12-23-v13-report.md`.

## Kế thừa dữ liệu giữa các màn, nghiệm thu xuyên phân hệ — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — theo prompt tổng thể: số liệu gắn với đúng điều kiện đã tải (P0-01…07), mở đúng hồ sơ theo ID (P1), chuyển nguồn hợp đồng → đơn → phiếu kho → hóa đơn → thu/chi không gõ lại, lập hóa đơn từng phần, rà 14 nhóm màn hình, kịch bản xuyên kỳ cho hai công ty trùng mã. Không migration, không đổi quyền hay công thức. Kết quả kiểm thử, ma trận và phần tồn đọng: `docs/audit/2026-12-22-data-flow-test-report.md`; bản đồ dữ liệu: `docs/audit/data-flow.md`.

## Thử bộ cài Windows — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — bộ cài chạy thật trên Windows của GitHub Actions (cài mới, cài đè lên bản 20/10 và 22/12, gỡ, cài lại): dữ liệu giữ nguyên từng dòng. Sửa lỗi cài đè chọn thư mục khác làm HAK mở ra trống và lỗi thư mục có dấu tiếng Việt. Chưa thử trên máy của kế toán. Chi tiết: `docs/audit/2026-12-22-installer-test.md`.

## Sửa bốn lỗi kho và giá vốn — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — chặn đảo phiếu xuất chưa tính giá sang tháng khác (BIZ-03), cặp xuất – đảo cùng tháng không còn chặn tính giá tháng sau, BDMT dăm trả nhà cung cấp theo tỷ lệ dòng gốc trong báo cáo tồn (BIZ-07), kiểm kê kho, các màn quá 1.000 phiếu kho. Không migration. Số liệu kiểm thử và chi tiết: `docs/audit/2026-12-22-inventory-fixes.md`.

## SEC-02: quyền xuất dữ liệu và xem lương — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — xuất Excel nay phải được máy chủ cho phép (`POST /api/exports`, quyền `data.export`) và để lại nhật ký; bị từ chối thì không tạo tệp. Hàng chờ trả lương đã kín từ đợt SEC-02b, kiểm lại đúng với mọi vai trò mặc định. Theo quyết định của kế toán trưởng: sổ / công nợ lương theo từng người và tệp CSV chuyển tiền giữ nguyên người xem, người tải. Không migration, không vai trò nào đổi quyền. **611/611 backend** (126 domain + 485 SQLite), **77/77 frontend**, **17/17 E2E**, build đạt, lint không lỗi. CI của PR 109 đạt cả trên PostgreSQL. Chi tiết: `docs/audit/BUG_REGISTER.md` (SEC-02, SEC-02b).

## Đối chiếu GTGT: hóa đơn điều chỉnh có HĐĐT đã hủy / thay thế — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — hóa đơn điều chỉnh còn trong sổ mà HĐĐT của nó đã bị hủy hoặc thay thế nay được báo chênh lệch như hóa đơn thường. Không migration, không đổi giao diện. **610/610 backend** (126 domain + 484 SQLite). Chi tiết: `docs/audit/2026-12-22-review-fixes.md`.

## Nhập lại bảng lương sau khi đảo / hủy — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — theo quyết định của kế toán trưởng, phiên bản bảng lương đã nhận vẫn không dùng lại được sau khi đảo/hủy chứng từ, nhưng nay báo rõ lý do (`VERSION_USED`) ngay ở bước xem trước. Không migration. **611/611 backend** (126 domain + 485 SQLite), **77/77 frontend**, build đạt; chưa chạy PostgreSQL và E2E đợt này. Chi tiết: `docs/audit/2026-12-22-review-fixes.md`.

## Đối chiếu GTGT: hóa đơn điều chỉnh thiếu HĐĐT — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — theo quyết định của kế toán trưởng, hóa đơn điều chỉnh (trả hàng, giảm giá, điều chỉnh tăng) đã ghi sổ mà không có HĐĐT nay được báo chênh lệch như hóa đơn thường. Không migration, không đổi giao diện. **609/609 backend** (126 domain + 483 SQLite). Chi tiết: `docs/audit/2026-12-22-review-fixes.md`.

## Rà soát và sửa lỗi — 22/12/2026

`AWAITING_REAL_DATA_VALIDATION` — sửa 7 nhóm lỗi RV-01…RV-07: lập lại chứng từ sau khi đảo, khế ước vay, đối chiếu ngân hàng tại ngày đã qua, tổng hợp thuế GTGT, sửa nháp; vá cảnh báo critical của vite. Không có migration. **608/608 backend** (126 domain + 482 SQLite), **66/66** test phân hệ đã sửa trên PostgreSQL 16, **77/77 frontend**, **17/17 E2E**, build đạt, lint 0 lỗi/26 cảnh báo, npm audit 0. Chi tiết: `docs/audit/2026-12-22-review-fixes.md`.

## Tích hợp PR và kế hoạch ERP — 18/11/2026

`AWAITING_REAL_DATA_VALIDATION` — hợp nhất 14 PR #62–64, #78, #82–87, #89–92 từ main df1ede0. Bao gồm đóng gói Windows, sao lưu tự động SQLite, DataRoot, mốc ngày CKTM và cập nhật dependency. Xử lý xung đột tài liệu, project .NET, package.json/lockfile; sửa ngày fixture E2E để phù hợp bộ lọc tháng hiện tại.

Kiểm chứng local **601/601 backend** (126 domain + 475 SQLite), **77/77 frontend**, **17/17 E2E**, web build đạt, lint 0 lỗi/26 cảnh báo. npm audit production 0; audit đầy đủ còn 5 cảnh báo high cùng chuỗi picomatch dev tooling, advisory chưa có bản vá phát hành tại thời điểm kiểm tra. Giữ kiểm tra audit hiện hành. Chưa diễn tập bộ cài/đổi nơi lưu trên Windows hoặc khôi phục sang máy doanh nghiệp.

Prompt 8 nhóm và tiêu chí nghiệm thu tại `docs/roadmap/2026-11-18-ERP-UPGRADE-PROMPT.md`; kết quả tích hợp tại `docs/audit/2026-11-18-all-pr-integration.md`. Mẫu pháp lý cần đối chiếu bản gốc/phụ lục và phiên bản áp dụng trước nghiệm thu dữ liệu thực.

## Bổ sung 27/10/2026 — mốc ngày trích trước CKTM

`AWAITING_REAL_DATA_VALIDATION` — trên main df1ede0, lỗi bỏ sót tăng giá đã có sửa và test RebateBase29. Bổ sung lọc ngày hạch toán điều chỉnh theo ngày ước tính khi trích trước, để điều chỉnh ngày sau không làm lệch số trích kỳ trước; preview/quyết toán vẫn nhận hồ sơ đến muộn. Thêm bốn ca RebateCutoff30, gồm đúng ngày/sau ngày và chênh lệch lần trích tiếp theo. Đã đạt **600/600 backend** (126 domain + 474 SQLite), **6/6 ca trọng tâm**, **77/77 frontend**, **17/17 E2E**, build đạt, lint 0 lỗi/25 cảnh báo có sẵn. Chi tiết `docs/audit/2026-10-27-rebate-accrual-cutoff.md`; không sửa sổ/snapshot cũ, chưa đối chiếu PostgreSQL/dữ liệu thật.

## Bổ sung 26/10/2026 — Phase28: CKTM bổ sung/thu hồi và thay thế ngoại tệ

`AWAITING_REAL_DATA_VALIDATION` — code/UI và toàn bộ kiểm thử tự động bản cuối đã đạt. Đã triển khai code/API/UI và migration SQLite/PostgreSQL cho chuỗi run bổ sung/thu hồi, snapshot quyền lợi lũy kế, hash nguồn/phiên bản, ghi sổ đúng tài khoản, giữ lịch sử, kiểm tra ngày và thứ tự đảo/hủy. Đã có kế hoạch/chuyển phân bổ ngoại tệ theo cả nguyên tệ và giá trị ghi sổ, phần thừa chưa phân bổ, không ghi lại dòng tiền/FX; lỗi DB sau phát hành giữ PostError để phục hồi.

Đã đạt **20/20 ca nghiệp vụ mới**, **17/17 E2E trên cùng bộ API binary kiểm thử**, **77/77 frontend**, build đạt, lint không có lỗi. Model cả hai provider khớp migration và sinh SQL PostgreSQL thành công. Backend toàn bộ **561/561** (126 domain + 435 SQLite), gồm 20 ca nghiệp vụ mới; nâng/hạ/nâng phiên bản giữ dữ liệu đạt. Dữ liệu thử độc lập, không dùng DB thật.

Mở CKTM → **Bổ sung / Thu hồi**, hoặc hóa đơn thay thế nháp → **Phân bổ thay thế**. Phạm vi, ví dụ, migration và các trường hợp nâng cao còn chặn: `docs/audit/2026-10-26-rebate-amendments-fx-replacement.md`. Chưa xác nhận PostgreSQL chạy thật, dữ liệu doanh nghiệp hay NCC/chữ ký số thật; không đánh dấu DONE. Nội dung các đợt bên dưới là lịch sử tại thời điểm kiểm tra.

## Bổ sung 26/10/2026 — quyền sở hữu thao tác chờ

`AWAITING_REAL_DATA_VALIDATION`: sửa retry phía web sau main PR #65. Đăng xuất/đổi token không chuyển yêu cầu cũ sang phiên mới; đổi công ty dừng tự gửi; tải lại cùng phiên giữ đúng khóa và nội dung; không lưu yêu cầu chứa mật khẩu/quản trị/sao lưu vào hàng chờ. Có nhắc nhở đối chiếu khi không thể chứng minh quyền replay. Không sửa sổ/migration database.

Kiểm chứng: **77/77 frontend**, **15/15 E2E**, build đạt; lint **0 lỗi, 25 cảnh báo cũ**. Backend **541/541** (126 domain + 415 SQLite), chạy lại toàn bộ đạt. E2E mới chứng minh server đã commit một đối tượng, mất phản hồi, đổi tài khoản và reload vẫn chỉ có một bản ghi. Chi tiết: `docs/audit/2026-10-26-retry-ownership.md`.

Tại đợt retry, CKTM bổ sung/thu hồi và chuyển phân bổ ngoại tệ mới là prompt. Hai phần lõi đã được triển khai ở Phase28 bên trên; các giới hạn nâng cao được ghi rõ, không tính tài liệu thiết kế là tính năng đã hoàn thành. Phần bảng bên dưới giữ các mốc lịch sử.

Cập nhật: 24/10/2026 (rà soát GitHub R01–R06 và các mục kiểm soát nghiệp vụ — xem `docs/audit/BUG_REGISTER.md`, mục "Đợt rà soát 24/10/2026"; trước đó 20/10/2026 rà soát bảo mật/CI; phần chức năng còn ghi theo mốc 14/10/2026, Giai đoạn 3 — Kho, tính giá xuất kho, MT/BDMT dăm gỗ, hóa đơn mua/bán). Chưa chức năng nào đạt **DONE**: chưa đối chiếu dữ liệu thực và chưa có chế độ kế toán TT 99 đã xác minh; tài liệu hướng dẫn người dùng cuối chưa viết.

Trạng thái: `NOT_STARTED` · `DESIGNED` · `IN_PROGRESS` (code + test, thiếu UI hoặc tài liệu) · `AWAITING_REAL_DATA_VALIDATION` (code + UI + test tự động đạt, chờ dữ liệu thực) · `DONE`

| Chức năng | Trạng thái | API | UI | Test tự động | Ghi chú |
|-----------|-----------|-----|----|--------------|---------|
| Tiền decimal, làm tròn, quy đổi; định dạng tiền ở UI không dùng float | AWAITING_REAL_DATA_VALIDATION | ✅ chuỗi | ✅ | ✅ .NET + Node | Chính sách làm tròn cần KTT xác nhận |
| Đăng nhập, phiên, chọn công ty, phân quyền backend; **khóa tạm sau 5 lần sai** (15 phút, cấu hình được); **quản trị người dùng** (tạo, cấp/thu hồi vai trò theo công ty, khóa/mở — khóa thì đóng mọi phiên, đặt lại mật khẩu, không tự khóa mình / quản trị cuối cùng); tự đổi mật khẩu; **đồng bộ quyền mặc định khi nâng cấp** (chỉ thêm, có nhật ký) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (màn hình Quản trị; quản trị hệ thống vào được cả khi chưa có công ty) | ✅ | Chưa sửa được tập quyền của vai trò / tạo vai trò riêng; chưa có xác thực 2 lớp |
| Công ty, năm TC, kỳ; khóa/mở kỳ (chặn khi còn chứng từ chờ ghi sổ) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (tạo công ty: Quản trị; mở năm: Thiết lập; khóa/mở: Kỳ kế toán) | ✅ | |
| Audit log chuỗi băm + **Audit Viewer** (lọc theo ngày, hành động, đối tượng, kết quả; phân trang; kiểm tra chuỗi băm) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Quản trị) | ✅ | Chưa xuất nhật ký ra file |
| Legal Configuration Engine (regime, nguồn pháp lý, chặn Production khi chưa xác minh) | IN_PROGRESS | ✅ | ❌ | ✅ | **Chưa có dữ liệu chế độ TT99 đã xác minh** |
| Danh mục TK (phân cấp, công nợ, loại tiền, chính sách số dư âm): thêm, đổi tên, **ngừng dùng** (chặn khi còn số dư / đang ánh xạ vai trò / còn TK con đang dùng); **vai trò TK** (danh mục chuẩn có mô tả, ánh xạ trên giao diện, đánh dấu vai trò tùy chọn); kho, phương pháp tính giá, vật tư (đo độ khô); mở năm tài chính; tạo công ty (Quản trị) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (màn hình Thiết lập) | ✅ | Đổi TK cấp trên sau khi tạo (chặn vòng lặp, cấp trên phải là TK tổng hợp; chỉ đổi cộng dồn báo cáo) — 15/10 |
| **Nhập từ Excel/CSV**: hệ thống TK (tạo theo thứ tự cấp trên trước, phát hiện vòng lặp), đối tượng (vai trò KH/NCC/NV/KHAC), **số dư đầu kỳ** (theo đối tượng, hạn thanh toán, ngoại tệ có tỷ giá suy ra chính xác) → 1 chứng từ OPB Nháp đi qua gửi duyệt → duyệt → ghi sổ. Đọc .xlsx (zip store/deflate, shared strings, trang đầu theo quan hệ workbook) và CSV (tự nhận ; , tab) ngay trên trình duyệt; tự nhận dòng tiêu đề theo bí danh tiếng Việt không dấu; tệp mẫu .xlsx. Kiểm tra trước (liệt kê mọi lỗi theo dòng), nhập **tất cả hoặc không**; mã đã có thì bỏ qua, không ghi đè. Số tiền: chỉ nhận dấu phân cách rõ nghĩa (1.000 / 1,500 bị từ chối) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Thiết lập → Nhập từ Excel/CSV) | ✅ (15 + 4 test) | Đã thêm (15/10): **danh mục vật tư** và **tồn kho đầu kỳ** (mỗi kho một phiếu nhập NHÁP, Nợ TK kho / Có TK trung gian mà OPB ghi Nợ thay TK hàng tồn → không tính trùng). **TSCĐ/CCDC đầu kỳ** hàng loạt (nguyên giá phân bổ từ dòng Nợ TK tài sản của chứng từ OPB đã ghi sổ, hao mòn lũy kế + số tháng còn lại, khấu hao tiếp từ ngày số dư; CCDC nhập giá trị còn lại). Chưa: .xls 97–2003 |
| Posting Engine: lập/sửa/kiểm tra/gửi/duyệt/trả lại/hủy/ghi sổ/đảo/điều chỉnh | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Đã kiểm thử tay trên UI: SoD, quyền, ghi sổ |
| Bất biến sổ cái và phân bổ (interceptor + trigger SQLite và PL/pgSQL) | IN_PROGRESS | — | — | ✅ SQLite + PostgreSQL | |
| **Posting Rule Engine**: vai trò TK, quy tắc có phiên bản, bộ test bắt buộc trước khi kích hoạt, RULE_MISSING/AMBIGUOUS/UNMAPPED/CONSTRAINT | IN_PROGRESS | ✅ | ❌ màn hình cấu hình | ✅ | UI cấu hình quy tắc chưa làm (hiện qua API/seed) |
| **Chứng từ thu/chi tiền mặt & ngân hàng** (CR/CP/BR/BP) sinh định khoản theo quy tắc | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Chưa in phiếu thu/chi; chưa tạm ứng/hoàn ứng, kiểm kê quỹ |
| Chặn/cảnh báo quỹ âm (kể cả chứng từ lùi ngày) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (thông báo lỗi) | ✅ | |
| Chuyển tiền nội bộ không qua doanh thu/chi phí | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | |
| **Công nợ: SettlementAllocation** (thanh toán một phần/nhiều lần, một phiếu nhiều hóa đơn, ứng trước, bù trừ FIFO, hủy phân bổ, đảo chứng từ tự giải phóng phân bổ) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (chọn hóa đơn khi thu/chi, bù trừ tự động) | ✅ | Chưa có UI phân bổ tay/hủy phân bổ; chưa công nợ ngoại tệ; chưa biên bản đối chiếu công nợ |
| Tuổi nợ, đối chiếu sổ chi tiết công nợ ↔ sổ cái (ReconcileSubledger) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | |
| Kết chuyển cuối kỳ theo bộ quy tắc có phiên bản, idempotent | IN_PROGRESS | ✅ | ✅ tạo bút toán | ✅ | Chưa có UI cấu hình bộ quy tắc; **không seed quy tắc pháp lý** |
| BCĐPS (**cộng dồn TK tổng hợp** từng cột, tổng chỉ tính TK chi tiết), **Sổ Nhật ký chung**, Sổ chi tiết TK / Sổ quỹ (TK đối ứng, số dư lũy kế); **xuất Excel .xlsx** (tự tạo, số giữ đúng giá trị thập phân, đã mở thử bằng Excel thật) cho BCĐPS, sổ chi tiết, nhật ký chung, tuổi nợ | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ (.NET + Node: CRC32, zip, nội dung sheet) | Chưa in PDF / mẫu sổ theo chế độ (chờ TT99); các màn hình khác chưa có nút xuất Excel |
| JSON Exchange journal-voucher | IN_PROGRESS | ✅ | ❌ JSON Exchange Center | ✅ | Chưa export, conflict queue UI, DPAPI; khóa trao đổi đã quản trị được (màn hình Lương) |
| **Lệnh thanh toán (UNC)** 6 trạng thái tách biệt; hủy chỉ trước khi NH thực hiện; bút toán chỉ sinh sau khi NH thực hiện; đảo chứng từ → lệnh về “NH đã thực hiện”, lập lại chứng từ không thể trùng | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Chưa xuất file UNC theo mẫu ngân hàng; chưa phân quyền hạn mức duyệt |
| **Nhập sao kê & đối chiếu**: kiểm tra số dư đầu + phát sinh = cuối, liên tục với sao kê trước, chống trùng file/mã GD; tự khớp theo mã GD/số tiền/ngày; nhiều ứng viên → hàng chờ xác nhận; báo cáo chênh lệch chưa giải thích | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (CSV dán vào) | ✅ | Chưa đọc trực tiếp file Excel/MT940 của từng ngân hàng; sao kê ngoại tệ chưa hỗ trợ |
| **Kho**: kho, vật tư, phiếu nhập/xuất/điều chuyển; sổ kho bất biến (số lượng) + giá trị tách riêng; chặn xuất âm, chặn ghi sổ lùi ngày, tách người lập/người ghi sổ | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Chưa có đơn vị tính quy đổi, lô, vị trí |
| **Tính giá xuất kho theo kho** (đã xác nhận với doanh nghiệp): FIFO, bình quân tức thời, bình quân cuối tháng (chạy tính giá, hủy/tính lại theo thứ tự kỳ) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ unit + integration | Đổi phương pháp chỉ từ đầu năm tài chính, không hồi tố **[CẦN XÁC MINH căn cứ TT99]**; chưa hỗ trợ điều chuyển xuất từ kho bình quân tháng |
| Đối chiếu sổ kho ↔ sổ cái TK tồn kho; NXT, thẻ kho | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Trước khi tính giá tháng, “Tồn cuối GT” chưa trừ phiếu xuất chờ tính giá (có cột “Chờ tính giá” báo kèm) |
| **Hóa đơn mua / bán** gắn dòng phiếu kho (một hóa đơn nhiều phiếu, một dòng phiếu nhiều hóa đơn theo số lượng), giá theo số lượng hoặc **theo BDMT** (doanh nghiệp xác nhận), ngoại tệ + tỷ giá, thuế GTGT theo dòng; tách ngày hóa đơn / ngày nhập-xuất / ngày hạch toán; chống trùng hóa đơn và chống lập hóa đơn vượt số đã giao (không ghi trùng doanh thu); hàng về chưa có hóa đơn (GRNI), hàng đã giao chưa lập hóa đơn | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Chưa có hóa đơn thay thế, điều chỉnh phía mua (trả lại/giảm giá hàng mua); chênh lệch giá giữa phiếu nhập đã ghi sổ và hóa đơn: **phần còn trong kho điều chỉnh tồn kho, phần đã xuất điều chỉnh giá vốn** (doanh nghiệp xác nhận 15/10/2026) — hệ thống cảnh báo và chỉ ghi sổ khi người ghi sổ xác nhận; FIFO theo đúng lô của phiếu nhập, bình quân theo min(SL phiếu, tồn hiện tại); **hàng mua trả lại** (phiếu xuất trả NCC theo giá vốn, HĐ trả hàng Nợ phải trả / Có GRNI theo giá vốn / Có thuế, chênh lệch giá mua – giá vốn vào giá vốn **[CẦN XÁC MINH]**) và **giảm giá / tăng giá hàng mua** (phần còn tồn → tồn kho, phần đã xuất → giá vốn; dịch vụ → TK chi phí gốc), tự tất toán công nợ HĐ gốc; đảo hóa đơn mua bù trừ cả điều chỉnh giá trị kho; thuế suất là cấu hình [CẦN XÁC MINH]; bút toán ngoại tệ chỉ lưu giá trị VND |
| **Đơn mua / đơn bán**: lập → xác nhận (người khác) → đóng/hủy; phiếu kho theo dòng đơn (đúng loại, đối tượng, vật tư; chặn giao vượt quá dung sai % của đơn); hóa đơn kế thừa liên kết đơn; báo cáo tiến độ đơn: đặt / đã nhận-giao (MT, BDMT) / phiếu nháp / đã lập HĐ / trả lại / còn lại + hóa đơn đã thu-trả; hủy phiếu kho nháp | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Chưa có giá hợp đồng tự điền vào hóa đơn, chưa phân bổ thanh toán theo đơn khi một hóa đơn gồm nhiều đơn |
| **Điều chỉnh sau bán**: hàng bán bị trả lại (phiếu nhập trả lại định giá theo giá vốn gốc, đo độ khô khi nhập, HĐ trả hàng theo BDMT đo lại, tự bù trừ công nợ HĐ gốc), giảm giá/chiết khấu (không vượt giá trị dòng gốc), điều chỉnh tăng | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | Tỷ giá dùng tỷ giá HĐ gốc [CẦN XÁC MINH]; hình thức HĐĐT điều chỉnh [CẦN XÁC MINH] |
| **Dăm gỗ MT/BDMT** (doanh nghiệp xác nhận): BDMT = MT × độ khô % ÷ 100; đo khi nhập và đo ở tàu khi xuất, chứng từ xuất bắt buộc là chứng thư; kết quả đo nhập sau khi ghi sổ, thay thế có lý do (giữ lịch sử); báo cáo tồn MT/BDMT, dòng chờ chứng thư; không tự hạch toán chênh lệch BDMT | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ unit + integration | Đã xác nhận: làm tròn độ khô 2 / BDMT 3 chữ số; giá vốn theo MT, giá mua/bán theo BDMT; sổ kho giữ MT phiếu, MT chứng thư chỉ dùng tính BDMT |
| Sở hữu hàng hóa: giữ hộ, mượn, cho mượn, trả mượn | DESIGNED | | | | GĐ3 đợt sau |
| **Thuế GTGT – đối chiếu 3 nguồn**: nhập dữ liệu HĐĐT (JSON trung tính, chống nhập trùng file, ghi nhận đổi trạng thái hủy/thay thế, dữ liệu gốc bất biến); bảng kê vào/ra từ sổ theo thuế suất (trả hàng/giảm giá ghi âm); đối chiếu HĐĐT ↔ sổ ↔ số đã kê khai: chưa ghi sổ, không có HĐĐT, lệch tiền, lệch thuế, lệch kỳ, HĐ đã hủy vẫn ghi sổ, thiếu MST, lệch tờ khai — mỗi dòng có hướng xử lý; số thuế dự thảo từ sổ; ghi nhận số đã kê khai + đánh dấu đã nộp (khóa) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ | **Không lập tờ khai chính thức**; đọc XML HĐĐT (19/10/2026, trình duyệt, xem trước trước khi nhập; **chưa kiểm chứng trên tệp thật**), chưa có mẫu tờ khai [CẦN XÁC MINH]; kỳ kê khai theo ngày hạch toán |
| **Chiết khấu** (docs/10 mục 9ai): CKTM ghi trên hóa đơn (% hoặc số tiền; số tiền hàng là số sau chiết khấu; trả lại mang theo chiết khấu gốc), CKTM sau bán có loại (chiết khấu thương mại / giảm giá hàng) + vai trò `SALES_TRADE_DISCOUNT`, **thỏa thuận chiết khấu theo doanh số** (bậc, xem tính, quyết toán thành hóa đơn điều chỉnh nháp từng hóa đơn gốc, kể cả hóa đơn ngoại tệ; hủy quyết toán), báo cáo chiết khấu; chiết khấu thanh toán giữ nguyên | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Hóa đơn, Chiết khấu thương mại, Chiết khấu thanh toán) | ✅ SQLite + PostgreSQL + e2e | Chiết khấu thanh toán chỉ hóa đơn tiền hạch toán; mã TK mẫu theo TT200 [CẦN XÁC MINH khi sang TT99] |
| **Hóa đơn điện tử phát hành từ ERP** (docs/12 mục 8): cổng nhà cung cấp (`None` / `Simulated`), outbox, gọi nhà cung cấp ngoài giao dịch DB, ghi sổ tự động bằng số thật, hóa đơn gốc / điều chỉnh / thay thế (đảo gốc + ghi mới cùng giao dịch) / điều chỉnh thông tin, thông báo sai sót 04/SS, bất biến 2 tầng (interceptor + trigger SQLite/PostgreSQL), dịch vụ nền gửi lại, đối soát ghép cả hóa đơn điều chỉnh, bảng kiểm đóng kỳ `EINVOICE_PENDING`, **hóa đơn mua: gợi ý + tạo nháp điều chỉnh từ hóa đơn của nhà cung cấp** | IN_PROGRESS | ✅ | ✅ (Hóa đơn điện tử ở Bán hàng và Mua hàng) | ✅ SQLite + PostgreSQL + e2e (nhà cung cấp GIẢ LẬP) | **Chưa có bộ chuyển đổi nhà cung cấp thật, ký số, webhook trạng thái, lược đồ XML chính thức; danh mục ca sai sót do KTT xác minh** |
| Danh mục đối tượng: thêm, sửa tên/MST, ngừng dùng; cập nhật thông tin công ty (tên, MST) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (đối tượng) | ✅ | Chưa import Excel danh mục |
| **TSCĐ & CCDC**: thẻ tài sản lấy nguyên giá từ bút toán đã ghi sổ (chia một dòng cho nhiều thẻ, chặn gán vượt / dòng đã đảo), ghi tăng tách người lập, khấu hao/phân bổ đường thẳng theo mục tiêu lũy kế (tròn tháng hoặc theo ngày), tài sản chuyển từ hệ thống cũ (hao mòn đầu + số tháng còn lại), chạy khấu hao theo thứ tự kỳ + hủy lần gần nhất, ghi giảm (khấu hao tháng giảm, giá trị còn lại vào TK chọn) + hủy ghi giảm, kế hoạch khấu hao từng tháng, đối chiếu sổ tài sản ↔ sổ cái | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ unit + integration (SQLite + PostgreSQL) | Cách tính tháng đầu/cuối và phương pháp **[CẦN XÁC MINH căn cứ pháp lý]**; chưa có số dư giảm dần / theo sản lượng, đánh giá lại / nâng cấp nguyên giá, phân bổ chi phí cho nhiều bộ phận, thẻ TSCĐ in theo mẫu |
| **Ngoại tệ**: số dư nguyên tệ / quy đổi / tỷ giá ghi sổ theo TK – đối tượng – loại tiền; đánh giá lại cuối kỳ khoản mục tiền tệ không theo dõi công nợ (tỷ giá riêng cho số dư Nợ / Có, lưu nguồn tỷ giá), xử lý số quy đổi còn sót khi nguyên tệ = 0, chênh lệch vào TK vai trò FX_REVALUATION; hủy lần gần nhất. **Công nợ gốc ngoại tệ**: hóa đơn ngoại tệ ghi công nợ bằng nguyên tệ, phân bổ theo nguyên tệ, thanh toán theo giá trị ghi sổ + lãi/lỗ tỷ giá đã thực hiện (chức năng Thu/chi ngoại tệ theo hóa đơn), đánh giá lại theo từng khoản mở | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ unit + integration (SQLite + PostgreSQL) | Chưa có bảng tỷ giá; tỷ giá xuất quỹ ngoại tệ bình quân/đích danh chưa tự tính; hóa đơn điều chỉnh ngoại tệ chỉ tự tất toán khi giá trị ghi sổ còn khớp; chính sách tỷ giá **[CẦN XÁC MINH căn cứ TT99]** |
| **Vay**: khế ước (duyệt tách người lập, bất biến sau duyệt), lãi suất thả nổi theo ngày hiệu lực, gắn giải ngân/trả nợ từ bút toán đã ghi sổ, trích lãi theo kỳ (dư nợ từng ngày, thực tế/365 hoặc /360, làm tròn một lần mỗi kỳ) + hủy lần gần nhất, vay ngoại tệ (lãi theo nguyên tệ, quy đổi theo tỷ giá nhập), tất toán, sổ theo dõi vay + cờ đến hạn ≤ 12 tháng, đối chiếu sổ cái | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ unit + integration (SQLite + PostgreSQL) | Quy ước ngày tính lãi và phân loại ngắn/dài hạn **[CẦN XÁC MINH]**; chưa có lịch trả nợ dự kiến, phí vay, lãi phạt; vốn chủ sở hữu chỉ theo dõi trên sổ cái |
| **Lương — nhận bảng lương JSON**: gói ký HMAC theo schema payroll 1.0, xem trước / nhập, kiểm tra từng nhân viên (danh mục, vai trò Nhân viên, gộp − khấu trừ = thực lĩnh), chống trùng / xung đột phiên bản, một chứng từ nháp theo vai trò PAYROLL_*, thực lĩnh là khoản phải trả theo từng người, bảng lương bất biến, tổng hợp theo nhân viên (thuế TNCN đã khấu trừ); **quản trị khóa trao đổi** (tạo một lần, ngừng dùng) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ integration (SQLite + PostgreSQL) | HAK không tính lương/bảo hiểm/thuế (phần mềm lương tính, tỷ lệ pháp lý [CẦN XÁC MINH]); chưa có mẫu bảng lương in, chưa xuất dữ liệu quyết toán TNCN; khóa trao đổi mã hóa AES-256-GCM khi lưu bằng khóa chủ ngoài CSDL (20/10/2026; tự nâng cấp khóa cũ; chưa thử tay trên máy thật) |
| **Giá thành sản xuất**: đối tượng tính giá thành (thành phẩm + TK dở dang riêng + giá kế hoạch), nhập thành phẩm theo giá kế hoạch, cuối kỳ tính giá thành thực tế từ số dư dở dang − dở dang cuối kỳ, chênh lệch phân bổ theo phiếu nhập (còn tồn → tồn kho, đã xuất → giá vốn), xem trước, hủy lần gần nhất | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ integration (SQLite + PostgreSQL) | Phương pháp đánh giá dở dang **[CẦN XÁC MINH]**; chưa có nhiều sản phẩm/ sản phẩm phụ trên một TK dở dang, định mức, phân bổ chi phí chung theo tiêu thức |
| **Chế độ LAN – PostgreSQL**: migration riêng, numeric(19,4)/(18,6), trigger bất biến PL/pgSQL; API chọn `Hak:Provider=PostgreSQL` + `ConnectionStrings:Hak` (biến môi trường, không log mật khẩu, Production bắt buộc SSL); ghi tuần tự bằng khóa tư vấn `pg_advisory_xact_lock` (như BEGIN IMMEDIATE của SQLite), đọc song song, tự chạy lại khi deadlock | IN_PROGRESS | ✅ | — | ✅ toàn bộ test tích hợp trên PostgreSQL 18.6 + test 8 người ghi sổ đồng thời + luồng API qua HTTP ở chế độ PostgreSQL | Chưa có bộ cài máy chủ / hướng dẫn cấu hình LAN, sao lưu PostgreSQL, Sync Engine |
| **Chu trình Cung ứng → Thanh toán** (docs/10): hàng chờ theo ngày đáo hạn, chấp nhận thanh toán (không ghi Nhật ký), bàn giao sang thanh toán, tự tạo lệnh Nháp khi có TK ngân hàng mặc định (vai trò BANK_PAYMENT_DEFAULT), từ chối/rút, “đã thanh toán” suy ra từ sổ | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (màn Mua hàng → Thanh toán) | ✅ 2 test tích hợp; thử tay trên trình duyệt 19/10 | Chưa: yêu cầu mua hàng, biên bản kiểm nghiệm, xếp hạng NCC; chưa thử PostgreSQL ngoài CI |
| **Chu trình doanh thu — kiểm soát đầu vào** (docs/10 mục 9b): danh mục KH/hàng hóa theo tệp (địa chỉ, SĐT, email, hạn mức tín dụng, điều kiện TT; giá bán, thuế, tồn tối thiểu, số lượng đặt tối ưu), kiểm tra tín dụng + tồn kho khi xác nhận đơn bán (vượt hạn mức cần quyền credit.override + lý do, ghi nhật ký; thiếu tồn không chặn), danh mục cần đặt hàng | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ 2 test tích hợp; thử tay trên trình duyệt 19/10 | Chưa: lệnh bán hàng, phiếu giao hàng/vận đơn, hóa đơn tự điền giá, báo cáo bán hàng/thu tiền; đơn ngoại tệ chưa so hạn mức |
| **Chu trình doanh thu** (docs/10 mục 9c): lệnh bán hàng (in 4 liên), phiếu giao hàng + vận đơn (sinh phiếu xuất kho Nháp, in 4 liên), lập hóa đơn từ phiếu giao hàng (tự điền giá, thuế, hạn thanh toán), hàng chờ thu tiền theo ngày đáo hạn → phiếu thu mở sẵn, phân tích tiêu thụ và báo cáo thu tiền | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (màn Bán hàng → Thu tiền) | ✅ 1 test tích hợp; thử tay trên trình duyệt 19/10 | Chưa: giá vốn theo mặt hàng, biên bản/phê duyệt trả hàng, thông báo nợ quá hạn, xóa nợ; đơn ngoại tệ |
| **Chu trình cung ứng — kiểm nghiệm và đối chiếu** (docs/10 mục 9d): biên bản kiểm nghiệm (in), đối chiếu hóa đơn ↔ đơn ↔ phiếu nhập ↔ biên bản, chặn chấp nhận thanh toán khi lệch số lượng đạt hoặc đơn giá (xác nhận kèm lý do, ghi nhật ký), menu theo chu trình | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ 1 test tích hợp; thử tay trên trình duyệt 19/10 | Chưa: xếp hạng/phê duyệt NCC, chiết khấu thanh toán, kế hoạch tiền |
| **Kế hoạch tiền theo ngày đáo hạn + thông báo nợ quá hạn** (docs/10 mục 9e): dự báo thu/chi theo tuần từ hạn thanh toán hóa đơn bán/mua, số dư tiền lũy kế, cảnh báo âm; in thông báo nợ quá hạn theo khách | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Tổng quan; Bán hàng → Thu tiền) | ✅ 1 test tích hợp; thử tay 19/10 | Hóa đơn ngoại tệ chưa vào kế hoạch; chưa gửi thông báo qua email |
| **Duyệt + xếp hạng nhà cung cấp, đơn mua nháp từ danh mục cần đặt** (docs/10 mục 9f): trạng thái Đã duyệt/Chờ duyệt/Bị chặn (bật theo công ty), chặn đặt hàng cho NCC chưa duyệt, điểm uy tín từ kiểm nghiệm + giao đúng hạn | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Mua hàng → Thanh toán) | ✅ 1 test tích hợp; chưa thử tay trên trình duyệt | Trọng số điểm (60/40) và ngưỡng hạng là đề xuất, chờ chị xác nhận |
| **Giá vốn / lãi gộp trong phân tích tiêu thụ + hàng chờ trả lương → lệnh thanh toán lương Nháp** (docs/10 mục 9g) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Bán hàng → Báo cáo; Lương) | ✅ 1 test mới + mở rộng 1 test; chưa thử tay | Giá vốn thiếu khi chưa chạy tính giá cuối tháng; sự kiện PAYROLL_PAYMENT cần kế toán khai báo quy tắc; thiếu STK nhận của nhân viên |
| **Chu trình quản lý TSCĐ / CCDC** (docs/10 mục 9h): đề nghị mua sắm có duyệt, gắn thẻ vào đề nghị, bàn giao / điều chuyển có lịch sử, kiểm kê tài sản, dải khâu; menu chuyển sang nhóm Tài chính | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Tài sản / CCDC) | ✅ 1 test tích hợp; thử tay 19/10 | Chưa có in biên bản kiểm kê / bàn giao; chưa có đề nghị sửa chữa – nâng cấp |
| **Họ tên người giao/nhận và đơn vị, địa chỉ trên chứng từ** (docs/10 mục 9i, theo bài Nguyễn Mạnh Toàn 2011) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Thu / Chi tiền, in phiếu) | ✅ mở rộng 1 test | Chưa có cột lũy kế từ đầu năm trên bảng cân đối phát sinh |
| **Giao diện ô ứng dụng + thanh trạng thái chứng từ** (docs/10 mục 9j) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Tổng quan, Chứng từ) | ✅ 1 test tích hợp (việc chờ); thử tay 19/10 | Chưa có nút thông minh, danh sách – biểu mẫu hai khung, kanban |
| **Chu trình sản xuất: định mức, tổ xưởng, lệnh sản xuất, báo công, giá thành lệnh** (docs/10 mục 9j, theo tài liệu thiết kế chị gửi) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Sản xuất) | ✅ 1 test tích hợp đủ luồng; thử tay 19/10 | Vai trò PROD_LABOR_APPLIED / PROD_OVERHEAD_APPLIED cần ánh xạ; chưa có MRP tự động, kiểm tra chất lượng, dở dang cuối kỳ theo lệnh, quy trình riêng của dăm |
| **Lịch trả nợ vay + đưa vào kế hoạch tiền** (docs/10 mục 9j, theo tài liệu thiết kế chu trình tài chính) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Vay, Tổng quan) | ✅ 1 test tích hợp; thử tay 19/10 | Chưa có vốn góp / cổ tức; lãi kỳ coi là đã trả cùng gốc; chưa có khoản vay sắp giải ngân và chi lương trong kế hoạch tiền |
| **Khung giao diện theo mẫu (phân hệ, tab Quy trình, Thêm nhanh, Số dư ban đầu) + Phân tích tài chính** (docs/10 mục 9k) | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ | ✅ 1 test miền + 1 test tích hợp; thử tay 19/10 | Chỉ số tính từ mẫu B01/B02 chưa xác minh; chưa có biểu đồ doanh thu – chi phí theo tháng, tiêu chuẩn tham chiếu |
| Chế độ LAN, Sync Engine, đa công ty hợp nhất | DESIGNED | | | | GĐ5 |
| Report Engine + BCTC | DESIGNED | | | | GĐ6 — chờ Phụ lục IV đã xác minh |
| RECON đối chiếu dữ liệu thực | DESIGNED | | | | GĐ7 — chờ dữ liệu thực |
| Performance benchmark | NOT_STARTED | | | | Chưa đo, không công bố |
| **Sao lưu / khôi phục mã hóa** (SQLite): ảnh chụp trực tuyến, AES-256-GCM theo khối, khóa PBKDF2-SHA256 600.000 vòng, phát hiện sai mật khẩu / sửa đổi / cắt cụt / sửa phần đầu; kiểm tra = SHA-256 + PRAGMA integrity_check + chuỗi nhật ký mọi công ty; khôi phục ra file mới (không ghi đè dữ liệu đang chạy); chỉ quản trị hệ thống; có nhật ký | AWAITING_REAL_DATA_VALIDATION | ✅ | ✅ (Quản trị) | ✅ | Chưa lịch sao lưu tự động, chưa chép ra ổ ngoài/đám mây; chế độ PostgreSQL dùng pg_dump (chưa có hướng dẫn vận hành) |
| Tauri desktop shell, Installer MSI/EXE | NOT_STARTED | | | | Máy chưa có Rust/Cargo |
| CI GitHub Actions (backend SQLite + backend PostgreSQL + frontend, ubuntu) | IN_PROGRESS | | | | Đã sửa 19/10/2026 (trước: windows, không có job PG); **chưa xác nhận chạy xanh trên GitHub** |
| Môi trường: Rust 1.99 (rustup, người dùng), Git 2.56 portable, PostgreSQL 18.6 portable (127.0.0.1:5433) | — | | | | Rust MSVC cần thêm bộ “Desktop development with C++” của VS Build Tools (cần quyền admin) trước khi build Tauri |

## Kiểm thử tay 19/10/2026 (trình duyệt tự động, dữ liệu thử `dev-seed`, SQLite, Linux)

Chạy đúng, không lỗi console: màn Tổng quan (số khớp chéo với sổ), sao chép chứng từ, dòng cân đối, tạo → sửa (giữ liên kết hóa đơn) → in phiếu thu, duyệt/ghi sổ hàng loạt (chặn đúng người duyệt ≠ người lập), ghép tay + hủy phân bổ công nợ, biên bản đối chiếu công nợ, kiểm kê kho (lập phiếu xuất thiếu, in biên bản), chi tiết + in phiếu kho, nhập XML hóa đơn (tệp đúng nhập được, tệp lệch tổng bị từ chối), BCĐPS → sổ chi tiết, xuất Excel, in bản chính thức. **Chưa xem bản in ra giấy/PDF; chưa thử trên PostgreSQL và dữ liệu thật; XML dùng tệp tự soạn, chưa phải tệp nhà cung cấp HĐĐT.**

## Kết quả test gần nhất (chạy thật trên máy này, 14/10/2026)

- **CI GitHub 20/10/2026 (lần chạy #172, nhánh ccr-cac32296-dbzjjq): xanh cả ba job** — backend SQLite: 86 unit + 178 tích hợp đạt; backend-postgres: toàn bộ test tích hợp đạt; frontend: audit/test/build đạt. Quét lỗ hổng NuGet: không gói nào có lỗ hổng. Các số liệu cũ ở các dòng dưới là mốc 14–16/10. Rà soát 20/10: siết AllowedHosts, header bảo mật mọi chế độ, HSTS Production, giới hạn đăng nhập 30 lần/phút/IP, CI có cache + quét lỗ hổng + Dependabot; mã hóa khóa trao đổi khi lưu (SecretProtector). Đối chiếu ngân hàng đã đúng quyết định 16/10: không mã GD thì chỉ chờ xác nhận tay (mục 7 phần Giới hạn đã lỗi thời).
- `dotnet test`: **256/256 đạt** (84 unit + 172 integration, gồm test API qua HTTP và test ghi sổ đồng thời). PostgreSQL: 143/143 tích hợp đạt (trước khi thêm test cộng dồn).
- `dotnet test tests\Hak.Integration.Tests` với `HAK_TEST_PG` (PostgreSQL 18.6, 127.0.0.1:5433, 15/10/2026): **123/123 đạt** sau khi thêm TSCĐ, ngoại tệ, công nợ ngoại tệ (13 phút 44 giây; mỗi test một DB `hak_test_*` tạo/xóa, sau khi chạy không còn DB nào sót).
- `npm --prefix web test`: **12/12 đạt** (thêm CRC32 / zip / xlsx; đọc xlsx store+deflate, CSV) (định dạng, phân tích tiền và tỷ giá, cộng tiền chính xác, ngày theo giờ máy).
- `npm --prefix web run build`: type-check TypeScript + build thành công.
- Kiểm thử tay trên trình duyệt (API Development + dữ liệu seed): đăng nhập → lập phiếu thu chọn hóa đơn → gửi duyệt → người không có quyền bấm Duyệt bị backend từ chối (403) → KTT duyệt, ghi sổ → Công nợ còn 9.000.000, sổ chi tiết khớp sổ cái → BCĐPS cân. Phát hiện và đã sửa 1 lỗi UI (đăng xuất không xóa công ty đang chọn).
- Kiểm thử tay luồng ngân hàng (DB dev mới): kế toán lập UNC → KTT duyệt → kế toán ghi nhận gửi NH và NH thực hiện (sinh báo Nợ nháp) → KTT duyệt, ghi sổ (UNC “Đã hạch toán”) → nhập sao kê 2 dòng → tự khớp khoản chi theo mã GD (điểm 100), phí NH 25.000 nằm ở “chỉ có trên sao kê”, chênh lệch chưa giải thích = 0 → UNC “Đã đối chiếu sao kê”.
- Kiểm thử tay luồng kho bình quân cuối tháng (DB dev mới): kế toán lập 2 phiếu nhập (10 tấn = 1.000.000; 10 tấn = 1.600.000) và 2 phiếu xuất (4 + 6 tấn) → KTT ghi sổ → NXT báo 10 tấn chờ tính giá, sổ kho khớp sổ cái → tính giá tháng 10: xuất 10 tấn = 1.300.000 (130.000/tấn), tồn 10 tấn = 1.300.000, sổ kho khớp sổ cái.
- Kiểm thử tay MT/BDMT (DB dev mới): nhập 100 MT, đo khi nhập 52,35% → 52,35 BDMT; xuất tàu 60 MT, chứng thư CT-2026-0456 ghi 59,2 MT × 55,5% → 32,856 BDMT; tồn 40 MT / 19,494 BDMT; lịch sử hiển thị chênh lệch MT phiếu (60) và MT chứng thư (59,2).
- Kiểm thử tay bán xuất khẩu (DB dev mới): nhập 100 MT = 150.000.000, xuất 60 MT (giá vốn bình quân 90.000.000), chứng thư 59,2 MT × 55,5% = 32,856 BDMT → hóa đơn USD 180/BDMT, tỷ giá 25.000 → doanh thu 147.852.000, BCĐPS cân.
- Kiểm thử tay hàng bán bị trả lại (DB dev mới): bán 33,3 BDMT × 4.000.000 + VAT 8% → khách trả 10 MT, phiếu nhập trả lại tự định giá 15.000.000 (giá vốn gốc), đo 50% → 5 BDMT → HĐ trả hàng 20.000.000 + 1.600.000 → giá vốn 75.000.000, tồn kho 75.000.000, phải thu 137.256.000, BCĐPS cân. Phát hiện và đã sửa 1 lỗi: danh sách “chờ kết quả đo” không hiện phiếu nhập nháp (cần đo trước khi định giá) — đã có test hồi quy.
- Kiểm thử tay đơn bán (DB dev mới): đơn 100 MT dung sai 5% → KTT xác nhận → phiếu xuất 110 MT theo đơn bị chặn (OVER_DELIVERED, giới hạn 105) → xuất 60 MT ghi sổ → tiến độ đơn: đã giao 60, còn 40.
- Kiểm thử tay thuế GTGT (DB dev mới): HĐ mua dịch vụ 10.000.000 + 10% của NCC chưa có MST → nhập HĐĐT 2 hóa đơn → đối chiếu báo “thiếu MST” + 2 “có HĐĐT chưa ghi sổ” → bổ sung MST ở Danh mục đối tượng → đối chiếu lại: 1 khớp, còn 1 HĐĐT chưa ghi sổ.

- Kiểm thử tay TSCĐ (DB dev mới, 15/10/2026): kế toán lập thẻ máy xúc, chọn bút toán mua 120.000.000 (tự điền số còn chưa gán) → tự bấm Ghi tăng bị chặn SOD_VIOLATION → KTT ghi tăng → chạy khấu hao kỳ 10 (tròn tháng): 2.000.000, sổ tài sản khớp sổ cái (FA 120.000.000, hao mòn −2.000.000) → ghi giảm trong kỳ đã chạy khấu hao bị chặn PERIOD_DEPRECIATED. Phát hiện và đã sửa: (1) ngày mặc định trên mọi màn hình lấy theo UTC nên trước 7 giờ sáng hiện ngày hôm trước — đổi sang ngày theo giờ máy; (2) kỳ chạy khấu hao mặc định là tháng 1 dù tài sản bắt đầu tháng 10 (dễ tạo lần chạy rỗng) — nay mặc định kỳ chứa ngày bắt đầu khấu hao sớm nhất.

- Kiểm thử tay ngoại tệ (DB dev mới): số dư BANKUSD 1.000 USD / 25.000.000 / tỷ giá 25.000 → nhập tỷ giá dạng "25.300" + nguồn → đánh giá lại: 25.300.000, tỷ giá ghi sổ 25.300, lần đánh giá hiển thị có nút Hủy. Phát hiện qua test tự động và đã sửa: đảo chứng từ đánh giá lại bị từ chối vì dòng chỉ mang mã loại tiền — nay chứng từ đảo được phép mang dòng đối xứng.
- Kiểm thử tay công nợ ngoại tệ (DB dev mới): hóa đơn KH01 1.000 USD / 25.000.000 → Ngoại tệ → Thu/chi theo hóa đơn: chọn hóa đơn, thu 400 USD tỷ giá "25.200" → xem trước: tiền 10.080.000, giá trị ghi sổ 10.000.000, lãi tỷ giá đã thực hiện 80.000 → lập nháp GJ2026-000005 → gửi duyệt, KTT duyệt + ghi sổ → khoản mở còn 600 USD / 15.000.000. Phát hiện và đã sửa: số tiền trả qua API giữ số 0 thừa (PostgreSQL trả 0.0000) làm các phép so sánh "= 0" trên giao diện sai — nay API luôn trả dạng chuẩn.
- Kiểm thử tay vay (DB dev mới): kế toán lập khế ước KU-2026-01 (2 tỷ, lãi "9,5"%/năm) trên màn hình Vay → KTT duyệt → gắn chứng từ giải ngân 1 tỷ ngày 15/10 → trích lãi kỳ 10: 4.424.658 (17 ngày × 1 tỷ × 9,5% ÷ 365) → sổ theo dõi: dư nợ 1 tỷ, đến hạn ≤ 12 tháng; đối chiếu sổ cái chênh 0. Test vay/ngoại tệ/công nợ trên PostgreSQL: 16/16 đạt.
- Điều chỉnh hàng mua (15/10/2026): kiểm thử tự động (trả hàng kho bình quân tức thời, giảm giá khi đã xuất 40%, đảo hóa đơn giảm giá); **chưa kiểm thử tay trên giao diện** (dữ liệu thử chưa có hóa đơn mua). Phát hiện và đã sửa lỗi có từ trước: đảo hóa đơn mua có chênh lệch giá làm sổ kho lệch sổ cái (điều chỉnh giá trị kho không được bù trừ) — có test hồi quy.
- Kiểm thử tay lương (DB dev mới): KTT tạo khóa HRM/2026-10 trên màn hình Lương (khóa hiển thị một lần, danh sách không lộ khóa) → một chương trình Node.js độc lập đóng vai phần mềm lương: tự cấp khóa, ký gói 2 nhân viên → xem trước VALID (gộp 30.000.000, thực lĩnh 25.750.000) → nhập: chứng từ nháp GJ2026-000006 → màn hình Lương hiển thị bảng lương BL-2026-10. Phát hiện và đã sửa: chưa có cách đăng ký khóa trao đổi ngoài test (JSON Exchange không dùng được thực tế); trạng thái chứng từ hiển thị tiếng Anh. Test lương + JSON trên PostgreSQL: 21/21 đạt.
- Chế độ LAN (15/10/2026): test 8 người ghi sổ đồng thời ban đầu **thất bại** trên PostgreSQL (SERIALIZABLE hủy giao dịch liên tục vì mọi thao tác đều nối chuỗi nhật ký) — đã đổi sang ghi tuần tự bằng khóa tư vấn; chạy lại 4 lần đều đạt; toàn bộ 134 test tích hợp đạt trên PostgreSQL.
- Kiểm thử tay giá thành (DB dev mới): nhập 100 t gỗ 50.000.000 → xuất vào dở dang → kết chuyển 15.000.000 → nhập 80 MT dăm theo giá kế hoạch 700.000 → xuất bán 30 MT → màn hình Giá thành: dở dang cuối "3.000.000" → xem trước: giá thành 62.000.000, 775.000/MT, chênh lệch 6.000.000 → tính: lần đầu bị từ chối đúng vì dữ liệu thử chưa ánh xạ vai trò COGS (không ghi gì) → ánh xạ rồi tính lại thành công.
- Kiểm thử tay Quản trị (DB dev mới): đăng nhập admin (quản trị hệ thống, chưa có vai trò ở công ty nào) → **phát hiện và đã sửa**: trước đây bị kẹt ở màn chọn công ty, nay có nút "Quản trị hệ thống" → danh sách người dùng kèm vai trò theo công ty → sao lưu ngay với mật khẩu sao lưu → file 1,46 MB → kiểm tra (API): toàn vẹn ok, chuỗi nhật ký nguyên vẹn, DEV01 5 chứng từ; sai mật khẩu bị từ chối. Đã sửa thêm: thông báo "chưa được cấp quyền" hiện chớp nhoáng khi đang tải.
- Kiểm thử tay Thiết lập (DB dev mới): tab Vai trò TK liệt kê 24 vai trò kèm ý nghĩa, ánh xạ PAYROLL_EXPENSE_PRODUCTION → EXP trên giao diện; tab Hệ thống TK: đổi tên EXP, thêm TK PHI_NH. Đã chỉnh: vai trò lương theo nhóm là tùy chọn (không tính là thiếu).
- Kiểm thử tay Nhập (DB dev mới): CSV hệ thống TK có dòng tiêu đề phụ + 1 dòng cấp trên sai → báo đúng dòng 5, ghi chú mã CASH đã có; bản sửa nhập 3 TK (con đứng trước cha). Tệp .xlsx số dư 5 dòng (ngày hạn dạng số sê-ri Excel, 1 dòng USD) → kiểm tra cân 62.350.000, tạo OPB2026-000001 Nháp. Đối tượng từ tệp tab: 2 nhập, 1 bỏ qua.
- **Lần chạy đầu / vận hành** (2026-10-15): màn hình đăng nhập tự chuyển sang tạo quản trị đầu tiên khi CSDL trống (kiểm tra trong giao dịch ghi, chỉ một lần); Quản trị → Chế độ kế toán: khai báo phiên bản (bắt buộc ≥1 căn cứ pháp lý, chặn trùng mã, ngày hết hiệu lực hợp lệ) và xác minh có ghi chú; lệnh `Hak.Api.exe --reset-admin-password <user>` khôi phục quản trị tại máy (chỉ quản trị hệ thống đang hoạt động, ghi nhật ký tên máy/tài khoản Windows); docs/08-VAN-HANH.md (cấu hình, lần chạy đầu, LAN PostgreSQL + SSL, sao lưu 3-2-1 / pg_dump, nâng cấp, sự cố). Thử tay trên CSDL trống: tạo quản trị → khai báo chế độ thử THU-1 → xác minh (ghi chú kiểm thử) → danh sách công ty cập nhật.
- **Hiệu năng** (2026-10-15, docs/09, tools/Hak.Bench): 20.000 chứng từ đủ 4 bước — SQLite 36 chứng từ/giây, PostgreSQL 30/giây, ổn định theo khối lượng; báo cáo ≤ 0,5 s. Đã sửa: bật pooling SQLite (ghi sổ nhanh ~6 lần), sổ chi tiết TK hết O(n²) (13.334 dòng 4,2 s → 0,46 s). Toàn bộ 163 test tích hợp đạt trên PostgreSQL 18.6 (17 phút 46 giây) sau đợt lần chạy đầu.
- **Report Engine** (2026-10-15, docs/05 §1): mẫu báo cáo theo chỉ tiêu + công thức (BAL/OPEN/GROSS/MOV có đối ứng, LINE, loại trừ), quy tắc kiểm tra, cột so sánh, xem chi tiết tới TK, xuất Excel; soạn → xác minh bởi người thứ hai → đóng băng (trigger), sửa bằng phiên bản mới; chốt số liệu lưu JSON + SHA-256 chỉ thêm. Thử tay: mẫu quản trị thử QT-TS (nhập từ JSON) trên dữ liệu dev → cân đối 1.185.000.000, chi tiết Tiền = BANK + BANKUSD, kế toán bị chặn chốt, KTT xác minh + chốt, xem lại mã băm khớp. **Chưa có mẫu BCTC pháp lý** — chờ TT 99/2025 Phụ lục IV đã xác minh.
- **Gói chạy độc lập** (GĐ8 bước 1, 2026-10-15): `tools/package/package.ps1` → HAK.exe tự chứa .NET + wwwroot + tệp khởi động Production/Test + khôi phục mật khẩu + SHA256SUMS; API phục vụ giao diện cùng địa chỉ với CSP. Đã thử chạy gói (Test, CSDL tạm). Chưa ký số; bộ cài Tauri/MSI vẫn chờ VS C++ (quyền admin).
- **TT 99/2025 bản gốc** (16/10/2026): Phụ lục II-A trích thành `legal/TT99-2025` (184 TK, đối chiếu PDF ký số, kiểm thử nhập). Có tệp nhập đề xuất, đề xuất ánh xạ vai trò, hướng dẫn khai báo chế độ. Mẫu **B01-DN, B02-DN** dựng theo hướng dẫn lập (Công báo 1579+1580), dùng nhãn TK chi tiết cho phần dài hạn, tương đương tiền… Phát sinh B02 không tính chứng từ kết chuyển. Kiểm thử trên hệ thống TK TT99: cân 280 = 440. Chờ kế toán trưởng xác minh. **B03-DN (trực tiếp)** dùng mã luồng tiền trên dòng tiền: chọn tay trên chứng từ, hoặc nhãn CFxx của TK đối ứng, hoặc mặc định theo TK đối ứng; chứng từ nhiều–nhiều được liệt kê, không đoán. Kiểm thử: Mã 70 = Mã 110 cuối kỳ.
- **GĐ7 — dữ liệu thực FAST (16/10/2026)**: chị chia sẻ thư mục dữ liệu FAST (FAST Accounting, Visual FoxPro, TCVN3). Công cụ `tools/migrate-fast` (chỉ đọc; xuất ra %LOCALAPPDATA%\HAK\chuyen-du-lieu, không vào git). Kiểm tra dữ liệu cũ: sổ cái 2020 → 31/07/2026 (đơn vị VP), mỗi năm Nợ = Có, số dư chuyển năm khớp từng TK. Thêm **nhập chứng từ hàng loạt** (Thiết lập → Nhập → Chứng từ; mỗi mã chứng từ một GJ Nháp, chống nhập trùng, gửi duyệt / duyệt + ghi sổ hàng loạt vẫn giữ người lập ≠ người duyệt). Sửa: **chứng từ số dư đầu kỳ (OPB) luôn nằm ở cột số dư đầu kỳ** của BCĐPS, sổ chi tiết và Report Engine (trước đây OPB ngày 01/01 hiện ở cột phát sinh tháng 1). Chạy thử trên CSDL dev: 356 TK, 133 đối tượng, số dư 01/01/2026, 126 chứng từ 2026 → **BCĐPS HAK khớp FAST 7/7 tháng, từng TK**; và **khớp BCĐPS in từ FAST tháng 6/2026** chị gửi (55 dòng TK × 6 cột + dòng Tổng cộng; TK công nợ trình bày lưỡng tính như FAST). **Chuyển sang TK TT99** (chị chọn 16/10): bảng ánh xạ `tools/migrate-fast/map-tt200-tt99.csv` + `tt99_convert.py`; chị quyết định **áp dụng TT99** (16/10); chuyển cả 2025 làm số so sánh: BCĐPS trên TK TT99 khớp FAST 19/19 tháng; B01 31/12/2025 cân (280 = 440), B02 2025 LNST = 4212 đầu 2026 trên FAST, B03 trực tiếp = gián tiếp. Sửa lỗi Report Engine: GROSS_* chỉ tách theo đối tượng với TK lưỡng tính (trước đây TK 244 có mã khách trên 1 dòng làm B01 lệch đúng bằng số dư TK 244). Nhập chứng từ: cột Loại (CLS cho bút toán 911), ghi sổ nhiều vòng theo ngày; chờ KTT duyệt bảng (tệp Excel trong out/, không vào git). Chưa: các năm trước, ánh xạ TT200 → TT99 (cần KTT quyết). Test: 85 + 178.
- **Cây tài khoản + quyết định gộp 16/10/2026**: Thiết lập → Hệ thống TK hiển thị dạng cây cha – con (mở/thu nhánh, tìm kiếm giữ nhánh cha), thêm TK cấp 1 / **+ TK con** / sửa trong cửa sổ modal (giữ Tab trong modal, Enter = lưu, Esc = đóng). Thêm TK con dưới TK chi tiết: TK cha tự chuyển thành tổng hợp khi chưa dùng (bút toán, chứng từ, vai trò, vật tư, tài sản, vay, giá thành, kết chuyển, UNC/sao kê — nếu có thì báo rõ lý do); mã con phải bắt đầu bằng mã cha; TK con kế thừa đối tượng / công nợ / loại tiền / số dư âm / nhãn BC hoặc khai báo riêng. Sửa thuộc tính: số dư âm đổi bất cứ lúc nào, các thuộc tính khác chỉ khi TK chưa có chứng từ. Thử tay: CASH (đang gắn vai trò) bị từ chối kèm lý do; QUY → QUY1 thành công, QUY thành tổng hợp, QUY1 kế thừa "Tiền mặt"; sửa tên bằng Enter. Phát hiện và đã sửa: Tab thoát ra khỏi modal. Theo quyết định của chị: sao kê không có mã chỉ gợi ý (bắt xác nhận tay); chi tiền từ TK ngoại tệ theo tỷ giá bình quân gia quyền di động của TK (không đủ số dư thì chặn); GRNI theo dõi theo nhà cung cấp (TK con 3318 của 331 — hóa đơn mua / trả hàng ghi đối tượng vào dòng GRNI). Test: 85 unit + 177 tích hợp SQLite.
- **B03-DN gián tiếp + B09-DN** (16/10/2026): mẫu `mau-B03-DN-gian-tiep.json` (Mã 01–17 điều chỉnh từ lợi nhuận theo Phần D mục 4.1.2; quy tắc kiểm tra **20 gián tiếp = 20 trực tiếp** để phát hiện phân loại sai). Report Engine thêm `PS_D/PS_C` (trừ bút toán đảo), `FXR` (phần đánh giá lại tỷ giá), `VT_D/VT_C` (theo loại chứng từ, vd FAD ghi giảm TSCĐ), nhãn `DT`, `KH`; chứng từ đánh giá lại tỷ giá → luồng tiền mã 61; mặc định 335/635 → mã 02, nhãn LV → 04, TLTS/BDSDT → 22, 515 nhãn DT → 27. **Mẫu nhiều cột** (tối đa 10 cột, công thức ngăn bởi `|`, migration Phase6ReportColumns). B09: 8 mẫu số liệu (V số dư, biến động, thuế, TSCĐ HH/VH/thuê TC theo nhóm, vốn chủ sở hữu, VII–VIII) + khung văn bản `mau-B09-DN-thuyet-minh.md`. Kiểm thử: 25 nghiệp vụ, gián tiếp = trực tiếp = 420; B09 trên TSCĐ khấu hao/ghi giảm qua phân hệ, thuế, vay, VCSH khớp số tính tay. Chưa thử tay trên giao diện; chờ KTT xác minh mẫu. Test: 85 unit + 175 tích hợp SQLite; 175/175 trên PostgreSQL 18.6.

## Giới hạn & vấn đề đã biết

1. Chưa xác minh văn bản pháp luật gốc (docs/07); Production **từ chối ghi sổ** cho tới khi phiên bản chế độ được xác minh.
2. (Đã xử lý 15/10/2026) Vai trò mặc định tự nhận quyền mới khi khởi động (chỉ thêm, ghi nhật ký `role.sync_defaults`).
7. Đối chiếu ngân hàng: (20/10 sửa lỗi: dòng sao kê không có mã GD trước đây bị từ chối khi nhập — nay nhận mã sinh tự động `AUTO-…` ổn định theo ngày/tiền/nội dung nên vẫn chặn được nhập trùng; mã tự sinh không dùng để chấm điểm khớp) (đã sửa theo quyết định 16/10) chỉ tự khớp khi có tham chiếu (mã GD trên chứng từ hoặc số chứng từ trong nội dung sao kê); cùng tiền + ngày mà không có tham chiếu chỉ vào hàng chờ xác nhận. Dòng chỉ có trên sao kê → **Tạo chứng từ** nháp (Nợ/Có TK ngân hàng theo chiều tiền, ngày giao dịch), gợi ý TK phí/lãi theo nội dung qua vai trò tùy chọn BANK_FEE / BANK_INTEREST_INCOME (15/10).
3. Hủy phân bổ có hiệu lực hồi tố (vì phân bổ sai); lịch sử vẫn giữ trong bảng và audit log.
4. Chế độ LAN/PostgreSQL chạy được nhưng chưa có bộ cài máy chủ; giới hạn |số tiền| ≤ 922.337.203.685.477,5807.
5. Giao diện chạy qua Vite (dev) hoặc gói chạy độc lập; chưa đóng gói Tauri, chưa có tab đa màn hình, tùy chỉnh cột; đã có xuất Excel; **in**: nút In cạnh Xuất Excel ở mọi báo cáo (CSS in ẩn menu/nút), In chứng từ = phiếu kế toán nội bộ có số tiền bằng chữ và ô ký (mẫu pháp lý phiếu thu/chi chưa dựng — [CẦN XÁC MINH]).
6. (Đã xử lý 15/10/2026) Danh sách chứng từ phân trang (200 dòng/trang, tối đa 1.000), lọc theo loại, tài khoản, từ khóa (số/diễn giải). Trên SQLite tìm không phân biệt hoa/thường chỉ với chữ không dấu.

| 19/10/2026 | 2 đơn vị tính (cố định + BDMT theo thời điểm), migration Phase8ItemAltUnit | 195 tích hợp, web 20 | docs/10 mục 9l |

| 19/10/2026 | Bảo trì & sửa chữa tài sản theo CMMS (YCSC, phiếu thi công, lịch bảo trì, KPI) + Nhật ký tài sản (migration Phase8AssetMaintenance) | xem docs/10 mục 9m |

| 19/10/2026 | Quản lý hợp đồng mua bán (hợp đồng, đơn kế thừa trừ lùi, phụ lục, mốc thanh toán, báo cáo; migration Phase9Contracts) | 198 tích hợp (SQLite và PostgreSQL), web 20 | docs/10 mục 9n |

| 20/10/2026 | Bộ lọc thông minh dùng chung (SmartFilter) + sửa giao diện điện thoại | web 25 test | docs/10 mục 9o |

| 20/10/2026 | Định dạng số (server + web), lọc khoảng ngày mặc định đầu tháng → hôm nay, rà thiết kế điện thoại | 198 tích hợp, 94 domain, web 29 | docs/10 mục 9p |

| 20/10/2026 | Chia chi phí khấu hao/phân bổ trả trước cho nhiều bộ phận (migration Phase9ExpenseSplit) | 200 tích hợp (SQLite và PostgreSQL), 99 domain, web 31 | docs/10 mục 9q |

| 20/10/2026 | Kỳ ghi sổ tháng/quý/năm (đổi được sau ghi tăng) + phương pháp theo thời gian, theo sản lượng, số dư giảm dần (migration Phase9AllocationFrequency, Phase9DepreciationMethods) | 206 tích hợp (SQLite và PostgreSQL), 117 domain, web 31 | docs/10 mục 9r |

| 20/10/2026 | Độ khô theo ngày (đơn vị phụ BDMT như tỷ giá, migration Phase9DrynessDailyRate), Excel xuất ngày dd/MM/yyyy, căn cứ khấu hao legal/KHAU-HAO | xem lần chạy test cuối | docs/10 mục 9s |

| 20/10/2026 | Tạm ứng/hoàn ứng, kiểm kê quỹ, số TK ngân hàng + UNC/file chuyển tiền, vốn góp & cổ tức (migration Phase10Advances, Phase10BankEquity) | xem lần chạy test cuối | docs/10 mục 9t, 9u |

| 20/10/2026 | Phê duyệt trả hàng/giảm giá/xóa nợ, QC trước nhập kho, in biên bản kiểm kê/bàn giao TS; QR + trang di động + PWA + ảnh sự cố (migration Phase10SalesApprovals, Phase10Attachments) | xem lần chạy test cuối | docs/10 mục 9v, 9w |

| 20/10/2026 | Bộ mã chứng từ + Thiết lập Bộ mã, chiết khấu thanh toán, dải dòng chảy (migration Phase10Numbering, Phase10PaymentDiscount, Phase10IssueDrynessBasis) | xem lần chạy test cuối | docs/10 mục 9x, docs/11 |

| 20/10/2026 | Nhóm danh mục nhiều cấp, nhiều nhóm mỗi mục (migration Phase10Groups) | xem lần chạy test cuối | docs/10 mục 9y |

| 24/10/2026 | Rà soát GitHub R01–R06 (retry giữ ngữ cảnh, kiểm quyền khi trả cache idempotency, lưu đối tượng nguyên tử, thông báo Kiểm tra, Thêm nhanh đúng nghiệp vụ, cảnh báo hợp đồng đủ tập); version bắt buộc cho duyệt/ghi sổ/hủy/đảo; ngoại lệ lệch đối tượng phiếu kho (quyền `invoice.partner_override`); chặn đảo hóa đơn còn điều chỉnh / gắn phiếu kho của lệnh sản xuất đã hoàn thành; lương từng người cần `sensitive.view`; CLS phải khớp nguồn; hủy phân bổ do đảo có ngày hiệu lực; worklist theo chứng từ; tách chu trình mua / bán; chống bấm trùng; cảnh báo nháp chưa lưu (migration Phase17IdempotencyPermissions, Phase17InvoicePartnerOverride, Phase17AllocationVoidEffectiveDate — **cả hai bộ SQLite và PostgreSQL**) | SQLite: 126 domain + 348 tích hợp, web 54; **PostgreSQL 16: 348 tích hợp** | docs/audit/BUG_REGISTER.md |

| 26/10/2026 | Sửa CKTM: kỳ thuế theo lý do, đối chiếu signed/nature, snapshot quyết toán; nhận giảm âm NCC; preflight thay thế và chuyển phân bổ VND; migration Phase26 cả hai provider | 126 domain + 405 tích hợp SQLite; web 64; e2e 12; build/lint đạt (25 cảnh báo cũ); model SQLite/PG khớp; chưa chạy PostgreSQL thực | docs/audit/2026-10-26-discount-fixes.md |

| 26/10/2026 | Hoàn thiện CKTM Phase27: bù trừ trích trước từng hóa đơn, voucher–hóa đơn nhận sau, phân bổ công nợ nguồn, chuyển giá kho/COGS khi nhận hóa đơn mua, trạng thái riêng và kỳ nhận VAT; bảo vệ hủy/đảo và migration hai provider | 126 domain + 415 SQLite; web 64; e2e 13; upgrade/down/up và model hai provider đạt; chưa test PG/NCC thật | docs/audit/2026-10-26-discount-lifecycle.md |
