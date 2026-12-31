# Đợt 3: lịch trả nợ nâng cao, vốn hóa lãi vay, trần lãi vay TNDN (migration Phase75) — 29/12/2026

## Lịch trả nợ
- `LoanScheduleCalculator.Generate` với `ScheduleOptions`: gốc đều (`EqualPrincipal`) hoặc niên kim (`Annuity`), số kỳ ân hạn chỉ trả lãi (`GracePeriods ≥ 0`), số tháng mỗi kỳ (`PeriodMonths` 1–12), kỳ trả lãi riêng (`InterestMonths`, chỉ với gốc đều).
- Lãi theo dư nợ từng ngày × lãi suất năm ÷ cơ sở ngày của khế ước, làm tròn từng kỳ trả lãi. Niên kim: số trả mỗi kỳ tính theo lãi suất danh nghĩa của kỳ (lãi suất năm × số tháng ÷ 12), gốc là phần còn lại sau lãi theo ngày thực tế, kỳ cuối trả hết gốc.
- API `POST /api/loans/{id}/schedule/preview` nhận thêm `method`, `gracePeriods`, `periodMonths`, `interestMonths`; lịch xem trước vẫn sửa tay được trước khi lưu như cũ. Gốc tính theo hạn mức khế ước như trước.

## Vốn hóa lãi vay
- `LoanContract`: `ConstructionProjectId`, `CapitalizationAccountId`, `CapitalizationPercent`, `CapitalizeFrom`, `CapitalizeTo`. Khai bằng `LoanService.SetTermsAsync` (API `PUT /api/loans/{id}/terms?rowVersion=`), quyền `loan.manage`, kiểm `RowVersion`.
  Tài khoản phải thuộc nhóm 241 theo chế độ đang áp dụng (`ConstructionService.FamilyAsync`), người dùng chọn từ danh mục; phần mềm không đặt sẵn số hiệu tài khoản.
- `AccrueAsync`: phần lãi của những ngày trong khoảng đã khai và không sau ngày công trình hoàn thành (`CompletedOn`), nhân tỷ lệ, ghi Nợ tài khoản vốn hóa; phần còn lại ghi chi phí lãi vay như cũ. `LoanInterestEntry.CapitalizedAmount` lưu phần vốn hóa.
- Mỗi dòng vốn hóa tạo ngay một phân loại công trình (`ConstructionCost`, nội dung chi khác) nên sổ chi tiết công trình S52 khớp sổ cái. Hủy lần trích: chứng từ đảo tự theo phân loại của chứng từ gốc nên S52 về lại.
- Đổi điều khoản chỉ áp dụng cho các lần trích sau; lần đã trích giữ phần đã vốn hóa.
- Khóa ngoại tới công trình, tài khoản không khai (SQLite sẽ dựng lại bảng `loan_contracts` và mất trigger); dịch vụ kiểm tra khi lưu.

## Trần chi phí lãi vay (thuế TNDN)
- `LoanContract.IsRelatedParty` đánh dấu vay bên có quan hệ liên kết (khai khi lập khế ước hoặc ở điều khoản). Từ 31/12/2026 chỉ là thông tin: trần áp theo lời khai năm có giao dịch liên kết (`CitRelatedPartyYear`, xem `2026-12-31-sua-loi-thue-vay.md`).
- `InterestCapRule` (bảng `interest_cap_rules`): tỷ lệ trần trên EBITDA, số năm được chuyển phần vượt trần, ngày áp dụng, căn cứ pháp lý. Chỉ thêm, hủy một lần. Không có số nào đặt sẵn.
- `CitService.InterestCapAsync` (API `GET /api/tax/cit-suggestions/interest-cap?year=&profit=`): EBITDA = lợi nhuận thuần từ hoạt động kinh doanh (mã 30 báo cáo kết quả kinh doanh, từ 31/12/2026; trước đó dùng mã 50; chưa tính được thì nhập tay) + chi phí lãi vay thuần + khấu hao trong năm.
  Chi phí lãi vay lấy theo vai trò `CIT_INTEREST_EXPENSE`; chưa khai vai trò thì lấy từ các lần trích lãi của phân hệ Vay (phần không vốn hóa) và báo. Thu nhập lãi theo vai trò `CIT_INTEREST_INCOME`.
- Gợi ý ở bảng gợi ý điều chỉnh TNDN: phần vượt trần vào B4; năm sau còn dưới trần thì gợi ý chuyển phần vượt trần còn hạn của năm trước vào B11 (bản trước ghi nhầm B12, sửa 31/12/2026), cũ trước. Phần vượt trần, phần đã chuyển theo dõi bằng chính các khoản đã nhận vào bảng điều chỉnh.
- Chỉ áp dụng khi năm đó đã khai có giao dịch liên kết (sửa 31/12/2026; bản trước xét khế ước vay liên kết còn hiệu lực).

## Migration Phase75
- SQLite và PostgreSQL: cột mới của `loan_contracts`, `loan_interest_entries.capitalized_amount`, bảng `interest_cap_rules` với trigger chỉ thêm, hủy một lần.
- Trigger hủy một lần của `loan_interest_entries` dựng lại có thêm `capitalized_amount`. Down bỏ cột bằng `ALTER TABLE ... DROP COLUMN` để không dựng lại bảng, rồi dựng lại trigger cũ.

## Kiểm thử
`LoanScheduleTests` (niên kim, ân hạn, kỳ trả lãi riêng, lãi suất 0, tham số sai), `LoanTests.Advanced` (xem trước lịch, vốn hóa khớp S52 và đảo khi hủy, dừng sau ngày hoàn thành, trigger bất biến), `TaxDossierTests.InterestCap` (bảng EBITDA, gợi ý B4, chuyển B12, quá hạn), `ImmutabilityParityTests` thêm hai bảng.
