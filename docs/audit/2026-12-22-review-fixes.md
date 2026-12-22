# Rà soát và sửa lỗi — 22/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Không đổi mô hình dữ liệu, không có migration. Mỗi lỗi có test hồi quy đỏ trước khi sửa, xanh sau khi sửa.

| Mã | Mức | Lỗi | Cách sửa | Test |
|---|---|---|---|---|
| RV-01 | P1 | Chứng từ do phân hệ sinh đã đảo thì không lập lại được ("nghiệp vụ nguồn đã được ghi nhận"): khấu trừ GTGT cuối kỳ, chi / quyết toán tạm ứng, chênh lệch kiểm kê quỹ, ghi nhận / chi cổ tức, xóa nợ, chiết khấu thanh toán. | `Common/SourceKeys.cs`: khóa nguồn lập lại mang hậu tố `#n`, vẫn chỉ một chứng từ còn hiệu lực. Kết chuyển cuối kỳ dùng chung hàm này. Bảng kiểm đóng kỳ và báo cáo chiết khấu nhận khóa có hậu tố. | `PeriodEndOffset_CanBeRegenerated_*`, `ReversedVouchers_CanBeRecreated_*`, `Capital_Dividend_*`, `DebtWriteOff_*`, `PaymentDiscount_Sales_*` |
| RV-02 | P1 | Khế ước trả hết gốc đúng ngày đầu kỳ (lãi kỳ đó bằng 0) không bao giờ tất toán được; cũng gắn được giải ngân vào kỳ đã trích lãi 0. | Mốc đã trích lấy từ lần trích lãi của công ty, không lấy từ dòng lãi của khế ước. | `LoanRepaidOnTheFirstDayOfAPeriod_*` |
| RV-03 | P1 | Hủy lần trích lãi của khế ước đã tất toán rồi trích lại thì mất lãi của khế ước đó. | Hủy trích lãi mở lại khế ước (có nhật ký `loan.reopen`); trích lại xong thì tất toán lại. | `ReversingAnInterestRun_*` |
| RV-04 | P1 | Đảo được chứng từ giải ngân / trả nợ thuộc kỳ đã trích lãi (lãi trên sổ sai); bút toán đảo bị gợi ý là "Trả gốc" / "Giải ngân". | Chặn đảo `PERIOD_ACCRUED` cho tới khi hủy trích lãi; loại bút toán đảo khỏi gợi ý và khỏi việc gắn khế ước. Đảo ngoài kỳ đã trích thì khế ước đã tất toán được mở lại. | `LinkedVoucher_*` |
| RV-05 | P2 | Đối chiếu ngân hàng tại ngày đã qua bỏ sót khoản khớp sau ngày đó và không lấy được số dư khi sao kê kéo qua ngày báo cáo → chênh lệch "chưa giải thích" giả. | Chỉ coi là khớp khi cả hai phía phát sinh đến ngày báo cáo; số dư = đầu kỳ + giao dịch đến ngày đó. Giao diện không cho tạo chứng từ từ dòng đã khớp. | `ReportAtAPastDate_*` |
| RV-06 | P2 | Tổng hợp thuế GTGT phải nộp giảm cả đầu vào lẫn đầu ra sau khi ghi bút toán khấu trừ; không cộng TK con. | Loại bút toán khấu trừ và bút toán đảo của nó; tính cả TK con của vai trò. | `PayableSummary_*` |
| RV-07 | P3 | Sửa nháp thiếu diễn giải trả lỗi 500. | Báo lỗi nghiệp vụ như lúc lập. | `ConcurrentEdit_*` |

Hiệu suất: đối chiếu thuế GTGT ghép dòng hóa đơn và tra khóa HĐĐT bằng bảng băm thay vì quét lồng nhau (chưa đo).

Cập nhật gói: vite 8.4.5 (vá GHSA-p4f5-76q4-ffq7, mức critical, máy chủ dev), TypeScript 7.1.2, oxlint, plugin-react, @types, @noble/hashes 2.5.1; công cụ test .NET. Giữ EF Core / Sqlite / Npgsql nhánh 10 (bản 11 là bản lớn) và Playwright 1.65.

## Kiểm chứng
- Backend SQLite 608/608 (126 domain + 482 tích hợp).
- PostgreSQL 16 thật: 66/66 test của các phân hệ đã sửa; chưa chạy toàn bộ bộ test trên PostgreSQL đợt này.
- Frontend 77/77, build đạt, lint 0 lỗi / 26 cảnh báo, E2E 17/17, `npm audit` 0 lỗ hổng, NuGet không có gói bị cảnh báo.
- E2E trên máy không có đúng Chromium của Playwright: đặt `E2E_BROWSER_PATH`.

## Bổ sung cùng ngày: hóa đơn điều chỉnh thiếu HĐĐT
Kế toán trưởng chốt: báo chênh lệch như hóa đơn thường. `VatService.ReconcileAsync` nay báo `MissingEInvoice` (hoặc `PartnerTaxCodeMissing` khi nhà cung cấp chưa có MST) cho hóa đơn trả hàng / giảm giá / điều chỉnh tăng, số tiền giữ dấu tăng giảm, theo ngày kê khai. HĐĐT lập ở kỳ khác vẫn báo là lệch kỳ, không báo thiếu. Test: `PostedAdjustmentsWithoutEInvoice_*`.

## Bổ sung cùng ngày: hóa đơn điều chỉnh có HĐĐT đã hủy / thay thế
Hóa đơn điều chỉnh còn trong sổ mà HĐĐT của nó có trạng thái mới nhất là đã hủy / đã thay thế nay báo `CancelledButRecorded` như hóa đơn thường, số tiền giữ dấu tăng giảm. Hóa đơn điều chỉnh đã đảo trong sổ thì không báo. Như hóa đơn thường, chênh lệch hiện ở kỳ của HĐĐT (ngày lập, hoặc ngày nhận nếu có chứng cứ). Không migration, không đổi giao diện. Test: `PostedAdjustmentsWhoseEInvoiceWasCancelledOrReplaced_*`. Backend SQLite 610/610 (126 domain + 484 tích hợp); PostgreSQL đạt trên CI (PR #108).

## Bổ sung cùng ngày: nhập lại bảng lương sau khi đảo / hủy
Kế toán trưởng chốt: giữ chặn, báo rõ lý do. Phiên bản bảng lương đã nhận không dùng lại, kể cả khi chứng từ đã đảo hoặc hủy. Trước đây xem trước báo `VALID` rồi lúc nhập mới bị từ chối với thông báo chung ("Mã đã tồn tại"); nay cả hai bước trả `VERSION_USED` kèm số chứng từ và cách xử lý (tăng số phiên bản). Phân hệ lương vì vậy KHÔNG dùng `SourceKeys`. Không migration. Test: `SameVersionAfterReversalOrCancellation_*`.

## Còn mở
- SEC-02: chưa kiểm tra lại trong đợt này; đã xử lý ở đợt sau cùng ngày, xem `BUG_REGISTER.md`.
- Dữ liệu cũ đã bị ảnh hưởng (lãi vay thiếu, chứng từ vay đã đảo trong kỳ đã trích) không tự sửa; đối chiếu ở màn Vay.
