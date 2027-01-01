# ERP 25, phát hiện 3: dòng hợp đồng chỉ nhập thuế, chiết khấu bị bỏ khi lưu

Nguồn: báo cáo rà soát ERP 25 trên main a6f17cc (Open Code Review), kiểm lại trên cùng main: lỗi còn.

## Lỗi
`contractform.ts` coi một dòng là "có nhập" chỉ khi có vật tư, số lượng hoặc đơn giá, rồi lưu chỉ các dòng có vật tư. Hợp đồng mua hoặc bán có dòng hai chỉ nhập thuế 10%, chiết khấu 5% (chưa chọn vật tư) được lưu còn một dòng, không báo gì. Cùng hàm được dùng khi dán dữ liệu và tính tổng.

## Sửa
- `contractLineBlank` là hàm nhận diện dòng trắng dùng chung cho nhập tay, dán, tính tổng và lưu: dòng trắng khi không có vật tư, số lượng, đơn giá, chiết khấu, thuế, ghi chú. Ô trắng khác số 0: gõ "0" vẫn là dòng có nhập.
- `contractLineProblems` báo theo dòng và ô: thiếu vật tư (kể ra các ô đã có), thiếu hoặc sai số lượng, đơn giá, chiết khấu, thuế. Có lỗi thì không gửi, bản nháp giữ nguyên; ô vật tư của dòng thiếu mã được đánh dấu.
- Không đổi máy chủ, không migration.

## Kiểm
- `web/src/contractform.test.ts`: cả hợp đồng mua và bán, từng trường riêng (thuế, chiết khấu, ghi chú, số lượng, đơn giá), số 0 khác ô trắng, dòng hợp lệ xen dòng dở, sửa hợp đồng cũ thêm dòng chỉ có thuế.
- `web/e2e/erp25-hopdong.e2e.mjs` (CI e2e): hợp đồng mua trên màn hình, không gửi khi dòng hai chỉ có thuế, chiết khấu; chọn vật tư thì gửi đủ hai dòng.
Chưa thử trên trình duyệt với dữ liệu thật.
