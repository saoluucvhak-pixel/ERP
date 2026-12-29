# Đợt 1: điều chỉnh giá vốn sau xuất kho cho lệnh sản xuất và phiếu sửa chữa (migration Phase74) — 29/12/2026

## Vấn đề

- `AssetRepairCosts.LoadAsync` cộng `StockValueAdjustments` theo dòng xuất, luôn bằng 0 (điều chỉnh giá trị chỉ trỏ vào dòng nhập).
- `ProductionOrderService` (`MaterialsAsync`, `ReturnableCoreAsync`, `OpenWipWarningAsync`) chỉ cộng giá xuất kho.
- Chi phí mua phân bổ (`LandedCostService`) cho lượng đã xuất ghi Nợ đúng tài khoản đã nhận hàng trên phiếu xuất: dở dang của lệnh còn chạy, chi phí sửa chữa.
  Thẻ giá thành không cộng phần đó, nên khi hoàn thành lệnh, phiếu nhập thành phẩm ghi Có 154 thiếu, số dư 154 còn treo.

## Cách làm

- `IssueCostAdjustment.AccountId` (mới, Phase74): tài khoản chứng từ nguồn đã ghi phần của hàng đã xuất.
  - Chênh giá hóa đơn mua, giá thành thực tế (lệnh, kỳ): vai trò COGS (giữ quyết định 15/10/2026: phần đã xuất vào giá vốn, kể cả hàng vào sản xuất, sửa chữa).
  - Quyết toán chiết khấu mua: vai trò `PURCHASE_TRADE_DISCOUNT`.
  - Chi phí mua phân bổ: tài khoản đã nhận hàng của từng dòng xuất, hoặc COGS khi hàng đã trả nhà cung cấp, lệnh đã hoàn thành, kỳ giá thành đã chốt.
    Số của từng tài khoản khớp đúng dòng bút toán (`issuedTotals`), không lệch do làm tròn.
  - Đảo chứng từ nguồn ghi dòng âm cùng tài khoản.
- Lệnh sản xuất, phiếu sửa chữa chỉ cộng dòng có `AccountId` bằng tài khoản nhận hàng của dòng xuất (`ProductionOrderService.IssueAdjustmentsAsync`, `AssetRepairCosts`).
  Phần đã vào giá vốn không thuộc chi phí của lệnh, nên thẻ giá thành luôn khớp sổ cái 154.
- Lệnh đã chốt: chi phí mua phân bổ vào giá vốn như trước, ghi chú nêu số lệnh ("giá thành đã chốt, lệnh LSX…").
  Cảnh báo chênh giá hóa đơn mua nêu các lệnh đã nhận hàng và nói rõ giá thành các lệnh không đổi.
- Dòng ghi trước Phase74 có `AccountId` trống, không cộng vào lệnh, phiếu sửa chữa.

## Kiểm thử

- `ProductionCostTests.IssueAdjustments`: phân bổ cước khi lệnh còn chạy (thẻ giá thành, vật tư trả lại được, cảnh báo dở dang cuối kỳ, hoàn thành thì 154 về 0); sau khi lệnh hoàn thành (vào giá vốn, ghi chú số lệnh); đảo bảng phân bổ.
- `AssetLifecycleTests.IssueAdjustments`: cước phân bổ sau khi xuất cho phiếu sửa chữa vào chi phí vật tư của phiếu, đối chiếu phiếu sửa chữa khớp, đảo thì về lại.
- `priceWarnings.test.ts`: cảnh báo nêu số lệnh sản xuất.
