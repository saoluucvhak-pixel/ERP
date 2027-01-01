-- Chỉ đọc. Gắn tham số :company_id với đơn vị được phép xem.
-- Đơn vị tiền lưu trong CSDL phụ thuộc provider. Đối chiếu với phiếu gốc trước khi xử lý.
-- Tài khoản theo cấu hình vật tư hiện tại, kết quả chỉ là danh sách cần rà soát.
SELECT c.number, c.posting_date, c.status, s.journal_line_id, j.account_id, s.amount
FROM landed_cost_sources s
JOIN landed_costs c ON c.id = s.landed_cost_id AND c.company_id = s.company_id
JOIN journal_lines j ON j.id = s.journal_line_id AND j.company_id = s.company_id
WHERE s.company_id = :company_id
  AND EXISTS (SELECT 1 FROM items i WHERE i.company_id = s.company_id AND i.inventory_account_id = j.account_id)
ORDER BY c.posting_date, c.number, s.journal_line_id;
