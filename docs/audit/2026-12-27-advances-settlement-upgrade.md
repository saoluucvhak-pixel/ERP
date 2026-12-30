# Tạm ứng, hoàn ứng TK 141: quyết toán nhiều đợt, số liệu theo sổ cái tại ngày — 27/12/2026

Trạng thái: `AWAITING_REAL_DATA_VALIDATION`. Migration `Phase60AdvanceSettlements` (SQLite và PostgreSQL, sinh bằng `dotnet-ef` trên GitHub Actions; chưa chạy trên cơ sở dữ liệu thật). Không quyền mới. Gộp vào `main` qua PR #176 (commit `d34c47f`, 28/12/2026). Đổi cách ghi chi vượt và trừ lương theo lựa chọn của chị ngày 30/12/2026: xem mục "Chị chốt 30/12/2026" cuối tệp.

## Lỗi đã sửa (hạng mục 1)

| Lỗi trước đây | Sau khi sửa |
|---|---|
| Xem sổ tại một ngày vẫn tính đề nghị lập sau ngày đó, và lấy chứng từ chi, quyết toán ghi sổ sau ngày đó | Chỉ đề nghị có ngày đề nghị ≤ ngày xem. Đã chi, đã quyết toán, nộp lại, trừ lương, chi bổ sung tính từ các dòng TK tạm ứng của nhân viên trên chứng từ thuộc khoản tạm ứng, ghi sổ đến hết ngày xem, kể cả chứng từ đảo đến ngày đó. Tổng tuổi nợ tại mọi ngày bằng số dư sổ cái TK tạm ứng (thử ở `AsOf_PastDates_MatchTheLedger_AndIgnoreLaterRequests`, có cả đảo chứng từ ở kỳ sau). |
| Đếm khoản quá hạn sai (trạng thái trong cơ sở dữ liệu không bao giờ chuyển sang Đã quyết toán) | Quá hạn tính từ số còn giữ thật tại ngày đề nghị. Hộp lập đề nghị và hộp duyệt liệt kê các khoản còn giữ (số, số tiền, số ngày quá hạn). Còn khoản quá hạn thì người duyệt phải ghi lý do; lý do lưu vào ghi chú duyệt, cột `OverdueOverride` và nhật ký kiểm toán. |
| 04-TT in theo ngày đề nghị, ngày in để trống, mục I.1 luôn trống, khoản hoàn hết không in được | 04-TT in theo từng đợt: ngày in là ngày quyết toán của đợt, bộ phận của người tạm ứng, I.1 là số các đợt trước chưa chi hết, I.2 là từng phiếu chi, báo nợ từ đợt trước đến ngày đợt này, mục II là bảng kê của đúng đợt (có ký hiệu, số hóa đơn, tiền thuế), sau mục III ghi số nộp lại, trừ lương, chi bổ sung. Đợt chỉ nộp lại tiền (không có dòng chi) in được, mục II bằng 0. |

## Quyết toán nhiều đợt (hạng mục 2)

Mỗi lần quyết toán là một dòng `advance_settlements` (đợt 1, 2, …). Phần chênh lệch của đợt chọn một trong các cách:

| Trường hợp | Cách | Bút toán |
|---|---|---|
| Chi đúng số đang giữ | — | Nợ chi phí (và 1331) / Có TK tạm ứng |
| Chi chưa hết | Nộp lại ngay | Phiếu thu 01-TT hoặc báo có riêng: Nợ tiền / Có TK tạm ứng |
| | Giữ lại | Không có bút toán thêm; số còn lại sang I.1 của đợt sau |
| | Trừ lương | Nợ 334 (theo nhân viên) / Có TK tạm ứng, trong chứng từ quyết toán; bắt buộc chọn khoản lương phải trả để trừ (từ 30/12/2026) |
| Chi vượt | Chi bổ sung ngay | Có TK phải trả nhân viên phần chi vượt (3388, vai trò `ADVANCE_EXCESS_PAYABLE`) phần vượt trong chứng từ quyết toán; phiếu chi 02-TT, báo nợ hoặc ủy nhiệm chi riêng: Nợ 3388 / Có tiền (từ 30/12/2026; trước đó ghi Có, Nợ TK tạm ứng) |
| | Ghi nhận, chi sau | Có 3388 phần vượt, TK tạm ứng của khoản về 0, màn ghi "còn phải chi bổ sung"; nút Chi bổ sung lập phiếu chi hoặc UNC sau: Nợ 3388 / Có tiền |

Khi ghi sổ, các dòng TK tạm ứng của cùng khoản tạm ứng tự ghép với nhau (dòng chi tạm ứng với dòng quyết toán, nộp lại, chi bổ sung), nên Sổ công nợ không còn khoản mở thừa.

Dữ liệu cũ: migration chuyển mỗi khoản đã quyết toán một lần (chứng từ GJ cũ) thành đợt 1, gắn các dòng bảng kê cũ vào đợt đó. Chứng từ cũ giữ nguyên, không lập lại.

## Hóa đơn GTGT đầu vào và trả hộ nhà cung cấp (hạng mục 3)

- Dòng chi phí có thể ghi hóa đơn: người bán, MST, ký hiệu, số, ngày, thuế suất, tiền thuế, TK thuế (mặc định vai trò `VAT_INPUT`). Bút toán: Nợ chi phí (tiền trước thuế) + Nợ 1331 / Có TK tạm ứng.
- Hóa đơn đã ghi sổ lên bảng kê thuế đầu vào của `VatService` (nguồn 2, sổ sách) và đối chiếu ba chiều với HĐĐT đã nhập; không báo lệch giả. Trung tâm đối chiếu, mục Thuế, so tiền thuế của hóa đơn với dòng thuế trên chứng từ quyết toán.
- Dòng "Trả nhà cung cấp": Nợ 331 (theo nhà cung cấp, chọn khoản phải trả để tất toán) / Có TK tạm ứng, cùng một giao dịch với cả đợt.

## Nối với bảng lương (PR 177)

Bảng lương trên phần mềm và gói lương nhập có thể trừ tạm ứng vào lương (Nợ 334 / Có TK tạm ứng, bù trừ vào dòng chi tạm ứng). Dòng đó nay được tính vào khoản tạm ứng như phần "trừ lương": số còn giữ, trạng thái, tuổi nợ và mục `ADVANCES` của Trung tâm đối chiếu đều thấy; đảo chứng từ lương thì khoản mở lại. Không trừ trùng được: dòng chi tạm ứng đã bù trừ hết thì bảng lương và đợt quyết toán đều không lấy thêm được.

## Chi tiền (hạng mục 4)

- Tiền mặt: phiếu chi 02-TT (`CP`, lên sổ quỹ S03a2). Ngân hàng: báo nợ (`BP`) hoặc ủy nhiệm chi qua màn Ngân hàng, ghi sổ báo nợ khi ngân hàng đã chi.
- Nộp lại, chi bổ sung là phiếu thu, phiếu chi riêng, đúng số tiền.
- Bốn nghiệp vụ mới trong định khoản mặc định của màn Hạch toán tự động: `CP-ADV`, `BP-ADV` (chi tạm ứng), `CR-ADV`, `BR-ADV` (nộp lại tạm ứng). Cần vai trò `ADVANCE` đã ánh xạ.

## Các phần khác (hạng mục 5)

- Sửa đề nghị khi còn Chờ duyệt (người sửa thành người lập).
- `RowVersion` trên đề nghị tạm ứng: sửa, duyệt, hủy, chi, quyết toán, chi bổ sung đều phải gửi `rowVersion`; thiếu thì 400, cũ thì 409 `ConcurrencyConflict`.
- Đính kèm ảnh và PDF (hóa đơn, biên lai scan) cho khoản tạm ứng và từng đợt quyết toán.
- Hàng việc ở Tổng quan và số trên tab Tạm ứng: chờ duyệt, đã duyệt chờ chi, quá hạn quyết toán, còn phải chi bổ sung.
- Bảng kiểm đóng kỳ: chứng từ tạm ứng chưa ghi sổ trong kỳ (`ADVANCE_DRAFTS`), khoản quá hạn (`ADVANCE_OVERDUE`); nút Mở dẫn đúng nhóm.
- Trung tâm đối chiếu có mục mới `ADVANCES` (mười bốn cặp): sổ theo dõi tạm ứng tại cuối kỳ so với sổ cái TK tạm ứng; dòng ghi tay thẳng vào TK tạm ứng, dòng sai đối tượng hiện thành dòng lệch đúng số tiền và mở thẳng chứng từ.
- Danh sách lọc theo ngày, trạng thái, tìm chữ ở máy chủ, tải từng trang (`useServerList` + `ListTail`).

## Rà lại theo yêu cầu gốc (28/12/2026)

- Sửa lỗi hỏng khi xem khoản có chứng từ chi đã đảo: chứng từ đảo bị tính hai lần (một lần là chứng từ đảo, một lần là phần trừ lương), màn báo lỗi khóa trùng. Lỗi sinh ra khi nối với bảng lương, `backend-postgres` trên GitHub bắt được.
- Không cho lập chứng từ chi, ủy nhiệm chi ghi ngày trước ngày đề nghị (sổ tại ngày ở khoảng giữa sẽ lệch sổ cái).
- Hộp quyết toán: chọn người bán trong danh mục, chọn TK thuế (gợi ý theo vai trò `VAT_INPUT`), chọn khoản lương phải trả khi trừ lương.
- Hộp duyệt xem được ảnh, PDF đính kèm; nút đính kèm hiện số tệp.
- Số việc chờ của màn Tạm ứng theo quyền xem báo cáo, đúng quyền mà danh sách đòi.
- Thêm ca thử chuyển cơ sở dữ liệu SQLite ↔ PostgreSQL giữ nguyên đề nghị, đợt và bảng kê.

## Kiểm thử

Tích hợp (SQLite và PostgreSQL): `AdvanceTests` viết lại, gồm tuổi nợ tại ngày khớp sổ cái (trước, sau khi chi, một phần, hết, đảo ở kỳ sau), đếm quá hạn và nhật ký, sai `RowVersion`, nhiều đợt, nộp lại 100% không có dòng chi, trừ lương 334, trả nhà cung cấp 331, hóa đơn 1331 đối chiếu ba chiều, mục `ADVANCES` sạch và có bút toán ghi tay, chi qua UNC, nâng cấp dữ liệu cũ (hạ migration về `Phase54Consignment`, ghi dữ liệu kiểu cũ, nâng lên lại). Giao diện: 04-TT nhiều đợt (`voucherform.test.ts`), nút Mở bảng kiểm. E2E `advances.e2e.mjs` (hai ca, một ca quyết toán hoàn toàn trên màn hình có hóa đơn và trừ lương): đề nghị, duyệt trên màn, chi, in 02-TT, 03-TT, đợt 1 có hóa đơn, đợt 2 nộp lại, in 04-TT từng đợt và 01-TT, tuổi nợ, mục `ADVANCES` khớp.

Kết quả chạy CI: ghi ở PR #176.

## Chọn hướng an toàn (chị đã chốt ngày 30/12/2026: giữ 1 và 4, đổi 2 và 3)

1. **Chi tạm ứng nay là phiếu chi, báo nợ theo định khoản**, không còn là chứng từ GJ như trước. Công ty đang dùng phải vào Thiết lập, Hạch toán tự động, bấm "Khai định khoản" một lần (cần đã ánh xạ vai trò `ADVANCE`). Chưa khai thì nút chi báo thiếu định khoản và chỉ chỗ khai.
2. ~~**Chi vượt ghi Có TK tạm ứng** (số dư âm theo nhân viên) thay vì sang TK phải trả khác.~~ **Đã đổi:** chi vượt ghi Có 3388 (vai trò `ADVANCE_EXCESS_PAYABLE`), chi bổ sung ghi Nợ 3388.
3. ~~**Trừ lương** không chọn khoản lương phải trả thì khoản trừ chưa ghép, kế toán phải tự trừ khi trả lương.~~ **Đã đổi:** trừ lương bắt buộc chọn khoản lương phải trả (Có 334 của chính nhân viên, còn mở đủ số trừ).
4. Số còn giữ tính theo sổ cái, không theo bảng phân bổ công nợ, để luôn khớp số dư TK tạm ứng.

## Giới hạn

- Danh sách tạm ứng lọc, phân trang ở máy chủ nhưng vẫn tính số liệu cho mọi đề nghị của công ty trong khoảng lọc; công ty có hàng chục nghìn đề nghị sẽ chậm hơn.
- Đối chiếu ba chiều với HĐĐT chỉ thử ở tích hợp; E2E không nhập HĐĐT.
- Chưa thử với dữ liệu thật của công ty.

## Chị chốt 30/12/2026: chi vượt sang 3388, trừ lương bắt buộc chọn khoản 334

Chị trả lời bốn điểm ở mục "Chọn hướng an toàn": giữ điểm 1 (ánh xạ `ADVANCE` và bấm "Khai định khoản") và điểm 4 (số còn giữ theo sổ cái), đổi điểm 2 và 3. Không migration, không quyền mới.

**Điểm 2, chi vượt.** Vai trò tài khoản mới `ADVANCE_EXCESS_PAYABLE` "Phải trả nhân viên phần chi vượt tạm ứng" (chị chọn tài khoản chi tiết của 3388; phải theo dõi theo đối tượng, công nợ phải trả, khác TK tạm ứng).

| Bước | Bút toán |
|---|---|
| Quyết toán chi vượt (chi bổ sung ngay hoặc chi sau) | Nợ chi phí (và 1331) / Có TK tạm ứng đúng số đang giữ (bù trừ dòng chi tạm ứng), Có 3388 phần vượt theo nhân viên |
| Chi bổ sung | Phiếu chi 02-TT, báo nợ hoặc UNC: Nợ 3388 theo nhân viên / Có tiền. Định khoản mới `CP-ADVX`, `BP-ADVX` (nghiệp vụ `ADVANCE_EXTRA_PAYMENT`) |

- TK tạm ứng của khoản về 0 ngay khi quyết toán; số dư TK tạm ứng không còn dư Có. Màn Tạm ứng, Tuổi nợ (cột "Công ty còn phải chi"), hàng việc ở Tổng quan và mục `ADVANCES` của Trung tâm đối chiếu đọc phần còn phải chi bổ sung từ dòng 3388 của chứng từ thuộc khoản (`AdvanceRow.Owed`). Cột "Số dư TK tạm ứng" vẫn bằng sổ cái TK tạm ứng.
- Khi ghi sổ, dòng 3388 của chứng từ quyết toán và của phiếu chi bổ sung tự ghép với nhau như dòng TK tạm ứng (`OnVoucherPostedAsync`), nên sổ công nợ 3388 không treo khoản.
- **Việc công ty đang dùng phải làm một lần:** Thiết lập, tab Vai trò tài khoản, chọn tài khoản cho "Phải trả nhân viên phần chi vượt tạm ứng"; rồi tab Hạch toán tự động, bấm "Khai định khoản" để bật `CP-ADVX`, `BP-ADVX` (các định khoản đã bật giữ nguyên). Chưa khai thì quyết toán chi vượt báo thiếu vai trò, chỉ chỗ khai; quyết toán không chi vượt vẫn làm như cũ.
- **Dữ liệu tạm ứng đã có:** không đổi chứng từ nào. Khoản đã quyết toán chi vượt theo cách cũ (Có TK tạm ứng, số dư âm) vẫn hiện "còn phải chi bổ sung", và nút Chi bổ sung của khoản đó vẫn ghi Nợ TK tạm ứng để TK tạm ứng về 0. Khoản đã chi bổ sung xong không bị ảnh hưởng. Muốn chuyển số dư Có TK tạm ứng cũ sang 3388 thì lập bút toán điều chỉnh riêng (phần mềm không tự chuyển).

**Điểm 3, trừ lương.** Đợt quyết toán chọn "Trừ vào lương" phải chọn khoản lương phải trả: máy chủ từ chối khi thiếu (400, lời báo tiếng Việt), khi khoản đó không phải dòng Có TK phải trả người lao động (vai trò `PAYROLL_PAYABLE`) của chính nhân viên, hoặc còn mở ít hơn số trừ. Hộp quyết toán bỏ lựa chọn "chưa ghép", báo khi nhân viên chưa có khoản lương còn mở. Khoản đã trừ lương trước đây (có hoặc không chọn khoản lương) giữ nguyên. Trừ tạm ứng trên bảng lương (PR 177) không đổi.

**Giới hạn.** Đảo chứng từ quyết toán chi vượt sau khi đã chi bổ sung thì 3388 của nhân viên còn dư Nợ đúng phần đã chi bổ sung; lập lại đợt quyết toán chi vượt thì dòng Có 3388 mới tự ghép với dòng Nợ đó.

**Kiểm thử thêm:** `AdvanceTests.Overspend_IsBookedToTheExcessPayable_PaidNowOrLater_LeavesNoOpenItems`, `Overspend_WithoutTheExcessRole_IsRefusedAndNamesTheRole`, `LegacyOverspend_OnTheAdvanceAccount_IsStillPaidAgainstTheAdvanceAccount`, `PayrollDeduction_RefusesAWageItemOfSomeoneElse_OrTooSmall`, sửa `FinalRound_KeepOnBalance_PayrollDeduction_AndSupplierPaidFromTheAdvance`; `CashRuleDefaultsTests` (12 nghiệp vụ, `CP-ADVX`, `BP-ADVX`). Kết quả CI: ghi ở PR.
