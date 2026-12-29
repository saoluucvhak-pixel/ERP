# Quyết định cuối của báo cáo khảo sát: nhóm 1 đến 4 — 29/12/2026

Chị duyệt ngày 29/12/2026: nhóm 1 đến 3 theo đề xuất, nhóm 4 chọn phạm vi đánh giá lại (khoản mục tiền tệ, phải thu, phải trả ngoại tệ, vay ngoại tệ) và đồng ý hai điểm còn lại. Không migration, không quyền mới, không đổi định khoản, số dư, chứng từ đã ghi sổ, phương pháp tính giá, thuế. Test chỉ dùng số liệu giả.

| Nhóm | Quyết định | Trước | Sau | Test |
|---|---|---|---|---|
| 1 | 2: tiền dòng hợp đồng | 1 × 10.005 giảm 10% lưu 9.004,5 | 9.004 như hóa đơn; USD làm tròn 2 số lẻ; phụ lục cộng đúng phần chênh đã làm tròn | `ContractRoundingTests` (2 ca đỏ trên mã cũ) |
| 2 | 7, 8: thiếu sao kê | TK tiền gửi có phát sinh mà chưa có sao kê vẫn Khớp, chỉ có ghi chú; giao dịch sau ngày cuối sao kê bị bỏ | Dòng Cảnh báo "Thiếu sao kê" theo tài khoản; bảng kiểm `BANK_STATEMENT_MISSING` cần lý do, không chặn | `BankCloseDecisionTests`, `TradeTests.Reconciliation`, `ClosingChain137Tests` (đổi kỳ vọng Khớp thành Cảnh báo) |
| 2 | 9: bút toán gợi ý | Mức Chênh lệch, mỗi chứng từ gợi ý đếm là một đối tượng lệch | Mức Cảnh báo, chỉ đếm tài khoản lệch; ghi chú hướng dẫn chọn ngày kết thúc sớm hơn | `TradeTests.ReconcileSuspectLimit` |
| 2 | 10: dấu bảng kiểm | Thay nháp A bằng nháp B, cùng số lượng, vẫn dùng được lý do cũ | Dấu gồm Id và phiên bản chứng từ của mục cần xác nhận | `BankCloseDecisionTests` |
| 2 | (mục 21) lọc Chờ xử lý | Dòng chờ ở phần chưa tải thì mục bị ẩn | Máy chủ trả `carryOverCount`, `warningCount`; web lọc theo số đếm | `reconcile.test.ts` |
| 3 | 11: K1 | Nợ kho rồi Có kho 50 triệu bằng chứng từ thường: Khớp | 2 dòng Cảnh báo cần xác minh, không cộng thành 100 triệu lệch; bảng kiểm `INVENTORY_DIRECT` | `TradeTests.K1_…` |
| 3 | 12: V1 | Ghi Có TK vay cho KH01 chưa có khế ước: Khớp | Cảnh báo "Tài khoản vay chưa gắn khế ước" theo đối tượng và dòng không đối tượng; bảng kiểm `LOAN_UNLINKED` | `LoanTests.V1_…` |
| 3 | 13: T1 | TK nguyên giá mặc định dư 80 triệu, chưa có thẻ: Khớp | Cảnh báo "Tài khoản tài sản chưa gắn thẻ"; `ASSET_GL` không chặn vì lý do này; bảng kiểm `ASSET_NO_CARD` | `TradeTests.T1_…` |
| 4 | 15, 16: FX01 | Mọi dòng có mã ngoại tệ đều được đánh giá lại; doanh thu bị nâng | Chỉ tiền, công nợ phải thu phải trả, TK gốc vay và lãi vay phải trả của khế ước, TK gắn nhãn `KMTT`; tài khoản khác hiện là "chỉ tra cứu" | `FxTests.Fx01_…` |
| 4 | 18: FX02 | Ghi bổ sung sau lần chạy vẫn Ok; chạy lại cùng ngày bị chặn | Bảng kiểm báo lần chạy đã cũ (cần lý do, không chặn); cho chạy bổ sung cùng ngày với đúng tỷ giá cũ khi còn chênh | `FxTests.Fx02_…` |
| 4 | 17: FX03 | Thu ghi lùi ngày làm đổi giá xuất của phiếu chi đã ghi mà không ai thấy | Danh sách phiếu chi lệch giá bình quân (đối chiếu Tiền, bảng kiểm `FX_AVERAGE_SHIFT`), không tự sửa phiếu | `FxTests.Fx03_…` |

## Cần biết khi dùng

- TK vay chưa lập khế ước mà có số dư ngoại tệ nay không được đánh giá lại cho tới khi gắn nhãn `KMTT` hoặc lập khế ước. Màn Ngoại tệ ghi rõ dòng nào chỉ tra cứu.
- TK 138, 338, 244 có ngoại tệ mà không theo dõi công nợ cũng cần nhãn `KMTT` nếu là khoản mục tiền tệ.
- Ứng trước nhận hàng trên TK công nợ vẫn theo quy tắc cũ (không đánh giá, trừ khi xác nhận phải hoàn bằng tiền); chưa đối chiếu lại với TT99, TT133.
- Kiểm vay chưa gắn khế ước chỉ xét tài khoản gốc của các khế ước đã lập.
- Lần chạy bổ sung tỷ giá cùng ngày là một lần chạy riêng, hủy theo thứ tự mới trước.

## Đã chạy

Build 0 cảnh báo; domain 246/246; tích hợp SQLite toàn bộ cho nhóm 1 đến 3: 1206/1208, 2 ca cũ đổi kỳ vọng theo quyết định 7 rồi đạt; sau nhóm 4: 157 ca đối chiếu, khóa kỳ, ngoại tệ, vay đạt; web 509/509, lint, tsc, build đạt. PostgreSQL, E2E chạy trên CI.
