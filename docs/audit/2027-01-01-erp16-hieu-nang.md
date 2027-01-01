# ERP 16–21, mục 21: đo rồi mới tối ưu kiểm kê và lãi lỗ hợp đồng — 01/01/2027

Nhánh `claude/erp16-hieu-nang` (từ main `fa91807`). Không migration, không chỉ mục, không đổi kết quả.

## Đo trước khi sửa

Đo phần xử lý trong bộ nhớ (truy vấn CSDL giống nhau ở hai bản), .NET 10 Release, máy 4 nhân của phiên làm việc, dữ liệu ngẫu nhiên cố định hạt giống.
Mỗi vật tư trung bình 10 biến động, 5 % có dòng đảo. Chương trình đo không nằm trong repo (để ở thư mục dự án, `erp/erp16/bench21-Program.cs`).

| Phép đo | Dòng | Biến động / hợp đồng | Trước: trung vị / p95 (ms) | Sau: trung vị / p95 (ms) | Cấp phát trước / sau (KB) | Kết quả giống |
|---|---:|---:|---:|---:|---:|---|
| Kiểm kê, so số sổ (`RequireCurrentAsync`) | 100 | 1.005 | 1,69 / 1,74 | 0,28 / 0,32 | 17 / 53 | có |
| | 1.000 | 10.050 | 28,16 / 33,20 | 1,35 / 6,48 | 171 / 577 | có |
| | 10.000 | 100.500 | 5.353,88 / 5.508,59 | 14,20 / 47,51 | 1.718 / 5.788 | có |
| Lãi lỗ hợp đồng, hợp đồng chỉ có chi phí | 100 dòng bán | 20 | 0,04 / 0,06 | 0,01 / 0,02 | 2 / 1 | có |
| | 1.000 | 200 | 3,38 / 3,47 | 0,16 / 0,21 | 18 / 10 | có |
| | 10.000 | 2.000 | 7,78 / 48,67 | 0,41 / 0,53 | 125 / 100 | có |

Kiểm kê là chỗ đáng sửa: biên bản 10.000 dòng mất khoảng 5 giây mỗi lần lập phiếu điều chỉnh và ghi sổ. Lãi lỗ hợp đồng chỉ vài mili giây; sửa vì rẻ và đọc rõ hơn.
Cấp phát bản sau lớn hơn vì dựng bảng tổng theo vật tư; vẫn dưới 6 MB ở 10.000 dòng.

## Sửa

- `InventoryCountService.RequireCurrentAsync`: cộng số sổ theo vật tư một lần (vẫn bỏ phiếu của chính biên bản và dòng đảo của chúng), thay vì quét lại danh sách cho từng dòng.
- `ContractProfitService.RunAsync`: chỉ tải vật tư có trên dòng hóa đơn của kỳ và đối tác của các hợp đồng có trong kết quả (trước: cả danh mục công ty); hợp đồng chỉ có chi phí tìm bằng tập mã đã có doanh thu (trước: `lines.All` cho từng hợp đồng);
  tài khoản cha của chi phí chung tra bằng bảng (trước: `all.First` trong vòng lặp). Hợp đồng chỉ có chi phí trực tiếp vẫn có dòng.

Số truy vấn không đổi. Số dòng đọc từ CSDL của lãi lỗ hợp đồng giảm theo cỡ danh mục vật tư và đối tác; chưa đo trên dữ liệu thật vì ERP chưa có số liệu.

## Test

Không có ca đỏ mới vì kết quả không đổi; giữ nguyên các ca hiện có: `InventoryTests.InventoryCount*`, `InventoryLotTests`, `TradeTests.ContractProfit*` đạt (SQLite). PostgreSQL chạy trên CI.

## Migration (kiểm, không sửa)

Rà soát đếm 122 tệp migration SQLite và 112 PostgreSQL, cùng đến Phase79; khác số là do phần khởi tạo của từng hệ. Lần này không thêm migration. Chưa chạy nâng cấp, khôi phục trên PostgreSQL ngoài CI.

## Hoàn tác

Revert commit.
