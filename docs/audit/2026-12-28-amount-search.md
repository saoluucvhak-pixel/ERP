# Tìm, cộng theo số tiền dùng tổng Nợ lưu sẵn (migration Phase69) — 28/12/2026

Chị duyệt ngày 28/12/2026: "làm đi em, thêm migration" (việc còn mở của đợt 7, `docs/audit/2026-12-28-perf-7.md`).

## Thay đổi

- Cột mới `vouchers.total_debit_stored`: tổng bên Nợ của các dòng chứng từ, lưu sẵn. Chỉ là bản sao để tìm và cộng; **không đổi định khoản, bút toán, số dư, sổ, báo cáo**. Số hiện ở danh sách vẫn là tổng cộng từ dòng như cũ.
- Migration `Phase69VoucherDebitTotal`, SQLite và PostgreSQL (lúc đầu đặt tên Phase65; main nhận Phase66 đến 68 trong lúc chờ gộp nên em sinh lại migration nối sau chúng):
  - thêm cột, điền số cho mọi chứng từ đã có bằng cách cộng bên Nợ của dòng;
  - trigger khóa sổ chặn mọi cột của chứng từ đã đảo, nên trong lúc điền số SQLite bỏ tạm rồi tạo lại trigger, PostgreSQL tắt tạm rồi bật lại (trong cùng giao dịch của migration);
  - trigger khóa sổ mới khóa thêm cột tổng khi chứng từ đã ghi sổ, ở cả hai CSDL (`ImmutabilityParityTests` so hai bên).
  - `Down` trả trigger về như cũ rồi xóa cột.
- `VoucherTotalsInterceptor` (chạy trước lớp khóa sổ): mỗi lần dòng chứng từ thêm, sửa số tiền hay bên Nợ/Có, xóa, thì tính lại cột tổng của chứng từ đó; dòng thay đổi mà chưa nạp chứng từ hay đủ dòng thì đọc phần còn lại trong CSDL. Dòng chỉ đổi được khi chứng từ còn nháp, nên chứng từ đã ghi sổ không bao giờ bị ghi lại cột này.
- Tìm chứng từ (`VoucherSearch`): có điều kiện số tiền thì đọc cột tổng thay vì đọc dòng; điều kiện số tiền ở tầng AND ngoài cùng (`ListSearch.RequiredAmounts`, không trong OR, NOT) lọc luôn ở CSDL, sau đó vẫn so đủ ở máy chủ như cũ. Có `tk:`, `kh:` thì cũng lọc số tiền ở CSDL trước.
- Dòng Cộng của màn Chứng từ (đợt 6) cộng cột tổng thay vì đọc dòng.
- Giới hạn mới phát sinh: tổng Nợ một chứng từ không quá 900.000 tỷ đồng (giới hạn chung của cột số tiền, `HakDbContext.DecimalLimits`).

## Kết quả đo (mili giây, `tools/Hak.Bench`, CSDL nháp dữ liệu giả, máy cloud 4 CPU)

| Việc | SQLite 100k trước | SQLite 100k sau | PG 10k trước | PG 10k sau |
|---|---:|---:|---:|---:|
| Tìm theo số tiền (`>500tr`) | 831 | 25 | 112 | 3 |
| Tìm khoảng số tiền và chữ (`100tr..200tr ban`) | – | 25 | – | 4 |
| Tìm `tk:ar >500tr` | – | 27 | – | 8 |
| Cộng tổng Nợ mọi chứng từ khớp, cả năm | 933 (đo lại cách cũ cùng lượt) | 133 | 41 (cách cũ cùng lượt) | 11 |
| Cộng tổng Nợ, lọc 1 tháng | 50 | 21 | 7 | 4 |

Hai cách cộng cho cùng một tổng (260.197.612.000 đ ở 100k, 34.996.550.000 đ ở 10k). Các việc khác không đổi so với đợt 7.

Chạy migration trên CSDL SQLite 30.000 chứng từ đã ghi sổ (đưa về migration ngay trước rồi nâng lên): xong ngay, thời gian chủ yếu là khởi động công cụ (khoảng 9 giây, bằng lần chạy không có gì để làm); 0 chứng từ lệch giữa cột tổng và tổng cộng từ dòng.

## Đã chạy

- Domain tests 246/246 (thêm `RequiredAmounts_TakesOnlyTopLevelAndConditions`, 9 ca).
- `VoucherTotalsTests`, SQLite và PostgreSQL:
  - cột tổng theo đúng qua lập nháp, sửa nháp, thêm, sửa, xóa dòng trực tiếp không nạp chứng từ, ghi sổ, đảo; câu lệnh trực tiếp sửa cột của chứng từ đã ghi sổ, đã đảo bị CSDL chặn;
  - migration (đưa về migration ngay trước rồi nâng lên) điền đúng cho chứng từ ghi sổ, đã đảo, chứng từ đảo, nháp nhiều dòng; sau đó vẫn khóa;
  - 16 truy vấn số tiền (>, >=, <, <=, =, !=, khoảng, OR, NOT, kèm chữ) và `tk:CASH >200` cho đúng kết quả như cộng từ dòng.
  - Bỏ interceptor và câu điền số thì cả 3 ca hỏng.
- `LedgerInvariants` thêm bất biến 6 (cột tổng bằng tổng cộng từ dòng), chạy ở 45 tệp test tích hợp.
- ImmutabilityParity, SearchField, ListSums, OpeningReversal, DatabaseMove (SQLite và PostgreSQL); Import, JsonExchange (SQLite).
- Toàn bộ test tích hợp hai CSDL và e2e: theo CI của PR.

## Lưu ý khi dùng thật

Migration chạy khi mở phần mềm bản mới như các migration trước. Em không chạy trên cơ sở dữ liệu thật. Nên sao lưu trước khi cập nhật như mọi lần nâng bản.
