# Rà soát đợt 23, nhóm 1: kiểm soát đợt chuyển số đầu kỳ (01/01/2027)

Nguồn: ERP-23-prompt.md, ERP-23-ra-soat.md, bộ thử ERP-23.zip (Audit23.cs, More23.cs, Policy23.cs). Mốc so sánh 2bacb1d, main khi bắt đầu 98c6fcb.

## Tái hiện trên main 98c6fcb (trước khi sửa)

Chép ba tệp .cs của bộ thử vào `tests/Hak.Integration.Tests` trên bản sao, chạy `--filter FullyQualifiedName~Audit23`. Kết quả y hệt rà soát:

| Ca | Kết quả trên 98c6fcb |
|---|---|
| Nhập cùng tệp CASH 10 triệu hai lần, mỗi lần lập, gửi, duyệt, ghi sổ | Lần hai vẫn tạo chứng từ; CASH 20 triệu; đối chiếu 9 khớp, 0 cảnh báo, 0 lệch |
| OPB Nợ OPEN 50 triệu, chưa có phiếu kho | OPEN 50 triệu, INV 0; checklist báo xong; đối chiếu 9 khớp |
| Nhập lặp cả OPB và phiếu kho | INV 100 triệu, OPEN 0; đối chiếu 9 khớp |

## Sửa

1. **Đợt chuyển số** (`OpeningBatch`, migration `Phase81OpeningBatches`, chỉ thêm bảng mới): công ty, ngày cắt, năm tài chính, đồng tiền, nguồn, mã lô, phiên bản, người lập, người kiểm, trạng thái (Đang khai, Đã kiểm, Đã bỏ), phân hệ áp dụng, kho, TK trung gian, số dòng của nguồn cũ, tổng kiểm soát dư Nợ, dư Có theo từng tài khoản. Công ty mới xác nhận không có số đầu kỳ kèm lý do. Mỗi ngày cắt một đợt còn hiệu lực; bổ sung thì sửa khai báo (phiên bản tăng). Khai đợt: `voucher.create`. Kiểm đợt: `voucher.approve` và `report.view`, khác người lập khi công ty bắt hai người; chỉ kiểm được khi đối chiếu ở trạng thái "Đã đối chiếu". Không thêm quyền, không đổi quyền mặc định (chị chọn phương án 1 ngày 01/01/2027).
2. **Chống nhập lặp** (`CatalogImportService.OpeningControl.cs`):
   - Gửi lại đúng cùng yêu cầu vào cùng đợt (cùng nội dung, không phụ thuộc thứ tự dòng, cùng lý do) chỉ trả chứng từ hoặc phiếu đã có. Kiểm lại trong giao dịch ghi; chỉ mục duy nhất lọc `released_at IS NULL` chặn hai phiên cùng tạo.
   - Tệp có dòng giống hệt chứng từ số dư đầu kỳ còn hiệu lực của cùng năm (hoặc dòng phiếu nhập tồn đầu kỳ cùng kho, vật tư, lô, số lượng, giá trị, TK trung gian): liệt kê từng chứng từ nghi trùng và số dư dự kiến so với tổng kiểm soát; không có lý do thì không nhập. Có lý do (lô bổ sung hợp lệ) thì nhập, lý do ghi vào diễn giải để người duyệt thấy và vào nhật ký kiểm toán.
   - Không khóa mọi OPB cùng ngày: chứng từ khác không trùng dòng nào chỉ được nêu trong ghi chú.
   - Chứng từ của lần nhập đã bị hủy hoặc đảo thì lần nhập đó hết hiệu lực: đảo rồi nhập đúng là lần mới.
   - Nhập vào đợt: ngày số dư phải đúng ngày cắt; tồn kho phải dùng TK trung gian của đợt và kho đã khai; đợt đã kiểm phải mở lại mới nhập bổ sung.
3. **Đối chiếu ba nguồn** (`OpeningReconciliationService`): thêm mục "Tổng kiểm soát của đợt chuyển số và sổ cái", tách dư Nợ, dư Có theo tài khoản và đối tượng; tài khoản có số dư đầu kỳ mà đợt không khai cũng là chênh lệch; so số dòng nguồn cũ với số dòng chứng từ đã ghi sổ. TK trung gian khai trong đợt luôn được xét, kể cả khi chưa có phiếu nhập nào dùng nó; kho khai trong đợt phải có phiếu nhập tồn đã ghi sổ đúng ngày cắt. Phân hệ chưa có sổ chi tiết (dở dang sản xuất) được báo rõ giới hạn.
4. **Bốn trạng thái** của đối chiếu: Chưa áp dụng, Chưa đủ dữ liệu, Có chênh lệch, Đã đối chiếu. Chưa khai đợt mà đã có số đầu kỳ thì "Chưa đủ dữ liệu", không suy là khớp.
5. **Danh sách thiết lập**: bước số dư đầu kỳ chỉ xong khi đợt đã được kiểm (hoặc xác nhận không có số đầu kỳ) và không có chứng từ số dư đầu kỳ, chứng từ đảo của nó, chứng từ trước ngày cắt hay phiếu nhập tồn đầu kỳ ghi sổ sau lúc kiểm. Đợt đã kiểm ở năm đầu thì các năm sau không phải nhập lại.
6. **Giao diện**: màn Số dư ban đầu có bảng Đợt chuyển số (khai, sửa, kiểm, mở lại, bỏ; dán tổng kiểm soát từ Excel). Thẻ nhập số dư, tồn kho có ô chọn đợt (ngày theo ngày cắt, TK trung gian theo đợt) và ô lý do khi có nghi trùng. Bảng đối chiếu hiện trạng thái và đợt.

## Sau khi sửa

Kiểm thử hồi quy `OpeningBatch23Tests` (5 ca, assert nghiệp vụ thay cho dòng in của bộ thử):

| Ca | Trước sửa | Sau sửa |
|---|---|---|
| Cùng tệp CASH lần hai | Tạo chứng từ, 9 khớp | Không lý do: không tạo, nêu chứng từ nghi trùng; gửi lại vào cùng đợt (kể cả đổi thứ tự dòng): trả chứng từ cũ |
| Lô bổ sung có lý do | (không phân biệt) | Tạo được; CASH 20 triệu lệch tổng kiểm soát 10 triệu → "Có chênh lệch", không kiểm được đợt; sửa tổng kiểm soát 20 triệu → "Đã đối chiếu" |
| OPB OPEN 50 triệu chưa khai đợt | 9 khớp, checklist xong | "Chưa đủ dữ liệu", checklist chưa xong |
| Khai đợt K1, OPEN, INV 50 triệu, chưa có phiếu kho | 9 khớp | "Có chênh lệch": thiếu phiếu kho K1, OPEN lệch 50 triệu, INV 0 so với 50 triệu |
| Sau khi nhập và ghi sổ 10 đơn vị 50 triệu | 9 khớp | "Đã đối chiếu", kiểm được đợt, checklist xong |
| Nhập lặp cả OPB và phiếu kho (có lý do) | INV 100 triệu, 9 khớp | OPEN 0, sổ kho khớp sổ cái, nhưng INV 100 triệu lệch tổng kiểm soát 50 triệu → "Có chênh lệch" |
| Đảo OPB sai rồi nhập đúng | | Được; lần nhập cũ hết hiệu lực |
| Công ty mới không có số đầu kỳ | | Bắt buộc lý do; không nhập được vào đợt đó; kiểm xong checklist xong |

Chạy lại bộ thử ZIP trên nhánh: Duplicate lần hai `committed=False`; báo cáo có `OPENING_BATCH=Warning` (chưa khai đợt); Both: `done=False`, lần nhập lặp bị chặn. Ca kho ngừng dùng, phương pháp giá tương lai, năm 2031 chưa mở, quyền report.view thuộc nhóm 2 và 3 (PR riêng).

## Tác động dữ liệu lịch sử, khôi phục

- Migration chỉ tạo bốn bảng mới (`opening_batches`, `opening_batch_totals`, `opening_batch_warehouses`, `opening_batch_entries`), không sửa bảng, số dư hay chứng từ đã có. Khôi phục: `Down` xóa bốn bảng.
- Công ty đã có OPB mà chưa khai đợt: bảng đối chiếu chuyển sang "Chưa đủ dữ liệu" và bước số dư đầu kỳ của danh sách thiết lập thành chưa xong cho tới khi khai và kiểm đợt. Đây là báo cáo nghi vấn, không tự sửa dữ liệu cũ.
- Lời gọi API cũ (không gửi đợt, không lý do) vẫn chạy như trước, trừ khi tệp có dòng giống hệt chứng từ đã có: nay phải ghi lý do.

## Chưa làm, cần chủ nghiệp vụ

- Chưa chạy PostgreSQL, E2E cục bộ (máy không có trình duyệt Playwright); chạy trên CI.
- Đối chiếu công nợ theo chứng từ, tuổi nợ, nguyên tệ; tồn theo lô, sê-ri, đơn vị quy đổi; TSCĐ theo nguyên giá, hao mòn; tiền gửi từng tài khoản: dùng lại các mục của Trung tâm đối chiếu tại ngày cắt như trước, chưa thêm tổng kiểm soát theo từng đối tượng, lô.
- Chưa cập nhật CLAUDE.md, STATUS.md (PR 239 đang sửa CLAUDE.md), sẽ làm sau khi gộp.
