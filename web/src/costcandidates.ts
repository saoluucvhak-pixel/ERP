/** Trạng thái bảng bút toán hình thành nguyên giá trên form lập thẻ tài sản. */
export type CandidateView = 'none' | 'loading' | 'error' | 'empty' | 'list'

/**
 * Phân biệt bốn trạng thái để không báo "không có bút toán" khi thật ra đang tải hoặc tải lỗi:
 * chưa chọn tài khoản, đang tải, tải lỗi (có nút thử lại), tải xong mà trống, có dữ liệu.
 * `value` là danh sách của đúng tài khoản đang chọn (useFresh trả null khi đổi tài khoản hoặc khi đang chờ lần tải đầu).
 */
export function candidateView(accountId: string, value: readonly unknown[] | null, failed: boolean): CandidateView {
  if (!accountId) return 'none'
  if (failed) return 'error'
  if (value === null) return 'loading'
  return value.length === 0 ? 'empty' : 'list'
}

/** Chỉ giữ các dòng đã chọn có trong danh sách của tài khoản đang chọn, để không gửi nguồn nguyên giá của tài khoản khác hay của lần tải cũ. */
export function pickedFrom(picked: Readonly<Record<string, string>>, list: readonly { journalLineId: string }[] | null): [string, string][] {
  if (!list) return []
  const ids = new Set(list.map(c => c.journalLineId))
  return Object.entries(picked).filter(([id]) => ids.has(id))
}
