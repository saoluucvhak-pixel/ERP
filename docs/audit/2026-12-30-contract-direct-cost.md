# Chi phí trực tiếp theo hợp đồng bán (migration Phase77) — 30/12/2026

Anh duyệt ngày 30/12/2026 (phương án A): thêm ô "Hợp đồng bán" trên dòng chứng từ chi phí và dòng hóa đơn mua dịch vụ; hàng qua kho không gắn (giá vốn đã theo hóa đơn bán của hợp đồng). Test chỉ dùng số liệu giả.

| Ca | Trước | Sau | Test |
|---|---|---|---|
| Phiếu kế toán Nợ 641 hoa hồng 2tr gắn hợp đồng A | Không gắn được, chỉ vào chi phí chung rồi chia theo tiêu thức | Lãi lỗ hợp đồng A trừ 2tr ở cột Chi phí trực tiếp; 2tr không vào chi phí chung | `TradeTests.ContractProfit_SubtractsDirectCosts_TaggedOnVoucherAndServiceBillLines` |
| Hóa đơn mua dịch vụ vận chuyển 5tr gắn hợp đồng A | Như trên | Dòng Nợ chi phí của bút toán mang hợp đồng A, tính vào chi phí trực tiếp | cùng test |
| Chi phí 1tr gắn hợp đồng B chưa có doanh thu trong kỳ | Không hiện | Hợp đồng B hiện dòng lãi lỗ −1tr | cùng test |
| Gắn hợp đồng trên dòng tiền, dòng công nợ, dòng hóa đơn bán, dòng hàng qua kho | — | Từ chối | cùng test |
| Đảo phiếu hoa hồng | — | Chi phí trực tiếp của A giảm đúng số đảo | cùng test |

## Cách làm

- Cột mới `sales_contract_id` (không khóa ngoại, bảng bất biến) trên `voucher_lines`, `journal_lines`, `commercial_invoice_lines`; chỉ mục `(company_id, sales_contract_id, posting_date)` trên `journal_lines`. Dữ liệu cũ để trống, không chuyển đổi.
- Khi ghi sổ kiểm: hợp đồng thuộc công ty, là hợp đồng bán, đang hiệu lực hoặc đã thanh lý; tài khoản không phải tiền, không theo dõi công nợ. Chứng từ đảo chép nguyên hợp đồng của dòng gốc.
- Lãi lỗ theo hợp đồng: Chi phí trực tiếp = Nợ − Có các dòng sổ cái gắn hợp đồng trong khoảng ngày, bỏ bút toán kết chuyển cuối kỳ. Lãi lỗ = doanh thu − giá vốn − chi phí trực tiếp − chi phí chung được chia. Chi phí chung chỉ lấy dòng không gắn hợp đồng.
- Không đổi định khoản, số dư tài khoản hay báo cáo tài chính; đây là báo cáo quản trị.

## Cần biết khi dùng

- Chỉ chứng từ mới. Chi phí cũ muốn tính cho hợp đồng thì lập bút toán điều chỉnh (đảo rồi ghi lại có gắn hợp đồng), không sửa chứng từ đã ghi sổ.
- Chưa có nghiệp vụ chuyển đơn sang hợp đồng khác (anh chọn chưa làm).
- Kiểm trên bản sao dữ liệu thật: chạy migration Phase77, xem Lãi lỗ theo hợp đồng một kỳ cũ phải ra như trước (cột Chi phí trực tiếp bằng 0).
