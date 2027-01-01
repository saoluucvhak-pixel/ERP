# ERP 16–21, mục 18: đảo chi phí ghi sau khi lệnh đã trả vật tư về kho — 01/01/2027

Nhánh `claude/erp16-dao-cuoc-tra-vat-tu` (từ main `fa91807`). Anh chọn **cách 1** ngày 01/01/2027. Không migration. Bổ sung cho L9 (`2026-12-31-l9-noi-phieu-tra.md`, mục "Cần biết khi dùng", ý đầu).

## Lỗi (đã tái hiện trên main)

Nhập 1/3 100 tấn 1.000.000; xuất hết cho lệnh A 2/3; phân bổ cước 100.000 ngày 10/3 (hàng đã xuất hết nên cả 100.000 vào 154 của A, `IssueCostAdjustments` trên dòng xuất A);
A trả 40 tấn ngày 12/3, phiếu trả lấy giá bình quân phần lệnh giữ **gồm cả cước** nên là 440.000; đảo cước ngày 15/3.

| Sau khi đảo | 154 lệnh A | 152 | Thẻ giá thành A |
|---|---:|---:|---:|
| Trả 5/3, trước cước (đúng cả trước bản sửa) | 600.000 | 400.000 | 600.000 |
| Trả 12/3, sau cước, **trước bản sửa** | 560.000 | 440.000 | 560.000 |
| Trả 12/3, sau cước, **sau bản sửa** | 600.000 | 400.000 | 600.000 |

Tổng vẫn 1.000.000 và đối chiếu kho, bất biến sổ đều khớp, nên chỉ kiểm từng nơi nhận mới thấy. Nguyên nhân: `StockService.ReverseValueAdjustmentsAsync` không có điều chỉnh giá trị tồn nào
thì chỉ gọi `ReverseIssueCostAdjustmentsAsync`, ghi âm toàn bộ phần của dòng xuất A; phần 40.000 phiếu trả đã mang về lô của nó vẫn nằm trong 152.

## Quy tắc (cách 1)

Khi đảo chứng từ nguồn (phân bổ chi phí mua, chênh giá hóa đơn mua, chiết khấu mua, giá thành thực tế: cùng đường `ReverseValueAdjustmentsAsync`), phần đã vào dòng xuất cho lệnh mà
phiếu trả vật tư ghi **sau** đó đã mang về kho theo giá phiếu trả thì theo tiếp từ lô của phiếu trả như L9:

| Hàng trả lại lúc đảo | Gỡ phần đó ở |
|---|---|
| Còn trong kho | Giá trị lô phiếu trả (`StockValueAdjustments` âm) |
| Đã xuất cho lệnh khác đang chạy, phiếu sửa chữa đang mở | 154 của lệnh đó, `IssueCostAdjustments` âm vào dòng xuất mới |
| Đã bán, xuất khác | Giá vốn |
| Lệnh đã hoàn thành, phiếu đã đóng, kỳ giá thành đã chốt | Chặn đảo như L8, bảo lập chứng từ điều chỉnh |

Lệnh A chỉ gỡ phần nó còn giữ. Bút toán đảo chứng từ nguồn vẫn ghi Có cả phần của dòng xuất A; phần phiếu trả đã mang được ghi Nợ lại TK nơi nhận của A, Có tồn kho (RepriceShift số âm),
rồi phần đã xuất tiếp đi theo nơi nhận mới như L8.

**Cách tìm phần phiếu trả đã mang** (`StockService.ReturnCarriedAsync`, không cần mốc thời gian): theo hàng của phiếu nhập như lúc ghi sổ (`TraceAsync`, nay ghi thêm `Returned`: dòng xuất, lô phiếu trả, lượng).
Phần phiếu nhập trong dòng xuất = lượng còn ở lệnh + các phần đã theo phiếu trả. Lượng của dòng điều chỉnh (`Quantity`) là phần lệnh còn giữ lúc ghi chứng từ nguồn, nên các phiếu trả đầu tiên đủ phần chênh là
phiếu trả trước (đã được L9 chia lúc ghi), các phiếu sau là phiếu trả đã mang khoản này; mỗi phiếu mang phần tiền theo lượng, như giá phiếu trả. Chỉ dòng điều chỉnh ghi vào đúng TK nhận hàng của dòng xuất
(cùng điều kiện giá phiếu trả, `ProductionOrderService.IssueAdjustmentsAsync`); phần vào giá vốn không bị phiếu trả mang đi nên không đổi.

## Test (SQLite)

`tests/Hak.Integration.Tests/ProductionCostTests.Erp16.cs`, 9 ca, 7 đỏ trên main (2 ca trả trước cước vốn đã đúng), 9 xanh sau sửa:

| Ca | Kết quả sau đảo |
|---|---|
| Trả trước/sau cước × bình quân tức thời/FIFO | A 600.000, kho 400.000, thẻ giá thành 600.000, phần còn trả được 60 tấn 600.000 |
| Hàng trả xuất tiếp 30 tấn cho lệnh B đang chạy | A 600.000, B 300.000 (−30.000), lô trả −10.000 |
| Hàng trả đã bán | A 600.000, giá vốn 440.000 → 400.000 |
| Trả hai lần, trước và sau cước (bình quân, FIFO) | A 600.000, lô 1 không đổi, lô 2 −20.000 |
| Bình quân cuối tháng (tính giá tháng 3, cước 10/4, trả 12/4) | A 600.000, kho 400.000 |

Mọi ca kết thúc bằng đối chiếu kho và `LedgerInvariants`. Các ca L8, L9 cũ đạt không sửa.

## Chưa làm, cần biết

- Đích danh: phần trả chia theo lượng dòng xuất, không theo từng lô (giới hạn L9 giữ nguyên; không đổi chính sách đích danh). Chưa có ca thử riêng.
- Phiếu trả lập nháp **trước** khi ghi chứng từ nguồn rồi ghi sổ **sau**: giá phiếu trả không gồm khoản này nhưng vẫn bị coi là đã mang. Cùng nhóm giới hạn nháp của L9.
- Không sửa số đã ghi; ERP chưa có số liệu cũ (anh nói 30/12/2026) nên không cần kiểm soát tạm thời trên dữ liệu thật.

## Hoàn tác

Revert commit; không migration, không đổi dữ liệu đã ghi.
