# Đợt hoàn thiện trước khi thử dữ liệu thật (26/12/2026)

Yêu cầu viết trên nền `dc68e2f`. Làm tiếp trên nhánh của PR 138, tức `dc68e2f` cộng bốn nâng cấp và chuẩn nhập liệu, vì mục 1 và mục 2 của yêu cầu này đã làm ở đó. Không migration trong phần mới. Mọi số trong tài liệu là số thử.

## Mục 1 và mục 2: đối chiếu với phần đã có

| Yêu cầu | Tình trạng |
|---|---|
| `ItemSelect` ở năm màn | Đã có, thêm ba màn khác |
| Phím tắt dùng chung ở sáu màn | Đã có. Đợt này sửa phím Insert: thêm dòng ngay, không chậm một nhịp |
| Cảnh báo chưa lưu ở mười form | Đã có |
| Tổng tạm tính, dán Excel hợp đồng và định mức, nhắc nghi trùng | Đã có |
| `Discounts.tsx`, `Trade.tsx` không dùng `Number()` cho tiền và số ngày | Đã có |
| `MoneyInput` ở Chứng từ, Thu chi, Hóa đơn, Vay, Tạm ứng | Đã có, và ở các form tiền khác |
| Làm sạch khoảng trắng không ngắt, dấu trừ kiểu chữ in | Đã có |

Chi tiết: `2026-12-26-input-standards.md`.

## Mục 3: chuyển lãi, lỗ năm trước 4212 sang 4211

**Trên màn Kỳ kế toán** có khung gợi ý theo từng năm. Khung chỉ hiện khi năm mới đã bắt đầu và còn việc phải làm. Bấm xem trước, kiểm hai dòng bút toán, rồi tạo chứng từ nháp. Người dùng tự gửi duyệt, duyệt và ghi sổ.

| Tình huống | Phần mềm làm gì |
|---|---|
| Năm trước còn kỳ mở | Nói còn mấy kỳ, từ kỳ nào. Không cho lập |
| Năm trước khóa hết, 4212 còn số dư | Cho lập. Lãi: Nợ 4212, Có 4211. Lỗ: ngược lại. Ngày ghi sổ là ngày đầu năm |
| Đã có chứng từ chuyển chưa ghi sổ | Chỉ đường mở chứng từ đó, không lập thêm |
| Đã ghi sổ đúng số | Báo đã chuyển, không lập thêm |
| Kế toán đã lập tay bút toán giữa hai tài khoản | Coi là đã chuyển. Số khác số dư đầu năm thì báo lệch bao nhiêu |
| Năm trước được mở lại hoặc số đổi khi bản nháp đang chờ | Gửi duyệt, duyệt, ghi sổ đều bị chặn, phải lập lại |
| Đảo chứng từ chuyển | Lập lại được |
| Năm đầu dùng phần mềm | Lấy số từ chứng từ số dư đầu kỳ |
| Kỳ đầu năm mới đã khóa | Nói rõ lý do, không lập được |
| Trong năm có chứng từ khác ghi vào 4212 (ví dụ chia lãi) | Vẫn cho lập, kèm nhắc xem lại |

- Số dư theo từng đối tượng thì chuyển theo từng đối tượng.
- Tài khoản lấy theo hai vai trò tùy chọn mới `YEAR_RESULT_CURRENT`, `YEAR_RESULT_PRIOR`. Chưa khai thì dùng 4212 và 4211, là số hiệu chung của danh mục TT99 và TT133 đi kèm.
- Quyền: xem cần quyền xem chứng từ, lập cần quyền lập chứng từ. Không thêm quyền mới, không đổi vai trò.
- Loại chứng từ là phiếu kế toán thường (`GJ`), không phải kết chuyển (`CLS`).

## Bổ sung: mục trên bảng kiểm đóng kỳ

Khóa kỳ đầu năm mà quên bút toán này thì phải mở lại kỳ mới ghi được. Bảng kiểm nay có mục **Lãi, lỗ năm trước đã chuyển sang lũy kế** (`YEAR_RESULT`):

- Hỏi ở **kỳ đầu năm** và **kỳ cuối năm**. Các kỳ giữa năm không nhắc lại.
- Mức "Cần xác nhận": chưa chuyển, chứng từ chưa ghi sổ, số đã chuyển lệch số dư đầu năm, hoặc năm trước còn kỳ chưa khóa. Vẫn khóa được khi ghi lý do.
- Đã chuyển đủ thì đạt. Không có số phải chuyển, hoặc công ty không tách 4211 và 4212, thì không có mục này.
- Màn Kỳ kế toán: mở bảng kiểm thì cuộn tới bảng, cột Chi tiết xuống dòng thay vì khuất bên phải.

## Giới hạn

- **Bảng biến động vốn chủ sở hữu (B09):** hàm hiện có cộng phát sinh Nợ và Có của cả nhóm 421. Bút toán chuyển nằm trong nhóm này nên làm tăng cả cột tăng lẫn cột giảm cùng một số, số cuối kỳ vẫn đúng. Bút toán lập tay trước đây cũng vậy. Đã sửa cùng ngày, xem `2026-12-26-b09-equity-421.md`.
- Năm có chuyển chế độ kế toán: áp dụng hồ sơ chuyển chế độ trước, rồi mới chuyển lãi, lỗ.
- Chưa đối chiếu dữ liệu thật: `AWAITING_REAL_DATA_VALIDATION`.

## Kết quả kiểm thử

| Bộ kiểm thử | Kết quả |
|---|---|
| Domain | 170/170 đạt |
| Tích hợp trên SQLite | 849/849 đạt, có 9 ca mới ở `YearResultTransferTests` |
| Tích hợp trên PostgreSQL 16 | 849/849 đạt |
| Ca đơn vị của giao diện | 260/260 đạt |
| Ca chạy trên trình duyệt (E2E) | 134/134 đạt, có ca mới `v140.e2e.mjs` |
| `oxlint` | 0 lỗi, 0 cảnh báo |
| Gói `index` | 94,61 kB, không gói nào vượt 500 kB |

`LedgerInvariants` được kiểm ở cuối các ca chuyển lãi, chuyển lỗ và ca đảo rồi lập lại.
