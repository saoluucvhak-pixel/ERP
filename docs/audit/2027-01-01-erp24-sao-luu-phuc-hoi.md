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

## PR 2 • Vòng đời và nơi lưu

- **Nguồn do hệ thống ghi.** Mỗi bản có `BackupId`; bản lịch ghi `Origin = scheduled` và `InstallationId` (mã riêng của cài đặt, lưu trong tệp cấu hình sao lưu tự động của máy) ở phần đầu tệp và hồ sơ; bản làm tay ghi `manual`. Lượt dọn không còn suy từ ghi chú, tên hay giờ ghi tệp: bản tay ghi chú "Tự động theo lịch" vẫn còn sau chín vòng dọn. Tuổi tính theo giờ tạo trong phần đầu tệp.
- **Chính sách giữ** (`BackupRetention`). Không bao giờ tự xóa: bản làm tay, bản không rõ nguồn (do phiên bản cũ tạo, mặc định giữ), bản đã ghim, bản của máy khác, bản đang chờ chép, 7 bản lịch mới nhất, 7 bản lịch đầy đủ mới nhất, bản đầy đủ gần nhất ở từng nơi. Bảy bản thiếu tệp liên tiếp không loại bản đủ cuối. Ở nơi chép, bản là đầy đủ khi hồ sơ ghi đã chép đúng dấu vết tới đó.
- **Ghim** trước khóa sổ, nâng cấp: `POST /api/admin/backups/pin` (bắt buộc lý do, có nhật ký). **Xem trước** danh sách dọn kèm lý do: `GET /api/admin/backups/prune-preview`. Mỗi lần dọn ghi nhật ký `backup.prune` với tên tệp và lý do.
- **Ghi tệp.** Bản mã hóa ghi ra `.writing-<mã tác vụ>.part` tạo mới độc quyền, đẩy xuống đĩa rồi đổi tên không ghi đè; chỉ dọn tệp tạm do chính tác vụ đặt. Tên bản mang mã riêng nên hai bản cùng giây không tranh tên.
- **Điều phối.** Khóa `.hak-create.lock` độc quyền trên thư mục sao lưu: chạy tay, lịch và tiến trình khác dùng chung thư mục lần lượt chạy (chờ tối đa 5 giây rồi báo). Nhiều máy dùng chung CSDL mà mỗi máy một thư mục: mỗi máy tạo bản riêng, tên không trùng; lượt dọn ở nơi chép dùng chung chỉ xóa bản có `InstallationId` của chính máy đó.
- **Nơi chép.** Từ chối thư mục chép trùng, nằm trong hoặc chứa thư mục sao lưu chính. Thư mục chép mất cả nơi chứa (ổ ngoài chưa cắm, ổ mạng mất) thì báo lỗi, không tạo thư mục ở chỗ khác, bản chờ chép được giữ. Tệp đánh dấu `.hak-copy-target.json`: nơi chép đổi sang ổ khác cùng chữ ổ thì dừng chép cho tới khi quản trị lưu lại cấu hình. Cùng ổ (Windows, cùng chữ ổ) thì cảnh báo không phải nơi độc lập. Kiểm chỗ trống trước khi tạo bản (ổ thư mục sao lưu) và trước khi chép (nơi chép).
- **Vùng tạm theo tác vụ.** Mỗi tác vụ tạo, kiểm tra giữ `.job-<mã>.lock` mở độc quyền; tệp tạm mang cùng mã. Lượt dọn chỉ xóa vùng tạm của tác vụ đã chết và quá 24 giờ, gồm cả `.verify-files-*` bỏ dở; không đụng `restored-*`, `rescue-*`, tệp `.hakbk` hay tệp khác tên. Kiểm kê `GET /api/admin/backups/storage`: số bản, vùng tạm, bản phục hồi đã bàn giao, chỗ trống, cảnh báo dung lượng.
- **Nhật ký.** Không ghi mật khẩu, khóa, chuỗi kết nối hay nội dung chứng từ; nhật ký chỉ có tên tệp, đường dẫn tương đối, số đếm, lý do.

### Tương thích

- Bản lịch do phiên bản trước tạo không có nguồn nên được giữ (không tự xóa nữa). Sau khi nâng cấp, xem danh sách dọn và xóa tay các bản cũ không cần.
- Lần chép đầu sau nâng cấp ghi tệp đánh dấu vào nơi chép đang dùng.
- Tệp `auto-backup.json` thêm `InstallationId`, `CopyTargetId`; phiên bản cũ đọc tệp mới vẫn bỏ qua trường lạ.

### Chưa làm được trong PR này

- Kiểm chỗ trống trên máy chủ PostgreSQL (không đo được từ máy chạy ERP); chỉ kiểm ổ của máy chạy ERP.
- Điều phối giữa nhiều máy dùng chung CSDL bằng khóa trong CSDL (cần migration): hiện chỉ khóa theo thư mục và tên không trùng.

## PR 3 • Phục hồi và vận hành

- **Cảnh báo 48 giờ** (`IntegrationEndpoints.cs`, `auto-status`, `BackupHealth`): tính theo giờ tạo của bản **đã kiểm tra đầy đủ** mới nhất. Trên a6f17cc, `IntegrationEndpoints.cs` dòng 45–51 lấy bản mới nhất của `ListAsync` (chỉ đọc phần đầu tệp), nên một bản tay vừa tạo, chưa kiểm tra, làm hết cảnh báo dù bản lịch đầy đủ đã hơn 48 giờ. Nay cảnh báo còn (ca `FullScheduledBackupOlderThan48Hours_PlusAFreshHeaderOnlyManualBackup_StillWarns`), và còn cả khi sao lưu tự động đang tắt. Các mốc tách riêng: tạo, kiểm tra đầy đủ, chép ngoài đã kiểm, diễn tập.
- **Màn Quản trị → Sao lưu** (theme có sẵn): bảng mốc, nơi đang lưu CSDL và kho ảnh thật (che tên người dùng trong đường dẫn), bảng bản sao lưu có nguồn, tình trạng theo lần kiểm tra, giờ kiểm tra, giờ chép ngoài, ghim; kết quả kiểm tra tách CSDL, hồ sơ, sẵn sàng phục hồi, số tệp khớp từng công ty, danh sách nguyên nhân có trang; *Chuẩn bị phục hồi* (chế độ lưu của gói, công cụ, khóa chủ, chỗ trống, kết quả kiểm tra gần nhất); *Chỉ cứu riêng CSDL* có lý do; *Phục hồi dở* với Tiếp tục, Quay lui; *Lấy gói từ bản chép ngoài*; *Dọn bản cũ và dung lượng* (xem trước, kiểm kê).
- **Phục hồi từng bước:** CSDL ra trước; chưa chuyển được ảnh thì giữ ảnh ở `…-attachments.pending` (tên không phải tạm nên không bị dọn), ghi trạng thái `partial`; `POST /restore-resume`, `POST /restore-rollback` (chỉ xóa đúng tệp, thư mục, CSDL `_restored_` do lần đó tạo). Lần phục hồi đạt đủ được ghi là diễn tập.
- **Lấy gói ngoài:** `GET /external`, `POST /import` (chỉ tên tệp `.hakbk` nằm thẳng trong nơi chép đã khai, chép ra tên tạm rồi đổi tên, không ghi đè). **Kiểm trước:** `GET /restore-check`.
- **Quyền:** mọi đường mới kiểm quản trị hệ thống ở máy chủ; e2e thêm ca 403 cho tài khoản kế toán trưởng. Nhật ký ghi tác nhân lịch hay người dùng (`actor`).
- **Tài liệu vận hành:** `docs/15-PHUC-HOI-SAU-SU-CO.md` (chuẩn bị, giữ riêng mật khẩu gói và khóa chủ, khóa ghi, tắt tích hợp, chọn bản, phục hồi sang máy sạch với đường dẫn tùy chỉnh, đối chiếu từng công ty và kỳ, chuyển đồng bộ các máy, quay lui, chứng từ sau mốc, diễn tập, RPO/RTO); `08-VAN-HANH.md` mục 5 cập nhật.

### Giới hạn

- Mô hình quyền chỉ có quản trị hệ thống: chưa tách quyền cứu dữ liệu và quyền đưa vào sử dụng. Phần mềm không tự đưa bản phục hồi vào sử dụng.
- Chưa có ảnh màn hình từ máy thật trong PR; e2e CI chụp phần Sao lưu khi đặt `E2E_SHOT`.

## Điều kiện nghiệm thu: đã thử và chưa thử

| Điều kiện | Tình trạng |
|---|---|
| SQLite | Đã chạy cục bộ và CI |
| PostgreSQL thật | PostgreSQL 16 cục bộ (pg_dump 16, `--snapshot`); CI chạy PostgreSQL 18. Ca chỉ SQLite được đánh dấu bằng `if (h.IsPostgres) return` |
| Gói cũ, sai mật khẩu, gói dở, thiếu chỗ, thiếu khóa, lỗi truy vấn, audit hỏng, nhiều công ty | Có ca: gói cũ (manifest 1, chỉ CSDL, tệp hỏng), sai mật khẩu, cắt ngắn (container), thiếu khóa chủ (kiểm trước), lỗi đọc danh sách tệp, chuỗi nhật ký sửa, hai công ty. Thiếu chỗ: kiểm trước bằng số đo, chưa làm đầy ổ thật |
| Tệp đúng, mất, đổi một byte, sai dung lượng, ngoài snapshot, thêm trong lúc chụp, đọc lại sau restore | Có ca; xóa trong lúc chụp không xảy ra theo thiết kế (không xóa tệp có dòng, lượt dọn chờ cổng) |
| Mất ổ phụ, nguồn cắt ngắn trước retry, trùng tên hai máy, chạy cùng giây, tắt tiến trình ở từng giai đoạn | Có ca; tắt tiến trình mô phỏng bằng vùng tạm của tác vụ đã chết và ghi tên tạm rồi đổi tên; chưa giết tiến trình thật |
| Bản tay ghi "Tự động theo lịch" còn sau chín vòng; bảy bản thiếu không loại bản đủ cuối | Có ca |
| Diễn tập máy sạch, đo RTO/RPO, đối chiếu kế toán từng công ty | Chưa làm (cần máy sạch và dữ liệu doanh nghiệp); quy trình ở `docs/15-PHUC-HOI-SAU-SU-CO.md` |
| Ổ mạng thật, mất điện thật | Chưa thử |
