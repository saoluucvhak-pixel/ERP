# Bốn nâng cấp trên nền Go-Live (25/12/2026)

Yêu cầu viết trên nền `48830ff`. Làm trên main `dc68e2f`, tức `48830ff` cộng PR 137, vì PR 137 đã có sẵn một phần việc. Mọi số trong tài liệu là số thử. Không đổi quyền, không đổi bố cục, không đổi quy tắc khóa kỳ, người lập và người duyệt, bất biến sổ.

Migration: `Phase48OverheadCapacity` cho cả SQLite và PostgreSQL, thêm bốn cột vào bảng lần tính giá thành. Dữ liệu cũ giữ nguyên, bốn cột nhận 0 hoặc trống.

## Đã có từ PR 137

- Tách React khỏi gói chính, bản dựng hỏng khi có gói vượt 500 kB.
- Chuyển 621, 622, 627 sang 154 trước khi tính giá thành, và chặn tính khi còn số chưa chuyển.
- Chặn CKTM bổ sung khi hàng chuyển kho rồi vào **lệnh** sản xuất hoặc phiếu sửa chữa.

Phần dưới đây chỉ kể việc làm thêm.

## 1. Tải trang

| Gói | `48830ff` | PR 137 | Nay |
|---|---|---|---|
| `index` | 336,93 kB | 118,98 kB | 93,33 kB |
| `react` | nằm trong `index` | 217,86 kB | 217,86 kB |

- Con số 574 kB trong yêu cầu không tái hiện được trên `48830ff`, nên không khẳng định được nguyên nhân của lần đo đó.
- Xuất Excel, hộp Giao diện, hộp Tùy chọn in và màn mở đầu (`HomeLauncher`) chỉ tải khi mở. Tải hỏng (mất mạng, vừa cập nhật bản mới) thì báo bằng câu dễ hiểu, màn đang nhập không mất.
- Phần xuất Excel được tải **trước** khi xin phép máy chủ, nên nhật ký không ghi một lần xuất mà người dùng không nhận được tệp.
- `loadpart.test.ts` kiểm không tệp nào nạp sẵn lại bốn phần này. Vite 8 dùng `codeSplitting.groups` thay cho `manualChunks`.

## 2. Nhập liệu

- Kiểm kê: nút Dán từ Excel điền số thực tế và giá trị vào đúng dòng theo mã vật tư. Mã lạ, mã lặp bị báo ở từng dòng. Có hoàn tác, trả lại cả số gõ tay trước đó. Phiếu nhập, xuất, chuyển đã có nút dán từ đợt trước.
- Nhắc nghi trùng khi lưu, bấm Vẫn lưu thì lưu bình thường, trong khoảng 3 ngày:
  - Hóa đơn: cùng chiều mua bán, đối tượng, loại tiền, tổng thanh toán.
  - Phiếu kho: cùng loại phiếu, kho, đối tượng, mặt hàng, và cùng giá trị. Phiếu chưa có tiền (xuất, chuyển) thì so số lượng từng mặt hàng.

## 3. Chi phí sản xuất chung dưới công suất

- Màn Sản xuất, tab Giá thành cuối kỳ có thêm: công suất thực tế (%) hoặc sản lượng ở công suất bình thường, và chi phí chung cố định trong kỳ. Mặc định 100%, kết quả như cũ.
- Phần không phân bổ = chi phí cố định × (100% − công suất). Ghi Nợ giá vốn (vai trò COGS), Có tài khoản dở dang, cùng chứng từ tính giá thành. Từ 100% trở lên thì không tách.
- Bảng nguồn xem trước có dòng riêng cho phần tách. Số này nằm trong dấu vân tay, nên ai đổi công suất sau khi xem thì phải xem lại.
- Từ chối khi chi phí cố định lớn hơn chi phí ngoài vật tư đã vào tài khoản dở dang trong kỳ.
- Vai trò tùy chọn `PROD_OVERHEAD_FIXED` chỉ để **gợi ý** số cố định từ bút toán chuyển. Chưa khai thì người lập tự nhập.
- Giới hạn: áp cho giá thành cuối kỳ theo đối tượng. Lệnh sản xuất hoàn thành từng lệnh chưa có phần này.
- Căn cứ cần chị xác minh trước khi dùng thật: cách xác định công suất bình thường và phần chi phí cố định là chính sách của công ty.

## 4. CKTM mua bổ sung qua nhiều kho

- Chia giá trị theo hàng còn ở từng kho đã dùng chung cách của GV-B. Đợt này thêm ca thử: 40 ở kho A, 60 sang kho B, B bán 15, thì 40% vào A, 45% vào B, 15% vào giá vốn; đảo rồi hủy đưa mọi số về như cũ.
- Chỗ hở đã vá: vật tư xuất **thẳng** vào tài khoản dở dang hoặc 621, 622, 627 (không qua lệnh), và vật tư thành nguyên giá thẻ tài sản. Nay chặn như nhau ở kho nhập và ở kho nhận.
- Chỗ hở thứ hai: bổ sung bằng chứng từ chỉ kiểm lúc lập nháp. Nay kiểm lại khi gửi duyệt, duyệt và ghi sổ.
- Quyết toán **lần đầu** không chặn, vì trước nay hàng xuất sản xuất từ kho nhập cũng không bị chặn. Bản xem trước nay cảnh báo phần đó sẽ vào giá vốn.
- Hai người cùng lúc: cùng ghi một hóa đơn bổ sung thì chỉ một lần thành công; ghi sổ cùng lúc với chuyển kho thì cả hai vào; ghi cùng lúc với xuất sản xuất thì hoặc xuất sau khi đã chia, hoặc bị từ chối.

## Kết quả kiểm tra

838/838 tích hợp trên SQLite, 838/838 trên PostgreSQL 16, 170/170 domain, 243/243 frontend, lint 0, bản dựng không có cảnh báo cỡ gói.

E2E 126 ca: lượt đầy đủ đạt 124, hai ca đỏ do chính ca thử (một ca chưa chờ hộp Giao diện nay tải khi bấm, một ca mới đọc sai dạng phản hồi). Sửa ca thử, chạy lại hai tệp đó thì đạt 7/7.

Chưa kiểm tra: dữ liệu thật của doanh nghiệp, mở tệp bằng Microsoft Excel, tranh chấp giữa nhiều máy thật trong mạng LAN. Trạng thái: `AWAITING_REAL_DATA_VALIDATION`.
