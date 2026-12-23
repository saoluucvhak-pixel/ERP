# Kết chuyển, khóa sổ, thuế và báo cáo tài chính (prompt V13, mục 12–16)

## Đã có trong phần mềm

| Việc | Cách làm | Ca kiểm chứng |
|---|---|---|
| Kết chuyển cuối kỳ | Xem trước, tạo chứng từ nháp, phân biệt nháp, đã ghi, lỗi thời và không có gì để kết chuyển. Quy tắc năm sau là phiên bản mới, năm trước chạy lại vẫn ra số cũ | `Checklist_Distinguishes…`, `RuleSet_NextYearVersion_…` |
| Kết quả kinh doanh trước và sau kết chuyển | Bằng nhau, kể cả khi đảo rồi kết chuyển lại | `IncomeReport_IsTheSame_…` |
| Khóa sổ | Mục cần xác nhận phải có lý do riêng; bảng kiểm đổi sau khi xem thì phải xem lại | `Lock_NeedsAReason…` |
| Kỳ khai GTGT | Tháng hoặc quý lưu theo công ty, bảng kiểm đóng kỳ theo đúng kỳ này | `VatOffsetItem_…` |
| Dự thảo tờ khai GTGT | Lấy số từ sổ, sửa có kiểm tra người khác vừa sửa. Nhãn "Dự thảo đối chiếu, chưa dùng để nộp". Thiếu ánh xạ thuế thì báo chưa đủ dữ liệu, không hiện 0 | `PayableSummary_…`; E2E |
| Tổng quan, phân tích | Ưu tiên mẫu đã xác minh, bản nháp không tự thay | `Dashboard_PrefersTheVerifiedTemplate_…` |
| Chốt bộ báo cáo | B01, B02, B03, B09 tính và lưu cùng một mốc sổ; một báo cáo lỗi thì không chốt báo cáo nào; ghi rõ kỳ chưa khóa và sổ đã đổi sau khi chốt | `SnapshotPackage_…` |
| Rà phân loại (BC05) | Nút **Rà phân loại**: tài khoản còn số dư bị bỏ sót, bị lấy hai lần hoặc chỉ lấy một phía; khoản vay và công nợ có hạn trả không khớp nhãn dài hạn. Chỉ nêu ra, không tự sửa | `Review_…` (2 ca) |
| Thuyết minh bằng lời (BC06) | Tab **Thuyết minh bằng lời**: đề mục lấy từ tệp khung, người lập soạn, người khác duyệt. Mục đã duyệt chỉ lập bản mới. Chép từ kỳ trước thì phải đọc lại mới duyệt được | `Narratives_…` |

## Chưa làm

| Mã | Phần thiếu | Cần gì để làm |
|---|---|---|
| Mục 12, LT20 | Bộ TT133, chuyển đổi chế độ, số so sánh hai chế độ | Có công ty thật dùng TT133 không; bản gốc danh mục tài khoản và mẫu để kế toán trưởng xác minh |
| TH03, TH04 | Danh mục mẫu tờ khai theo TT89/2026 và TT80/2021, kiểm mã chỉ tiêu theo mẫu | Mẫu và lược đồ từ bản công bố chính thức; em không đoán mã |
| TH05 | Quy trình rà soát, duyệt, ghi nhận đã gửi, tiếp nhận, khai bổ sung có liên kết bản trước; quyền riêng cho từng bước | Quyết định vai trò nào được làm bước nào (chị đã dặn hỏi trước khi đổi quyền) |
| 14.2 | Hồ sơ quyết toán TNDN, TNCN; sổ nghĩa vụ thuế và ghép giấy nộp tiền; hồ sơ xuất khẩu dăm gỗ | Bảng điều chỉnh tăng giảm đang dùng, dữ liệu người phụ thuộc và cư trú, mẫu hồ sơ một lô xuất khẩu |
| BC01 | Lãi trên cổ phiếu (70, 71), 420a và 420b giữa niên độ | Công ty có thuộc diện trình bày không |
| BC05 | Lịch sử nhãn tài khoản theo thời gian | Chạy lại kỳ cũ hiện dùng nhãn hôm nay; số chính thức của kỳ cũ xem ở bản đã chốt |
| BC06 | Ghép tự động bảng số liệu B09 và phần lời vào một bản in | Hiện in hai phần riêng |
| 15.1 | Bộ giữa niên độ, bộ không hoạt động liên tục, báo cáo hợp nhất | Mẫu đã xác minh; có nghĩa vụ hợp nhất hay không |
| XML nộp thuế | Không tạo | Đặc tả chính thức và phần mềm tiếp nhận để thử bằng dữ liệu giả |
