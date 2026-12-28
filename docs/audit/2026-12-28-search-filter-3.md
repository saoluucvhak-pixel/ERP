# Tìm kiếm, bộ lọc: đợt 3 — 28/12/2026

Chị duyệt bắt đầu đợt 3 ngày 28/12/2026 (theo kế hoạch tám đợt trong báo cáo khảo sát "Khảo sát tìm kiếm, bộ lọc, tính toán HAK Accounting"). Chị chọn **giữ bộ lọc đã lưu trên máy** như hiện nay (28/12/2026), nên đợt này không có migration.
Nhánh `claude/tim-kiem-bo-loc-dot-3` tách từ `main` tại `39422a0` (PR 182, đợt 1 và 2). Không đổi định khoản, số dư, chứng từ đã ghi sổ, phương pháp tính giá, thuế, dữ liệu lịch sử, phân quyền. Đợt 4 đến 8 chưa được duyệt.

## Ô tìm

Quy tắc chung của `web/src/filter.ts` và `src/Hak.Domain/Common/ListSearch.cs`, chạy chung bộ ca `tests/search-cases.json` (thêm 22 ca đọc, 41 ca khớp).

| Cách gõ | Nghĩa |
|---|---|
| `keo dam` | có cả hai từ (như trước) |
| `keo OR dam`, `keo \| dam` | có một trong hai (chỉ nhận `OR` viết hoa, `or` thường vẫn là một từ) |
| `-huy`, `NOT huy`, `-"đã hủy"`, `-(keo OR dam)` | không có. Dấu `-` chỉ là "không" khi đứng ngay trước chữ, ngoặc kép hoặc ngoặc; `Gỗ - dăm`, `-5tr` giữ như trước |
| `(keo OR dam) >5tr` | ngoặc để nhóm |
| `kh:KH01`, `kh:"Đại Hiệp"`, `kh: Đại` | đối tượng (cũng nhận `dt:`, `ncc:`) |
| `tk:131` | tài khoản bắt đầu bằng 131 (gồm 1311, 1312); `tk:"ngan hang"` tìm trong tên tài khoản |
| `vt:keo` | vật tư, hàng hóa |
| `so:0012` | số chứng từ |
| `10tr..50tr`, `>500tr`, `!=0` | số tiền (đợt 2), nay dùng được trong OR, NOT, ngoặc |

**Thứ tự ưu tiên:** NOT trước, rồi OR, cuối cùng các điều kiện đứng cạnh nhau là "và". `hiep keo OR dam` là hiep và (keo hoặc dam), như cách các ô tìm thông dụng hiểu.

**Cùng một dòng:** các trường `kh`, `tk`, `vt` đứng cạnh nhau phải đúng trên cùng một dòng chứng từ. Chứng từ có dòng Nợ 1311 của KH02 và dòng Có ngân hàng của KH01 thì `tk:131 kh:KH01` không khớp. Đối tượng ở đầu đơn, hóa đơn, phiếu kho được coi là của mọi dòng. Tương tự đợt 2, các điều kiện số tiền đứng cạnh nhau phải đúng trên cùng một số. `-kh:KH01` nghĩa là chứng từ không có dòng nào của KH01.

**Trường theo danh sách:** danh sách chỉ nhận trường nó có dữ liệu; gõ trường khác thì báo "Danh sách này không lọc theo tài khoản (tk:)" (máy chủ trả 422 như các điều kiện số tiền sai), không lặng lẽ ra rỗng.

| Danh sách | Trường |
|---|---|
| Chứng từ, chứng từ đã lập ở các màn nhập liệu | `tk`, `kh` (từng dòng), `so` |
| Hóa đơn mua, bán; đơn hàng; phiếu kho | `kh` (đầu chứng từ), `vt` (từng dòng), `so` |
| Lệnh thanh toán | `kh` (đối tượng, người thụ hưởng), `so` |
| Danh sách lọc trên máy (hợp đồng, tài sản…) | chưa nhận trường |

**Lỗi báo rõ:** thiếu hoặc thừa ngoặc, ngoặc rỗng, OR thiếu vế, NOT thiếu điều kiện, trường chưa có giá trị.

## Thanh lọc

- **Ngày nhanh** thêm: Hôm qua, Tuần trước (thứ Hai đến Chủ nhật), 7 ngày qua, 30 ngày qua (gồm hôm nay), Cả tháng này (ngày 1 đến cuối tháng). "Tháng này" giữ đầu tháng đến hôm nay như chị chốt 20/10/2026.
- **Điều kiện đang lọc:** dòng "Đang lọc" liệt kê từng điều kiện (ô tìm, ô chọn, lọc nhanh), mỗi điều kiện bỏ được riêng. Ô tìm có OR, NOT, trường, số tiền thì diễn giải bằng lời, ví dụ `tk:131 kh:"dai hiep"` → "tài khoản 131… và đối tượng có "dai hiep" (trên cùng một dòng)".
- **Bộ lọc đã lưu** (trên máy, theo người dùng, công ty, màn): đổi tên (không trùng tên khác), nhân bản ("(bản sao)", "(bản sao 2)"), ghim lên thanh lọc, đặt một bộ lọc mặc định (tự áp khi mở màn mà chưa lọc gì; mở từ màn khác có điều kiện riêng thì không đè), xóa. Lưu đè cùng tên giữ ghim và mặc định. Lưu nhớ đúng mốc ngày vừa bấm khi hai mốc trùng khoảng (thứ Hai: "Hôm nay" và "Tuần này").
- **Nút Thử lại:** danh sách hóa đơn, đơn hàng, phiếu kho, lệnh thanh toán, chứng từ đã lập tải lỗi vì mất mạng hoặc máy chủ bận thì có nút Thử lại; lỗi điều kiện nhập, thiếu quyền thì không.

## Kiểm tra

| Bộ | Kết quả |
|---|---|
| Domain (`dotnet test tests/Hak.Domain.Tests`) | 221/221 |
| Ca chung ô tìm (`ListSearchTests`, `filter.test.ts`) | đạt cả hai phía |
| Tích hợp mới `SearchFieldEndpointTests` + `ListPagingEndpointTests` | đạt trên SQLite và PostgreSQL 16 |
| Tích hợp SQLite đầy đủ | xem PR |
| Web `npm test` | 463/463; `npm run lint` sạch; `npm run build` đạt |
| E2E, PostgreSQL 18 đầy đủ, Windows | chạy trên CI của PR |

## Quy tắc rút ra

1. Trường ô tìm khai ở `FIELD_NAMES` (web) và `ListSearch.FieldNames` (máy chủ); danh sách khai trường nó nhận ở `ListSearch.Parse(text, ...)` và prop `fields` của `SmartFilter`, hai bên phải giống nhau.
2. Danh sách có dòng chi tiết đưa trường từng dòng qua `SearchRow` (`SearchRow.Of(...)`); chỉ đọc dòng chi tiết khi `ListSearch.UsesLines`.
3. Bộ lọc đã lưu vẫn ở máy (chị chốt 28/12/2026); thêm thuộc tính cho `SavedFilter` thì giữ được bộ lọc cũ không có thuộc tính đó.
4. Lỗi đọc danh sách cho thử lại qua `ErrorBox retry`, chỉ với danh sách có `useAction` riêng cho việc tải (không dùng chung với thao tác ghi).

## Ngoài phạm vi, đã biết

- Cú pháp ngày trong ô tìm (ví dụ `ngay:12/2026`) chưa làm; khoảng ngày vẫn chọn ở ô ngày và nút nhanh.
- Điều kiện số tiền theo từng dòng chứng từ (số tiền của dòng 131) chưa có; số tiền vẫn là số của cả chứng từ.
- Danh sách lọc trên máy chưa nhận trường; tạm ứng (`/advances/page`) chưa nhận trường.
- Đợt 4 đến 8 chưa được duyệt.
