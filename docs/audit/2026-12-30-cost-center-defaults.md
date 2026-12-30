# Gắn bộ phận cho lương, xuất kho, giá vốn (migration Phase78) — 30/12/2026

Anh duyệt quy tắc 1 ngày 30/12/2026: lương theo bộ phận trên hồ sơ lương có ngày hiệu lực; xuất kho mặc định theo kho, xuất cho lệnh sản xuất, phiếu sửa chữa theo lệnh, phiếu; giá vốn theo bộ phận của dòng hóa đơn bán. Chỉ chứng từ mới. Test chỉ dùng số liệu giả.

| Ca | Trước | Sau | Test |
|---|---|---|---|
| Kho đặt bộ phận KHO, xuất bán 4 kg | Dòng giá vốn không gắn bộ phận | Giá vốn 400.000 gắn KHO; dòng tồn kho không gắn | `TradeTests.StockIssue_TakesTheWarehouseCenter_AndTheSalesInvoiceMovesCogsToItsLineCenter` |
| Hóa đơn bán dòng gắn bộ phận BAN cho phiếu xuất đó | Không đổi | Bút toán hóa đơn chuyển 400.000 giá vốn từ KHO sang BAN (cùng tài khoản, khác bộ phận) | cùng test |
| Lệnh sản xuất chọn bộ phận Phân xưởng | Dòng dở dang không gắn | Phiếu xuất, trả, nhập thành phẩm, phế liệu của lệnh mang bộ phận của lệnh | `TradeTests.ProductionOrderIssue_CarriesTheOrdersCenter_AndALineCenterWinsOverTheWarehouse` |
| Dòng phiếu xuất tự chọn bộ phận Văn phòng | — | Thắng bộ phận của kho; bộ phận lạ bị từ chối | cùng test |
| Hồ sơ lương NV01 thuộc Văn phòng, NV02 thuộc Phân xưởng | Chi phí lương không gắn bộ phận | Mỗi bộ phận một dòng chi phí lương, bảo hiểm doanh nghiệp đóng | `PayrollTests.NativeRun_SplitsWageCostByTheCostCenterOnEachCompensationProfile` |

## Cách làm

- Cột mới `cost_center_id` (không khóa ngoại): `warehouses`, `stock_document_lines`, `stock_movements`, `production_orders`, `asset_repairs`, `employee_compensations`, `internal_payroll_lines`, `payroll_sheet_lines`. SQLite Down xóa cột tại chỗ, không dựng lại bảng.
- **Xuất kho:** bộ phận của dòng = dòng ghi sẵn (người lập chọn; lệnh sản xuất; phiếu sửa chữa), không thì bộ phận của kho lúc ghi sổ. Lưu trên dòng sổ kho để tính giá cuối tháng dùng lại. Bút toán gắn bộ phận ở bên chi phí, giá vốn, dở dang (và 621 theo TT99); bên tồn kho không gắn. Phiếu chuyển kho không gắn.
- **Lệnh sản xuất:** chọn bộ phận khi lập lệnh, trống thì lấy bộ phận của kho.
- **Sửa chữa tài sản:** chọn bộ phận khi xuất vật tư (lưu cho phiếu), trống thì theo phiếu, rồi bộ phận duy nhất trong tỷ lệ chia chi phí đang hiệu lực của thẻ, rồi bộ phận của kho.
- **Giá vốn hàng bán:** phiếu xuất đã có giá khi ghi sổ hóa đơn bán thì bút toán hóa đơn thêm cặp Nợ, Có cùng tài khoản giá vốn, chuyển từ bộ phận của phiếu xuất sang bộ phận của dòng hóa đơn (hóa đơn một phần thì theo tỷ lệ số lượng). Kho bình quân cuối tháng chưa có giá thì lúc tính giá ghi thẳng theo bộ phận của hóa đơn đã ghi sổ.
- **Lương:** hồ sơ lương có ô bộ phận theo ngày hiệu lực; bảng lương lấy theo hồ sơ có hiệu lực muộn nhất trong kỳ (như nhóm chi phí). Gói lương nhập từ phần mềm khác có trường tùy chọn `cost_center_code`, bỏ trống thì theo hồ sơ lương. Lương công trình xây dựng cơ bản vào nguyên giá, không gắn bộ phận.

## Cần biết khi dùng

- Chỉ chứng từ mới; chứng từ đã ghi sổ giữ nguyên.
- Kho bình quân cuối tháng đã tính giá rồi mới ghi sổ hóa đơn bán: hóa đơn chuyển giá vốn sang bộ phận của dòng như với kho tính giá ngay.
- Đảo hóa đơn bán thì phần chuyển bộ phận cũng đảo; riêng giá vốn tính giá cuối tháng sau khi có hóa đơn thì vẫn ở bộ phận của hóa đơn sau khi đảo.
- Điều chỉnh giá trị thành phẩm khi hoàn thành lệnh và bút toán của lần tính giá thành theo kỳ chưa gắn bộ phận.
- Người đổi bộ phận giữa tháng: cả tháng theo hồ sơ có hiệu lực muộn nhất trong kỳ, như nhóm chi phí.
