# ERP 27, nhóm 2: kiểm soát thanh toán ngoại tệ theo hóa đơn — 01/01/2027

`AWAITING_REAL_DATA_VALIDATION`. Không migration, không quyền mới, không đổi định khoản.

## Lỗi 1: thu, chi ngoại tệ nhận tài khoản không phải tiền

Gọi thẳng API với TK doanh thu làm tài khoản tiền thì xem trước, lập nháp và ghi sổ đều chạy: sổ ghi Nợ doanh thu, công nợ giảm, không có dòng tiền. Màn hình đã lọc đúng nhưng máy chủ chỉ hỏi tài khoản có theo dõi công nợ hay không.

- `FxPaymentService.CashAccountProblem`: phải là tài khoản tiền (`CashKind`), đang dùng, là tài khoản chi tiết.
- Dùng ở xem trước, lập nháp, và lúc gửi duyệt, duyệt, ghi sổ (`CheckCashAccounts`), nên chặn cả nháp lập từ trước.
- Chỉ áp cho nguồn `HAK.FXPAY` và thu, chi ngoại tệ có chiết khấu. Bù trừ công nợ không có dòng tiền nên không áp.
- Tài khoản chưa có chỗ khai loại ngoại tệ riêng, nên không kiểm "TK này chỉ nhận USD".

## Lỗi 2: chiết khấu và lỗ tỷ giá dùng chung tài khoản

Khai lỗ tỷ giá và chiết khấu thanh toán cùng một TK chi phí tài chính thì phiếu thu đúng bị từ chối ghi sổ, vì hai dòng bị cộng làm một. `PaymentDiscountService.FxDiscountLine` lấy đúng dòng chiết khấu; kiểm tra ghi sổ, bảng giải trình tỷ giá và hai báo cáo chiết khấu cùng dùng.

## Kiểm thử

- `FxTests.PaymentAccount` (viết trước, hỏng trên bản cũ): BANKUSD thu 10.080.000, giảm phải thu 10.000.000, lãi 80.000; TK doanh thu, chi phí, ngừng dùng, tổng hợp bị từ chối; nháp cũ không ghi được, không có phân bổ.
- `TradeTests.PaymentDiscount_ForeignReceipt_…`: hai hóa đơn, 1.960 USD tiền thật, 2.000 USD giảm nợ, chiết khấu 1.000.000, lỗ 196.000; tài khoản chung và riêng; sau khi đảo về 0.
- Ca có sẵn vẫn đạt: chi theo bình quân, trả hết không dư lẻ (`TG02`, `LargeUsdBalance`), số dư đổi sau xem trước (`TG03`), đánh giá lại rồi thu rồi đảo (`TG04`), phí ngân hàng (`TG07`).

## Quay lui

Gỡ bản sửa là đủ, không có dữ liệu mới. Chứng từ đã ghi sổ sai từ trước không bị sửa; báo cáo chỉ đọc ở nhóm 3 liệt kê để kế toán xem.
