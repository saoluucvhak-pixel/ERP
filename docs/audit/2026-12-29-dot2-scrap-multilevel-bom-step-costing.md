# Đợt 2: phế liệu thu hồi, định mức nhiều cấp, tính giá thành phân bước — 29/12/2026

Không có migration: `ProductionDocumentKind.ScrapRecovery = 4` và `CostSourceKind.ScrapRecovery = 10` lưu dạng số nguyên.

## Phế liệu, sản phẩm phụ thu hồi
- `ProductionOrderService.CreateScrapRecoveryAsync`, API `POST /api/production/orders/{id}/scrap`: lệnh đang sản xuất, lập phiếu nhập Nháp, giá trị thu hồi ước tính do người dùng nhập, đối ứng TK dở dang của đối tượng (ghi sổ: Nợ tồn kho phế liệu / Có dở dang).
  Từ chối thành phẩm của lệnh, giá trị không dương, tổng thu hồi (gồm phiếu nháp) vượt chi phí đã tập hợp.
- Thẻ giá thành: `TotalCost = MaterialCost + LaborCost + OverheadCost − ScrapRecovery` (chỉ phiếu đã ghi sổ). Lệnh đã chốt: phần thu hồi là phần chênh giữa ba khoản chi phí và tổng đã chốt.
- Phiếu phế liệu không thuộc vật tư của lệnh (định mức, đã xuất, trả lại được), không vào sản lượng và không được điều chỉnh giá thành ở lần tính cuối kỳ (`ReceiptsAsync`), nguồn chi phí hiện loại "Phế liệu thu hồi nhập kho".
- Cảnh báo dở dang cuối kỳ trừ phế liệu thu hồi đã ghi sổ đến ngày cuối kỳ.

## Định mức nhiều cấp
- `SaveBomAsync` chặn vòng lặp ở mọi cấp (A dùng B, B dùng C, C dùng lại A), báo đường vòng theo mã vật tư.
- `ExplodeBomAsync`, API `GET /api/production/boms/{itemId}/explode?quantity=&warehouseId=`: nổ đến vật tư gốc, hao hụt cho phép tính ở từng cấp; tổng nhu cầu so với tồn khả dụng (tồn thực trừ hàng đang giữ cho đơn). Màn Định mức có khung Nổ định mức.

## Tính giá thành phân bước
- `ProductionCostService.StepLinksAsync`: thành phẩm của đối tượng A xuất vào dở dang của đối tượng B trong kỳ là một cặp công đoạn A trước B.
- Tính B khi A chưa tính kỳ đó, hoặc tính A khi B đã tính: từ chối (`CostingPending`), xem trước có cảnh báo. Hủy A khi B còn hiệu lực: từ chối (`PeriodCosted`), hủy B trước.
- Chênh lệch giá thành của A cho phần bán thành phẩm đã xuất vào dở dang B (B chưa tính kỳ của phiếu xuất, lệnh sản xuất nhận hàng chưa hoàn thành) ghi vào dở dang B thay vì giá vốn, để B nhận giá thành thực tế. Thành phẩm xuất bán vẫn vào giá vốn như trước. Áp dụng cả khi hoàn thành lệnh sản xuất của A.
- Bảng phụ thuộc cuối kỳ: bước Giá thành nêu thứ tự công đoạn và báo Tính lại khi công đoạn sau tính trước công đoạn trước.

## Kiểm thử
`ProductionCostTests.Advanced`: phế liệu thu hồi (thẻ giá thành, 154 về 0, không vào sản lượng), vòng lặp định mức và nổ định mức, thứ tự công đoạn và chênh lệch chuyển sang công đoạn sau.
