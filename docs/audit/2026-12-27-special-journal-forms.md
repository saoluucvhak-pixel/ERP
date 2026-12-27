# Sổ nhật ký đặc biệt theo mẫu S03a1 đến S03a4 — 27/12/2026

Hình mẫu: Phụ lục III Thông tư 99/2025, Công báo 1575+1576, trang 12 đến 15; cách ghi ở trang 85 đến 87.

| Mẫu | Cột chính | Cột đối ứng |
|---|---|---|
| S03a1 Nhật ký thu tiền | Nợ tài khoản tiền | Có 4 tài khoản mở riêng, tài khoản khác |
| S03a2 Nhật ký chi tiền | Có tài khoản tiền | Nợ 4 tài khoản mở riêng, tài khoản khác |
| S03a3 Nhật ký mua hàng | Có phải trả người bán (vai trò AP_TRADE, GRNI) | Nợ 2 tài khoản hàng tồn kho, tài khoản khác |
| S03a4 Nhật ký bán hàng | Phải thu theo doanh thu | Có 3 tài khoản doanh thu |

Nơi mở: Tổng hợp, Sổ nhật ký đặc biệt, "Sổ theo mẫu". Bảng cũ giữ ở "Đối chiếu bút toán trùng". Máy chủ: `SpecialJournalService.FormAsync`, `GET /api/reports/special-journal-form`; cột khai ở `specialBook` (`web/src/bookform.ts`).

## Cách ghi

- Mỗi bút toán ghi ở một sổ, theo thứ tự ưu tiên đã chốt 20/10/2026. Bút toán đã ghi ở sổ khác không vào sổ in; cuối sổ nêu số bút toán và số tiền.
- Sổ thu, chi mở chung hoặc riêng cho từng tài khoản tiền.
- Tài khoản có cột riêng: phần mềm chọn tài khoản dùng nhiều nhất từ đầu năm, người dùng đổi được. Một bút toán có nhiều tài khoản khác thì mỗi tài khoản một dòng.
- Sổ thu, chi ghi đúng số tiền thu, chi (chị chốt 27/12/2026: thu bao nhiêu ghi bấy nhiêu, phí hạch toán riêng). Khách nợ 9.100.000, trả 9.000.000, phí 100.000: sổ thu ghi 9.000.000 cho tài khoản phải thu. Chứng từ gộp cả phí thì phần phí không vào sổ, cuối sổ nêu số tiền; phần này xem ở Sổ Nhật ký chung. Chứng từ gộp có nhiều tài khoản đối ứng thì số tiền chia theo tỷ lệ.
- Ô tìm chức năng (Ctrl+K) mở thẳng đúng sổ theo mẫu qua `intentTab`.
- Sổ mua hàng: dòng ghi ngược chiều của cột là số âm, kèm chữ (Có) ở cột số hiệu tài khoản khác. Cả bốn sổ, cột chính luôn bằng tổng các cột đối ứng.
- Sổ bán hàng ghi theo doanh thu như lời giải thích của mẫu, không gồm thuế GTGT và giá vốn. Có từ bốn tài khoản doanh thu thì cột thứ ba gộp phần còn lại, ghi "Doanh thu khác".
- "Số trang trước chuyển sang" là số cộng từ đầu năm tài chính đến trước ngày đầu của khoảng xem, không tính lại ở từng trang giấy.

## Sửa cách xếp sổ

- Xuất trả hàng cho người bán (Nợ phải trả, Có hàng tồn kho) trước đây ở Nhật ký chung, trong khi hóa đơn trả hàng ở sổ mua hàng. Nay cùng ở sổ mua hàng.
- Đảo hóa đơn mua, bán nay ghi số âm ở đúng sổ của chứng từ gốc, nên sổ còn số thuần. Đảo phiếu thu, phiếu chi vẫn theo chiều tiền.
- Đảo bút toán kết chuyển doanh thu trước đây bị xếp nhầm vào sổ bán hàng. Nay không xếp vào sổ đặc biệt nào.

## Giới hạn

- Sổ Nhật ký chung S03a vẫn in đủ mọi nghiệp vụ. Thông tư quy định nghiệp vụ đã ghi ở sổ đặc biệt thì không ghi lại ở Nhật ký chung, nên dùng Nhật ký chung đầy đủ làm sổ chính thức thì bốn sổ này là sổ theo dõi thêm.
- Chưa so với sổ in từ FAST; chưa thử trên dữ liệu thật.
