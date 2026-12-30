/** Trạng thái đề nghị mua hàng (`PurchaseRequestStatus`), dùng ở màn Mua hàng → Thanh toán và tìm nhanh Ctrl+K. */
export const PURCHASE_REQUEST_STATUS_VI = { Draft: 'Nháp', Submitted: 'Chờ duyệt', Approved: 'Đã duyệt', Closed: 'Đã đóng', Cancelled: 'Đã hủy' } as const

export const STATUS_VI: Record<string, string> = {
  Draft: 'Nháp', Submitted: 'Chờ duyệt', Approved: 'Đã duyệt', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo', Cancelled: 'Đã hủy',
}

/** Mã luồng tiền dùng chung cho B03-DN và B03-DNN; empty = derived from the counter-account. */
export const CASHFLOW_VI: Record<string, string> = {
  '01': 'Thu bán hàng, cung cấp DV', '02': 'Chi trả người cung cấp', '03': 'Chi trả người lao động', '04': 'Chi phí đi vay đã trả',
  '05': 'Thuế TNDN đã nộp', '06': 'Thu khác HĐKD', '07': 'Chi khác HĐKD', '21': 'Chi mua sắm, XD TSCĐ, TS dài hạn',
  '22': 'Thu thanh lý TSCĐ, TS dài hạn', '23': 'Chi cho vay, mua công cụ nợ', '24': 'Thu hồi cho vay, bán công cụ nợ',
  '25': 'Chi góp vốn vào đơn vị khác', '26': 'Thu hồi góp vốn', '27': 'Thu lãi, cổ tức, lợi nhuận được chia',
  '31': 'Thu phát hành CP, nhận vốn góp', '32': 'Trả lại vốn góp, mua lại CP', '33': 'Thu từ đi vay', '34': 'Trả nợ gốc vay',
  '35': 'Trả nợ gốc thuê tài chính', '36': 'Cổ tức, lợi nhuận đã trả', '61': 'Ảnh hưởng chênh lệch tỷ giá',
}

export const TYPE_VI: Record<string, string> = {
  GJ: 'Chứng từ khác', CLS: 'Kết chuyển', ALC: 'Phân bổ', ADJ: 'Điều chỉnh', REV: 'Đảo', FXR: 'Đánh giá', OPB: 'Số dư đầu', RCV: 'Chuyển chế độ',
  CR: 'Phiếu thu', CP: 'Phiếu chi', BR: 'Báo Có', BP: 'Báo Nợ',
  IR: 'Nhập kho', II: 'Xuất kho', IC: 'Tính giá xuất kho', PI: 'Hóa đơn mua', SI: 'Hóa đơn bán',
  DEP: 'Khấu hao / phân bổ', FAD: 'Ghi giảm tài sản', LIA: 'Trích lãi vay',
}
