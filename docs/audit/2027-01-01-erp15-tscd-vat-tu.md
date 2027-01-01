# ERP 15, phát hiện 1: dòng vật tư của phương án sửa chữa TSCĐ

Nguồn: báo cáo rà soát ERP 15 trên main 8d28612 (Open Code Review), kiểm lại trên main 2bacb1d.

## Lỗi
`AssetMaintenance.tsx`, `savePlan` lọc `plan.mats.filter(m => m.itemId)` trước khi kiểm tra. Dòng đã gõ số lượng 2, đơn giá 150.000 mà chưa chọn mã bị bỏ im lặng, phiếu lưu thiếu 300.000 đồng dự toán, người dùng không được báo.

## Sửa
- `web/src/repairmaterials.ts`: chỉ bỏ dòng trống hoàn toàn (mã, số lượng, đơn giá đều trống, kể cả chỉ có khoảng trắng). Dòng có số lượng hoặc đơn giá mà thiếu mã thì báo "Vật tư dòng N: chưa chọn mã vật tư (dòng đã có ...)". Có lỗi thì không gửi dòng nào. Đơn giá để trống vẫn là 0 như trước.
- Lỗi hiện ngay trong khung phương án, phương án đang nhập giữ nguyên để người dùng chọn mã hoặc bấm "Bỏ".

## Kiểm
- `web/src/repairmaterials.test.ts` (npm test): kịch bản của báo cáo, dòng chỉ có đơn giá, dòng trống, số sai.
- `web/e2e/erp15-tscd.e2e.mjs` (CI e2e): trên màn thật, bấm Lập phiếu khi dòng 2 thiếu mã thì không có lệnh gửi, số đã nhập còn nguyên; chọn mã rồi lưu thì phiếu có đủ 2 dòng, dòng 3 trống bị bỏ.
