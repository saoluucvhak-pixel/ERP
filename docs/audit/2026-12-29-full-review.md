# Rà soát toàn bộ phần mềm trên main (29/12/2026)

Nền: bắt đầu ở `main` `1d2553a`, đã hòa đến `537b34a` (PR 198 đến 201). Nhánh `claude/busy-faraday-0clacy`. Không có migration, không đổi cách hạch toán. Chưa đối chiếu dữ liệu thật (AWAITING_REAL_DATA_VALIDATION).

## Đã xem

- API: gọi mọi đường dẫn khi chưa đăng nhập, gửi nội dung rỗng tới mọi đường ghi.
- Giao diện: 220 màn, tab, báo cáo ở khổ máy tính, xem bằng ảnh chụp; 238 mục ở khổ 1366 px và 390 px, bắt lỗi trình duyệt và tràn ngang.
- Đọc mã: kết chuyển, khấu trừ và phân bổ thuế GTGT, thuế tài nguyên, thuế nhà thầu, gợi ý thuế TNDN, ngân sách, bộ phận, bảng tỷ giá, dự phòng, kiểm kê kho, tạm ứng nhiều đợt, lịch phân bổ, nhập chứng từ từ tệp.

## Đã sửa

1. **Kết chuyển bù kỳ trước tính kết quả hai lần.** Số kết chuyển là số dư lũy kế, nên khi quên tháng 2 mà đã kết chuyển tháng 3 thì tháng 3 đã gồm phần của tháng 2. Lập bù tháng 2 trước đây vẫn được và lãi bị ghi hai lần. Nay bị từ chối khi tạo nháp, gửi duyệt, duyệt, ghi sổ. Đảo riêng tháng 2 rồi lập lại vẫn được, vì khi đó tháng 3 không gồm phần này.
2. **Khấu trừ thuế GTGT cuối kỳ** có cùng lỗi, thêm hai trường hợp: nháp của kỳ khác chưa ghi sổ thì số của kỳ đang lập gồm cả phần đó; hóa đơn bị đảo sau khi lập nháp thì ghi sổ nháp là trừ quá số thuế còn lại. Màn xem trước nêu lý do và khóa nút lập.
3. **Kiểm kê kho điều chỉnh hai lần.** Hai biên bản cùng kho cùng thấy một khoản thiếu thì đều lập được phiếu điều chỉnh. Phiếu ghi lùi ngày sau khi xác nhận làm chênh lệch trên biên bản sai mà vẫn điều chỉnh theo số cũ. Nay xét lại lúc lập phiếu và lúc ghi sổ phiếu.
4. **Đổi cấp trên của bộ phận tạo vòng lặp trong quá khứ**, làm mất dòng trên báo cáo Kết quả theo bộ phận: xét vòng lặp ở mọi ngày hiệu lực.
5. **Nội dung gửi lên thiếu trường bắt buộc**: 61 đường ghi trả lỗi 500, nay trả 400 kèm tên trường thiếu.
6. **Giao diện**: ô đánh dấu nằm cạnh chữ, nút không bị kéo cao theo ô nhập, tiêu đề cột số thẳng hàng với ô nhập, màn trống có lời chỉ dẫn, chuyển màn thì về đầu trang, ô lọc bộ phận hiện "Tất cả". Bỏ ghi chú nội bộ và đường dẫn mã nguồn khỏi chữ người dùng nhìn thấy.
7. **Báo đã lưu trước khi bảng tải lại**: kiểm kê kho, thuế tài nguyên. Bấm ngay dòng đầu có thể mở nhầm biên bản cũ. Nay tải lại xong mới báo.
8. **Phân bổ chi phí sản xuất chung** mở từ ô tìm khi chưa đủ hai đối tượng tính giá thành: có lời giải thích thay vì màn không có khối nào.
9. **Ô lọc nhóm** chỉ gọi máy chủ khi có quyền `voucher.view`; trước đây thủ kho mở màn Kho phát sinh yêu cầu bị từ chối.

## Nhánh cũ còn commit chưa vào main

Lúc rà soát không có PR nào đang mở (PR 202 mở sau đó, của đợt khác). 12 nhánh còn commit riêng, không nhánh nào phải gộp, không xóa nhánh nào:

- `feat/followups`, `fix/audit-25-10`, `chore/lint-and-actions`, `feat/rebate-voucher-amendments`, `ccr-cac32296-dbzjjq`: đã gộp qua PR (gộp nén nên mã commit khác).
- `claude/quirky-dirac-mvvwwd`, `tidy-repo`, `ui-amis-style`, `feature/phan-quyen`: bản tháng 10, tính năng đã làm lại trên main.
- `release/1.0`: bộ cài NSIS thử, main dùng bộ cài Inno.
- `docs/prompt-phan-quyen-nhap-lieu-20261118`: một tệp prompt.
- `claude/mau-chung-tu`: chưa mở PR, trùng phần mẫu chứng từ Phụ lục I đã có trên main; bản sửa số phiên bản của phiếu sửa chữa main cũng đã có.

## Kiểm tra

Chạy trên bản đã hòa `326fa03`; PR 201 hòa sau chỉ đổi một tệp E2E, tệp đó chạy lại riêng.

- Quy tắc nghiệp vụ: 246/246. Tích hợp SQLite: 1207/1207. Tích hợp PostgreSQL 16: 1207/1207.
- Frontend: 510/510, lint 0, build đạt. Trình duyệt: 239/239.
- Dựng máy chủ: 0 lỗi, 0 cảnh báo.

## Còn mở

- Chưa đối chiếu dữ liệu thật.
- Bảng dòng hóa đơn còn cuộn ngang ở 1366 px.
- Vật tư đã xuất nhận thêm chi phí mua (landed cost) vẫn ghi theo cách cũ: đổi là đổi hạch toán, phải hỏi trước.
- Kỳ sau đã kết chuyển gồm cả kỳ trước thì bảng kiểm khóa kỳ của kỳ trước vẫn ghi chưa có chứng từ kết chuyển (mức cần xác nhận, không chặn, không sai số).

## Bổ sung khi tích hợp với main d9c7fba (29/12/2026)

- Hòa main mới (đã có PR 203, migration Phase73) vào nhánh, không xung đột.
- Kiểm kê, hàng thừa định giá theo đơn giá sổ: nếu sau khi xác nhận biên bản, số lượng sổ giữ nguyên nhưng giá trị sổ đến ngày kiểm kê đổi (đảo phiếu nhập rồi nhập lại giá khác, phân bổ chi phí mua, tính giá), lập phiếu điều chỉnh bị từ chối kèm giá trị cũ và mới; người dùng nhập giá trị hàng thừa thì lập được. Trước đây phiếu nhập hàng thừa lặng lẽ lấy đơn giá lúc xác nhận. Không đổi cách hạch toán.
- Dán Excel vào bảng kiểm kê: đổi số đếm mà không kèm cột giá trị thì bỏ giá trị hàng thừa đã gõ cho lượng cũ, quay về đơn giá sổ; cùng số đếm thì giữ.
- Ca kiểm thử thêm: hai biên bản cùng thấy một khoản thừa (điều chỉnh đúng một lần, tồn 12 tấn, 1.200.000 đồng); giá trị sổ đổi khi lượng giữ nguyên; hai kết nối cùng lập phiếu điều chỉnh một khoản thiếu (chỉ một người lập được); dán Excel đổi lượng thừa.

## Sửa tiếp sau khi gộp PR 204: kết chuyển, khấu trừ GTGT vẫn tính hai lần được (29/12/2026)

Lỗi do lần rà mã sau khi gộp tìm ra. `BalanceCover.UncoveredAsync` so số dư tại ngày chứng từ kỳ sau, nên khi có phát sinh ghi sổ sau chứng từ đó (hóa đơn ghi thêm ngày 31/3 sau khi đã kết chuyển hoặc khấu trừ tháng 3, hoặc kỳ sau nữa mới chỉ chuyển chi phí sản xuất) số dư lại đủ và lập bù kỳ trước vẫn qua.

Thêm `BalanceCover.ConsumedAsync`, xét sau phép kiểm cũ: với mỗi tài khoản, lấy chứng từ kỳ sau đã ghi sổ muộn nhất có dòng trên tài khoản đó; chỉ phần số dư đến hết kỳ này ghi sổ từ lúc đó trở đi (ví dụ đảo riêng kỳ này rồi lập lại) mới còn chuyển được. Dùng ở kết chuyển (lúc lập và lúc ghi sổ) và khấu trừ GTGT (xem trước, lúc lập và lúc ghi sổ). Hai dòng ghi sổ cùng một thời điểm không coi là trước nhau, để không chặn nhầm. Không migration, không đổi cách hạch toán.

Ca kiểm thử: `ClosingChain137Tests.ClosingAnEarlierPeriodLate_IsRefused_EvenWhenEntriesBookedAfterTheLaterClosingRefillTheAccount`, `…_WhenTheNewestLaterVoucherOnlyMovesProductionCosts`, `VatTests.PeriodEndOffset_IsNotCountedTwice_WhenInvoicesBookedAfterTheLaterOffsetRefillTheAccounts`.

