# Sửa lỗi Cao, Trung bình từ đợt rà mã Open Code Review — 29/12/2026

Chị chọn "Sửa cả Cao và Trung bình" ngày 29/12/2026. Đợt này sửa 13 lỗi (1 Cao, 12 Trung bình) trên main sau PR 204. Không có migration, không thêm quyền, không đổi định khoản. Lỗi Cao về kết chuyển, khấu trừ GTGT tính hai lần (`BalanceCover`) không nằm trong đợt này (phiên khác sửa).

| Mức | Lỗi | Sau khi sửa | Test |
|---|---|---|---|
| Cao | Lệnh bán hàng, phiếu giao hàng lặng lẽ bỏ dòng có số lượng gõ sai hoặc còn hai cách hiểu ("1.200?") | Ô trống hoặc 0 mới bỏ dòng; ô gõ sai báo lỗi theo dòng (`optionalQuantity`, `Revenue.tsx`) | `money.test.ts`, `inputguards.test.ts` |
| TB | Lập đơn mua từ đề nghị: thuế suất "10%" thành không thuế | `optionalRate` báo lỗi theo dòng; ô dùng `QtyInput` (`PurchaseRequests.tsx`) | `inputguards.test.ts` |
| TB | Quyết toán tạm ứng: thuế suất, tiền thuế gõ sai thành trống, 0 | `optionalRate`, `optionalAmount` báo lỗi theo dòng (`Advances.tsx`) | `money.test.ts`, `inputguards.test.ts` |
| TB | Đề nghị mua hàng không chặn mất dữ liệu đang nhập | `useOpenGuard` cho biểu mẫu và phần lập đơn mua; hỏi `confirmDiscard` trước khi Đóng, Sửa bản khác, nhận dòng lập sẵn, mở dòng khác, Thôi | `inputguards.test.ts` |
| TB | Lãi lỗ theo hợp đồng: chi phí chung cộng cả kết chuyển nên về 0 khi kỳ đã kết chuyển | Bỏ chứng từ kết chuyển và đảo của kết chuyển, như `TaxAppendixBuilder.NetDebitAsync` (`ContractProfitService`) | `TradeTests.ContractProfit_…` |
| TB | Báo cáo thu tiền tính phiếu thu đã đảo, bỏ sót thu ngoại tệ | Bút toán đảo trừ lại vào ngày đảo; thêm thu ngoại tệ theo hóa đơn (`HAK.FXPAY`, `HAK.PAYDISC` mã `FX:`), bỏ phần chiết khấu thanh toán (`SalesReportService.CollectionsAsync`) | `TradeTests.Collections_…` |
| TB | Trả dăm nhiều lần: BDMT, chiết khấu chia theo từng lần, trả hết còn dư | Theo lũy kế, lần trả hết nhận phần còn lại (`DrynessCalculator.ProRataPart`, `InvoiceService.ReturnedBeforeAsync`); báo cáo dăm giữ số của hóa đơn trả hàng | `DrynessTests.ProRataPart_…`, `TradeTests.PurchaseReturn_InSeveralParts_…` |
| TB | Mốc hợp đồng nhận cả hóa đơn trả hàng, giảm giá, chứng từ đảo | Chỉ nhận chứng từ có dòng tiền mặt, tiền gửi; từ chối chứng từ đảo và chứng từ của hóa đơn (`ContractService.RecordPaymentFromVoucherAsync`) | `TradeTests.Milestone_FromPostedReceipt_…` |
| TB | Chiết khấu thanh toán hóa đơn ngoại tệ cộng dòng thu hộ | Loại `IsPassThroughFee` (`PaymentDiscountService.ForeignDiscountAsync`, `DiscountReportService`) | `TradeTests.PaymentDiscount_ForeignCurrencyInvoice_LeavesPassThroughFeesOutOfTheBase` |
| TB | Đảo phiếu dăm chưa đo làm mất BDMT tạm tính | Dòng đảo lấy đúng số tạm tính của dòng gốc với dấu ngược; dòng đảo và dòng đã đảo không vào cột chưa đo (`DrynessService.EstimateAtTime`) | `DrynessIntegrationTests.ReversingUnmeasuredLines_…` |
| TB | Tự đăng ký mã xác thực từ internet chỉ bằng mật khẩu | Chặn `/api/me/totp/begin`, `/confirm` khi vào từ internet (`RemoteAccess.HandleAsync`) | `RemoteAccessTests.OwnCertificate_…` |
| TB | Đổi thư mục chép sao lưu tự động từ internet | Chặn ghi `/api/admin/backups/auto-config`, `/auto-run` khi vào từ internet | `RemoteAccessTests.OwnCertificate_…` |
| TB | Dịch vụ nền HĐĐT chạy bằng quyền tài khoản đã khóa | Người yêu cầu bị khóa thì không gửi, lệnh lùi giờ (`EInvoiceWorker.RunOnceAsync`) | `TradeTests.EInvoice_BackgroundWorker_SkipsALockedRequester_…` |

## Cần biết khi dùng

- Tài khoản chưa bật mã xác thực phải vào mạng nội bộ để bật mã rồi mới làm việc từ internet. Tắt mã từ ngoài rồi muốn bật lại cũng phải vào mạng nội bộ.
- Báo cáo thu tiền: phiếu thu đảo sang kỳ sau thì kỳ sau có số âm của khách đó. Bù trừ công nợ (`HAK.OFFSET`) chưa tính là thu tiền, cũng chưa nhận làm mốc thanh toán hợp đồng; muốn tính thì hỏi chị.
- Trả dăm: hóa đơn trả hàng nháp cũng tính vào lũy kế; hủy một nháp ở giữa thì các lần sau giữ số đã tính. Phần BDMT của hàng mua theo số lượng (đo ở phiếu nhập) chưa đổi sang lũy kế.

## Quy tắc rút ra

1. Ô số tùy chọn ở web (thuế suất, tiền thuế, số lượng được phép bỏ dòng) đọc bằng `optionalRate`, `optionalAmount`, `optionalQuantity`: gõ sai thì báo lỗi theo dòng, không coi `null` của `parseMoney` là "để trống".
2. Biểu mẫu nhiều dòng mở bằng một biến trạng thái dùng `useOpenGuard`, và mọi chỗ thay hay đóng biểu mẫu hỏi `confirmDiscard` trước.
3. Chia một giá trị của dòng gốc cho nhiều lần trả thì tính theo lũy kế (`DrynessCalculator.ProRataPart`), lần cuối nhận phần còn lại.
4. Báo cáo cộng phát sinh tài khoản chi phí, doanh thu phải bỏ kết chuyển và đảo của kết chuyển; báo cáo theo loại chứng từ phải trừ bút toán đảo (loại REV) của chứng từ gốc.
5. Dòng đảo kho (`ReversesMovementId`) lấy lại đúng số của dòng gốc, không tính như một biến động mới.
6. Thao tác quản trị làm máy chủ mở kết nối hay ghi tệp tới đường dẫn người dùng nhập, và đăng ký lớp xác thực thứ hai, chặn khi vào từ internet ở `RemoteAccess.HandleAsync`.
7. Dịch vụ nền chạy bằng quyền của người yêu cầu phải kiểm `User.IsActive` trước khi làm.
