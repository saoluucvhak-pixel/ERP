# Sổ chi tiết theo mẫu S35, S36, S37, S51, S52, S61, S62, S63 — 27/12/2026

Hình mẫu: Phụ lục III Thông tư 99/2025, Công báo 1575+1576; cách ghi ở số 1577+1578. Với tám mẫu này, các mẫu sổ của Phụ lục III đã có đủ trên phần mềm. Mẫu chứng từ của Phụ lục I chưa làm.

Nơi mở: Tổng hợp, Sổ chi tiết theo mẫu. Ô tìm chức năng (Ctrl+K) gõ `s35` đến `s63` mở thẳng từng sổ. Màn hình, bản in và Excel dùng chung cột khai ở `web/src/bookform.ts`.

| Mẫu | Lấy số từ | Người dùng chọn |
|---|---|---|
| S35 Bán hàng | Hóa đơn bán đã ghi sổ, giá vốn của phiếu xuất | Vật tư, dịch vụ |
| S36 Chi phí sản xuất, kinh doanh | Sổ cái | Tài khoản; chia cột theo tài khoản con hoặc đối ứng |
| S37 Thẻ tính giá thành | Lần tính giá thành còn hiệu lực | Cách chia dở dang |
| S51 Vốn đầu tư của chủ sở hữu | Sổ cái tài khoản 411 | Không |
| S52 Chi phí đầu tư xây dựng | Sổ cái tài khoản 241, phân loại theo công trình | Công trình |
| S61 Thuế GTGT, phương pháp trực tiếp | Sổ cái tài khoản thuế phải nộp | Tài khoản thuế |
| S62, S63 Thuế GTGT được hoàn, miễn giảm | Dòng nhập theo văn bản cơ quan thuế | Không |

Máy chủ: `src/Hak.Application/Books` (`DetailBookService`, `ConstructionService`, `VatReliefService`), API `/api/books/...`.

## Cách ghi

- **S35**: doanh thu không gồm thuế GTGT nên cột Thuế để trống. Trả hàng, giảm giá ở cột 5. Hóa đơn bị đảo ghi số âm vào ngày đảo, sổ tháng trước không đổi. Đơn giá là giá sau chiết khấu trên hóa đơn. Hàng tính tiền theo BDMT thì số lượng là BDMT. Chưa có giá vốn (dịch vụ, chưa gắn phiếu xuất, chưa tính giá cuối tháng) thì giá vốn và lãi gộp để trống, màn hình nêu lý do. Dòng hóa đơn không chọn vật tư không nằm ở sổ nào, màn hình nêu số tiền.
- **S36**: mẫu có bảy cột chia. Nhiều tài khoản hơn thì cột cuối là Khác, người dùng đổi được các cột còn lại. Bút toán có nhiều tài khoản đối ứng thì chia theo tỷ lệ, tổng các cột luôn bằng số tiền của dòng. Chia theo tài khoản đối ứng thì số dư và phần ghi Có chỉ có tổng.
- **S37**: khoản mục là tài khoản nguồn của bút toán chuyển chi phí (621 vào nguyên liệu, vật liệu). Phần mềm chỉ có tổng dở dang cuối kỳ, nên cách chia dở dang do người dùng chọn: chỉ ghi tổng, tính hết vào nguyên liệu, hoặc theo tỷ lệ chi phí. Bản in ghi cách đã chọn. Dở dang đầu kỳ lấy theo thẻ kỳ trước.
- **S51**: 4112 là thặng dư vốn, 4113 quyền chọn chuyển đổi trái phiếu, 4118 vốn khác, còn lại là vốn góp.
- **S52**: sau khi ghi sổ, từng dòng của tài khoản 241 được chia cho công trình và nội dung chi phí, tổng các phần phải bằng số tiền của dòng. Chứng từ đảo tự theo chứng từ gốc. Phân loại không đổi bút toán và có ghi nhật ký. Bàn giao, quyết toán ghi ở cột Ghi chú và trừ vào số dư; khi đó số dư chỉ có tổng, vì sổ cái không cho biết phần giảm thuộc nội dung nào.
- **S61**: phần trả bằng tiền ở cột đã nộp. Mọi thay đổi khác, kể cả được miễn, ở cột phải nộp có dấu.
- **S62, S63**: số đã hoàn, đã miễn giảm không được lớn hơn số được hoàn, được miễn giảm tại bất kỳ ngày nào. Không sửa, không xóa; ghi sai thì hủy kèm lý do. S62 báo khi khác tiền hoàn trên sổ cái.

Quyền: xem sổ cần `report.view`. Khai công trình, phân loại cần `voucher.create` hoặc `config.manage`; ghi S62, S63 cần một trong hai quyền đó hoặc `tax.result`. Không tạo quyền mới.

## Dữ liệu

Migration `Phase51DetailBooks` (SQLite và PostgreSQL): `construction_projects`, `construction_costs`, `vat_relief_entries`; bảng cuối có trigger chặn sửa số và xóa. Chuyển nơi lưu dữ liệu tự chép ba bảng này.

## Kiểm thử

- 958/958 ca tích hợp trên SQLite; 199/199 ca domain; 365/365 ca frontend; lint 0.
- PostgreSQL 16: chạy 65 ca chọn lọc (sổ chi tiết, sổ bán hàng, thẻ giá thành, chuyển dữ liệu, khóa kỳ, trọn năm), đạt hết. Bộ đầy đủ chưa chạy trên máy.
- Giao diện: đủ mọi tệp E2E, 186 ca; bốn ca mới ở `detailbooks.e2e.mjs` xem số, in, xuất Excel và nhập liệu của tám sổ.

## Giới hạn

- Chưa đối chiếu với sổ in từ phần mềm cũ, chưa chạy trên dữ liệu thật.
- S36 không có tên phân xưởng trong dữ liệu, bản in chừa chỗ ghi tay.
- Lần tính giá thành ghi trước khi phần mềm lưu nguồn chi phí thì không lập được thẻ S37, phải tính lại.
- Sau khi hòa PR 146, 150 đến 155: ba ô chọn tài khoản (S36, S61, cột tài khoản) là ô gõ để tìm, vẫn chọn được tài khoản tổng hợp; tệp E2E đổi tên thành `detailbooks`.
