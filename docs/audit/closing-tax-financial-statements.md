# Kết chuyển, khóa sổ, thuế và báo cáo tài chính (prompt V13, mục 12–16)

## Đã có trong phần mềm

| Việc | Cách làm | Ca kiểm chứng |
|---|---|---|
| Kết chuyển cuối kỳ | Xem trước, tạo chứng từ nháp, phân biệt nháp, đã ghi, lỗi thời và không có gì để kết chuyển. Quy tắc năm sau là phiên bản mới, năm trước chạy lại vẫn ra số cũ | `Checklist_Distinguishes…`, `RuleSet_NextYearVersion_…` |
| Kết quả kinh doanh trước và sau kết chuyển | Bằng nhau, kể cả khi đảo rồi kết chuyển lại | `IncomeReport_IsTheSame_…` |
| Khóa sổ | Mục cần xác nhận phải có lý do riêng; bảng kiểm đổi sau khi xem thì phải xem lại | `Lock_NeedsAReason…` |
| Kỳ khai GTGT | Tháng hoặc quý lưu theo công ty, bảng kiểm đóng kỳ theo đúng kỳ này | `VatOffsetItem_…` |
| Dự thảo tờ khai GTGT | Lấy số từ sổ, sửa có kiểm tra người khác vừa sửa. Nhãn "Dự thảo đối chiếu, chưa dùng để nộp". Thiếu ánh xạ thuế thì báo chưa đủ dữ liệu, không hiện 0 | `PayableSummary_…`; E2E |
| Hồ sơ thuế (TH03 đến TH05, 14.2) | Danh mục mẫu theo kỳ, hồ sơ có soát và duyệt, TNDN, TNCN, sổ nghĩa vụ. Chi tiết và phần chờ xác minh: [2026-12-23-v13-tax.md](2026-12-23-v13-tax.md) | `TaxFormTests`, `TaxDossierTests` |
| Tổng quan, phân tích | Ưu tiên mẫu đã xác minh, bản nháp không tự thay | `Dashboard_PrefersTheVerifiedTemplate_…` |
| Chốt bộ báo cáo | B01, B02, B03, B09 tính và lưu cùng một mốc sổ; một báo cáo lỗi thì không chốt báo cáo nào; ghi rõ kỳ chưa khóa và sổ đã đổi sau khi chốt | `SnapshotPackage_…` |
| Rà phân loại (BC05) | Nút **Rà phân loại**: tài khoản còn số dư bị bỏ sót, bị lấy hai lần hoặc chỉ lấy một phía; khoản vay và công nợ có hạn trả không khớp nhãn dài hạn. Chỉ nêu ra, không tự sửa | `Review_…` (2 ca) |
| Thuyết minh bằng lời (BC06) | Tab **Thuyết minh bằng lời**: đề mục lấy từ tệp khung, người lập soạn, người khác duyệt. Mục đã duyệt chỉ lập bản mới. Chép từ kỳ trước thì phải đọc lại mới duyệt được | `Narratives_…` |

## Chưa làm

| Mã | Phần thiếu | Cần gì để làm |
|---|---|---|
| Mục 12, LT20 | Đã làm 23/12/2026: `2026-12-23-v13-tt133.md` | Kế toán trưởng xác minh danh mục và mẫu; đối chiếu trên sổ một công ty đang dùng TT133 |
| 14.2 | Hồ sơ xuất khẩu dăm gỗ, thuế nhà thầu và các hồ sơ có điều kiện khác | Mẫu hồ sơ một lô xuất khẩu; công ty có phát sinh không |
| BC01 | Lãi trên cổ phiếu (70, 71). 420a, 420b giữa niên độ đã có ở mẫu B01a-DN (24/12/2026) | Chỉ công ty cổ phần phải trình bày 70, 71 |
| BC01 | Mẫu B02a, B03a, B09a và dạng tóm lược | B02a có cột quý và cột lũy kế trong cùng bảng; bộ chạy báo cáo hiện chỉ có một kỳ cho các cột |
| BC05, BC06 | Đã làm 24/12/2026: `2026-12-24-v13-remaining.md` | Kế toán trưởng thử trên dữ liệu thật |
| 15.1 | Bộ giữa niên độ, bộ không hoạt động liên tục, báo cáo hợp nhất | Mẫu đã xác minh; có nghĩa vụ hợp nhất hay không |
| XML nộp thuế | Không tạo. Có đọc tệp XML của phần mềm kê khai để so với dự thảo | Đặc tả chính thức và phần mềm tiếp nhận để thử bằng dữ liệu giả |
