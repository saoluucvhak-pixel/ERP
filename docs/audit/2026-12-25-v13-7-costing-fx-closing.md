# Giá vốn, giá thành, khấu hao, đánh giá lại ngoại tệ, kết chuyển (prompt V13.7) — 25/12/2026

`AWAITING_REAL_DATA_VALIDATION`: chỉ thử bằng dữ liệu giả lập. Số trong bảng là số minh họa, không phải kết quả trên sổ doanh nghiệp. Chưa có xác nhận chuyên môn.

Phạm vi: 26 ca mới của V13.7 so với V13.6 (mục 11.7, 21.3, 21.4, 22.3, 22.4, 27.4).

## Từng ca

Loại: **Lỗi** = tái hiện được bằng ca thử trên mã cũ hoặc thấy chắc chắn khi đọc mã; **Chính sách** = kết quả phụ thuộc cách làm doanh nghiệp chọn; **Đã có** = kiểm soát có sẵn, nay có ca thử.

| Ca | Loại | Trước | Nay | Mã chính | Ca thử |
|---|---|---|---|---|---|
| GV-A | Lỗi | Đảo phiếu xuất FIFO đưa hàng về cuối hàng đợi, lần xuất sau lấy sai giá | Hàng về đúng lớp cũ, đúng thứ tự; phiếu đảo ghi trước bản này giữ cách đọc cũ | `Costing.cs`, `StockService` | `GvA_*` |
| GV-B | Chính sách | Hàng đã chuyển sang kho khác mà chưa bán: phần chênh giá hóa đơn vào giá vốn | **Chị chọn 25/12/2026:** đi theo hàng sang kho nhận, chỉ phần đã xuất hẳn vào giá vốn (làm trong PR 136) | `StockService.TraceAsync` | `GvB_*` |
| GV-C | Lỗi | Kho bình quân tháng: phần chênh giá bị tính hai lần khi tính giá cuối tháng | Chia đúng một lần, kể cả hóa đơn sang tháng sau | `StockService` | `GvC_*` |
| GV-D | Chính sách | Kho bình quân coi phần còn lại như FIFO | **Chị chọn 25/12/2026:** chia theo tỷ lệ còn lại của kho | `Costing.AverageRemaining` | `GvD_*`, `AverageRemaining_*` |
| GT-A | Lỗi | Phần lẻ dưới một đồng làm vòng chia không dừng | Từ chối trước khi chia; phép chia luôn dừng | `ProductionCostService.Spread` | `GtA_*` |
| GT-B | Lỗi | Chênh tổng bằng 0 thì không chỉnh từng phiếu | Từng phiếu về giá thành thực tế, phần đã bán vào giá vốn | `ProductionCostService` | `GtB_*` |
| GT-C | Lỗi | Tính theo bản xem trước đã cũ vẫn ghi | Từ chối khi chi phí đổi, kể cả tổng không đổi | `Seen.Require`, dấu bản xem trước | `GtC_*` |
| GT-D | Lỗi | Hủy lần tính sau khi đã bán làm lệch tồn kho và giá vốn | Tồn kho và giá vốn hoàn lại cùng nhau | `ProductionCostService.ReverseAsync` | `GtD_*` |
| GT-E | Một phần | Bản xem trước không cho biết giá thành gồm nguồn nào | Bảng nguồn (dở dang đầu, vật liệu, khấu hao, khác) cộng đúng số dư 154. **Chưa tự tách** chi phí chung cố định do chạy dưới công suất (ví dụ 100.000 thành 60.000 vào giá thành và 40.000 vào giá vốn) | `ProductionCostPreview.Sources` | `GtC_*`, `FullChain_*` |
| KH-A | Lỗi | Hệ số giảm dần quá lớn khấu hao vượt nguyên giá | Không cho lập thẻ có hệ số sai; thẻ cũ dừng ở cơ sở khấu hao | `Assets.cs`, `AssetService` | `KhA_*`, `DepreciationTests` |
| KH-B | Chính sách | Thẻ ghi theo quý, đổi bộ phận giữa quý: cả quý theo bộ phận cuối | **Chị chọn 25/12/2026:** chia theo từng tháng sử dụng (làm trong PR 136) | `AssetService.ExpenseSharesAsync` | `KhB_*` |
| KH-C | Lỗi | Sửa tỷ lệ từ tháng 4 xóa luôn lịch tháng 7 | Lịch sau giữ nguyên, có xem trước; muốn thay thì chọn rõ | `SetExpenseSplitsAsync` | `KhC_*` |
| KH-D | Lỗi | Báo cáo nửa tháng cộng khấu hao hai lần | Theo ngày ghi sổ, mỗi khoản một lần | `ExpenseAllocationAsync` | `KhD_*` |
| KH-E | Lỗi | Sổ tài sản tại ngày cũ hiện theo trạng thái hôm nay | Có "Sổ tài sản tại ngày", khớp đối chiếu; danh mục thẻ tách riêng | `BookAsync`, `Assets.tsx` | `KhE_*`, E2E `v137` |
| KH-F, SO02 | Đã có | Chia 1.000 cho 3 kỳ ra 333, 334, 333 (làm tròn lũy kế) | Giữ nguyên chính sách, thêm ca thử | `CumulativeTarget` | `KhF_*` |
| FX-A | Lỗi | Mỗi loại tiền một tỷ giá, ra 759 triệu | TT99: nhập tỷ giá riêng từng tài khoản ngân hàng kèm nguồn, ra 758 triệu. TT133 không cho, vì Điều 52 dùng một ngân hàng | `FxService.PlanAsync` | `FxA_*`, `FxAB_*`, E2E `v137` |
| FX-B | Lỗi | Không loại được phần nợ đã trích dự phòng | TT99: loại 4.000 trong 10.000 USD, lãi 1.800.000; bắt buộc ghi căn cứ. Không tự suy tỷ lệ từ số dự phòng trên sổ | `FxExclusion.ForeignAmount` | `FxB_*`, E2E `v137` |
| FX-C | Lỗi | Còn 0,01 USD, giá trị ghi sổ 0: lặng lẽ bỏ qua | Hiện giá trị mới 250, chặn ghi cho tới khi ghi lý do; lý do vào danh sách loại trừ. Tài khoản tiền thì đánh giá bình thường | `FxRevaluationRow.Unresolved` | `FxC_*` |
| FX-D | Lỗi | API nhận lệnh không có dấu bản xem trước | Bắt buộc; dấu gồm từng khoản, phần loại, loại khoản, tài khoản nhận chênh lệch | `Seen.Require`, `FxService` | `FxD_*` |
| FX-E, KC-A | Lỗi | Mỗi bước kết chuyển một đích: 413 lỗ vẫn về 515 | Bước có thêm tài khoản nhận khi dư Nợ. Lãi 30 lỗ 12 ra lãi 18; đảo chiều ra lỗ 18; 12 và 12 ra 0. Đánh giá lại công nợ không vào dòng tiền | `ClosingStep.DebitTargetAccountId` | `RevaluationAccount_*` (hai chế độ) |
| KC-B | Một phần đã có | Kỳ trước chưa kết chuyển thì số dồn sang kỳ này mà không nói | Bản xem trước nêu từng tài khoản và số tiền. Ghi thêm sau kết chuyển: bảng kiểm đã báo, nay có ca thử | `ClosingService.PreviewInfoAsync` | `PriorBalances_*` |
| KC-C | Đã có | | Giá thành 72, đơn giá 6, giá vốn 30, tồn 42, lợi nhuận trước thuế 28 (triệu) | xuyên phân hệ | `FullChain_*` |
| KC-D | Đã có | | Vật liệu thêm 12: 84, 7, 35, 49, 23; chạy lại không ghi thêm; khóa kỳ thì bị chặn | xuyên phân hệ | `FullChain_*` |
| KC-E | Một phần | | Khớp sổ kho, sổ tài sản, sổ cái, B01, B02, B03. **Chưa đưa** B09, Excel và bản chốt vào đúng chuỗi này; các phần đó có ca thử riêng ở V13.6 | | `FullChain_*` |
| KC-F | Đã có | | Chuỗi trên chạy ở TT99 và TT133, SQLite và PostgreSQL | | xem Kiểm thử |

CP01 (chi phí mua phân bổ vào giá hàng) và CP02 vẫn chờ chị quyết như đã nêu ở V13.5. CP03, CP04 cùng dạng tính với KC-C, KC-D.

## Căn cứ đã đọc

- TT99/2025, TK 413 mục 1.5.1 và 1.5.2 (Công báo 1571+1572, trang 87): tiền gửi không kỳ hạn theo tỷ giá của ngân hàng nơi mở tài khoản; không đánh giá lại phần nợ phải thu đã trích lập dự phòng; lãi, lỗ vào 515, 635 và trình bày số thuần.
- TT133/2016, Điều 52 mục 1.4.2: một tỷ giá của ngân hàng thường xuyên giao dịch; bù trừ Nợ, Có trên 413 rồi mới chuyển 515 hoặc 635. Không có hai ngoại lệ trên.

## Việc người dùng cần làm

- Bộ quy tắc kết chuyển đang dùng **không tự đổi**. Muốn 413 lỗ về 635 thì lập phiên bản mới ở Thiết lập → Hạch toán tự động; mẫu gợi ý đã điền sẵn 515 và 635. Bước này phải đứng trước bước kết chuyển 515, 635.
- Tỷ giá phải là tỷ giá mua bán chuyển khoản trung bình. Phần mềm không tự lấy tỷ giá từ mạng.

## Giới hạn

- Phiếu đảo FIFO ghi trước bản này giữ thứ tự lớp cũ, không tính lại sổ cũ. Đổi phương pháp giá sang FIFO: lớp dựng lại có khớp giá trị sổ hay không chưa kiểm tra.
- Hủy giá thành khi hàng đã xuất ở kỳ sau: phần chênh vào kỳ tính giá thành.
- Kho bình quân tháng tính tỷ lệ còn lại theo thứ tự ghi; nhập sau lần xuất trong cùng tháng không chia ngược.
- Thẻ giảm dần cũ có hệ số sai dừng ở cơ sở khấu hao nhưng vẫn hết trước lịch.
- Kết chuyển 413 theo từng tháng thì B02 năm có thể có cả lãi và lỗ của các tháng khác nhau. Muốn số thuần cả năm trên một dòng, gắn nhãn DGL cho tài khoản nhận (V13.6).
- Các ca TT99, TT133 ghi thẳng chi phí sản xuất vào 154; chưa thử đường qua 621, 622, 627 của TT99.

Migration: `Phase43CostEvidence`, `Phase44ClosingLossTarget` (SQLite và PostgreSQL). Không đổi quyền của vai trò mặc định.

## Kiểm thử

| Bộ | Kết quả |
|---|---|
| Domain | 170/170 |
| Tích hợp, SQLite | 759/759 |
| Tích hợp, PostgreSQL 16 | 759/759 |
| Giao diện, đơn vị | 233/233; build đạt; lint 0 |
| Giao diện, trình duyệt thật (E2E) | 117/117, gồm ba ca mới ở `v137.e2e.mjs` |

Tính bằng tay để so: các số kỳ vọng trong ca thử lấy từ prompt hoặc tính độc lập, không chép từ kết quả phần mềm. Các ca giá vốn, giá thành và khấu hao đã chạy đỏ trên mã cũ trước khi sửa; các ca FX và KC cần trường mới nên mã cũ không biên dịch được, kết luận "Lỗi" ở đó dựa trên đọc mã.

Chưa kiểm tra: dữ liệu thật, hai người thao tác đồng thời trên các luồng mới, nâng cấp một bản dữ liệu đang dùng trên Windows.
