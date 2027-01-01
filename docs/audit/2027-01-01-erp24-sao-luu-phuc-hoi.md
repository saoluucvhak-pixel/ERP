# ERP 24 • Sao lưu, chép ngoài và phục hồi

Cơ sở: rà soát ERP 24 trên main a6f17cc95614 (PR 240). Chia ba PR xếp chồng.

## Bảng phát hiện (kiểm lại trên a6f17cc trước khi sửa)

| Phát hiện | Trên a6f17cc | Sửa ở |
|---|---|---|
| P0 tệp đổi một byte cùng độ dài trước sao lưu vẫn qua kiểm tra | Còn (test đỏ: IsValid=true) | PR 1 |
| P0 chép lại báo LastCopyOk với gói đã bị cắt | Còn (test đỏ: đích có tệp 3 byte) | PR 1 |
| P1 tệp ngoài snapshot vào gói, DbException quy thành 0 | Còn (test đỏ: AttachmentCount=2) | PR 1 |
| P1 ghi chú "Tự động theo lịch" làm bản tay bị dọn | Còn (Audit24: manual_kept=False) | PR 2 |
| P1 bản thiếu tệp đẩy bản đủ ra khỏi vòng giữ | Còn (theo mã) | PR 2 |
| P1 trùng tên, ghi đè đích, dọn nhầm tệp người khác | Còn (theo mã) | PR 1 (chép), PR 2 |
| P1 .verify-files-* bỏ dở không được dọn | Còn | PR 2 |
| P1 chuyển máy, cấu hình, khóa chủ | Còn | PR 3 (tài liệu, màn hình) |
| P1 IntegrationEndpoints 48 giờ theo bản mới nhất chỉ đọc header | Còn | PR 3 |

## PR 1 • Độ tin cậy của bản sao

- **Danh sách tệp theo đúng bản chụp.** SQLite: đọc bảng tệp đính kèm trên chính tệp chụp (Online Backup API). PostgreSQL: giao dịch REPEATABLE READ chỉ đọc, `pg_export_snapshot()`, đọc danh sách trên giao dịch đó và chạy `pg_dump --snapshot` cùng bản chụp. Tệp nằm trong kho mà bản chụp không có dòng thì không vào gói, không bị xóa, chỉ ghi `Extra`.
- **Staging, xóa đồng thời.** Dòng trong bản chụp mà tệp còn ở chỗ chờ hoặc chỗ cách ly thì đưa về vị trí chính thức trước khi đọc. Trong lúc đọc tệp, sao lưu giữ `AttachmentStore.Gate`; lượt dọn (`AttachmentCleanup.RunAsync`) chờ cổng này nên không chuyển tệp sang cách ly giữa chừng. Phần mềm không xóa tệp đính kèm có dòng.
- **Đối chiếu ba phía.** Khi đóng gói: mỗi tệp đọc theo luồng một lần, vừa chép vào gói vừa tính SHA-256, so dung lượng và mã băm với dòng CSDL. Khi kiểm tra và phục hồi: so lại dòng CSDL trong gói, manifest, byte đã giải ra. Nguyên nhân tách riêng: `Missing`, `Mismatch`, `Duplicate`, `Extra`, `Unreadable`, `Corrupt`, `Unverified`, `OldFormat`, `Database`. Tệp sai hoặc thừa bị bỏ khỏi thư mục phục hồi.
- **Không quy lỗi thành 0.** Sau khi nâng cấp bản chép, bảng tệp đính kèm luôn có; đọc lỗi là lỗi thật. Lúc tạo bản, lỗi đọc danh sách trong bản chụp dừng sao lưu (`BackupInvalid`) và dọn tệp tạm (kể cả `-wal`, `-shm` của bản chụp).
- **Trường mới của kết quả kiểm tra** (`BackupVerification`): `DatabaseValid`, `AttachmentStatus` (Complete, Incomplete, None), `RecoveryReady`, `Issues` (trang đầu 100 dòng), `IssueCount`, `ManifestVersion`, `RescueOnly`, `BackupId`. Số theo từng công ty: `CompanyChainCheck.AttachmentsExpected`, `AttachmentsOk`, `AttachmentsWithProblems`. Đọc đủ danh sách theo trang: `GET /api/admin/backups/issues?file=&skip=&take=`.
- **Cứu riêng CSDL.** `POST /api/admin/backups/restore` với `rescueReason`: chỉ khi CSDL đạt mà hồ sơ chưa đủ; kết quả ở `rescue-*.db` (PostgreSQL: cơ sở dữ liệu `_restored_`), chỉ kèm tệp đã khớp, nhật ký `backup.rescue` ghi lý do. Không có lý do thì từ chối. Không bao giờ bỏ qua lỗi toàn vẹn CSDL.
- **Dấu vết kiểm tra gắn với đúng tệp.** Lúc kiểm tra tính SHA-256 đúng các byte đã giải mã của tệp `.hakbk`, lưu kèm dung lượng, giờ ghi, tác nhân (lịch hay người dùng), kết quả vào hồ sơ `.hak-catalog/<tên>.json` cạnh bản sao lưu (không cần migration). Chép ra ngoài: so nguồn với dấu vết (thiếu dấu vết thì kiểm tra lại), chép ra tệp tạm riêng tạo mới độc quyền trong thư mục đích, đẩy xuống đĩa, đọc lại so đúng dấu vết rồi mới đổi tên, không ghi đè tệp khác nội dung. Nguồn đã đổi: không chép, giữ các bản ngoài đang có, tạo và kiểm tra bản mới rồi chép bản đó. `LastCopyOk` chỉ đúng khi bản đã kiểm được chép và đọc lại khớp.
- **Mốc trạng thái.** `LastSuccessUtc` giữ nghĩa cũ (CSDL của bản lịch đạt). Thêm `LastFullUtc` (đạt đủ, cả hồ sơ), `LastCopyVerifiedUtc`. Bản có CSDL đạt mà hồ sơ chưa đủ vẫn giữ lại để cứu sổ, có cảnh báo, không ghi là lần đầy đủ.

### Tương thích

- Gói cũ (chỉ CSDL, manifest phiên bản 1) vẫn kiểm tra và phục hồi được; luôn đối chiếu lại với CSDL trong gói nên gói cũ mang tệp đã hỏng trước lúc sao lưu cũng bị phát hiện.
- Phần đầu tệp thêm `BackupId`, `Origin`, `InstallationId` (tùy chọn, đã xác thực cùng phần đầu). Thuật toán mã hóa, định dạng khối không đổi; phiên bản cũ đọc tệp mới vẫn bỏ qua trường lạ.
- Trường API cũ giữ nguyên tên: `IsValid` = CSDL đạt và không có tệp hỏng, sai so với sổ, trùng; `MissingAttachments` = số tệp có dòng mà gói không có. Nay thiếu tệp làm `RecoveryReady=false`, nên `POST /restore` không còn phục hồi như bản đầy đủ khi thiếu tệp (trước đây cho phép); muốn lấy sổ thì cứu riêng có lý do.
- Tên tệp mới có mã riêng: `hak-backup-<giờ>-<8 ký tự>.hakbk`. Tên cũ vẫn đọc được.
- Test có mã băm giả (`Sha256 = "00"`) đã đổi sang mã băm thật; ca âm giữ riêng trong `BackupIntegrityTests`.

### Hoàn tác

Hoàn tác PR bằng revert. Hồ sơ `.hak-catalog` là tệp phụ, bản cũ của phần mềm bỏ qua; xóa thư mục đó không làm hỏng bản sao lưu.
